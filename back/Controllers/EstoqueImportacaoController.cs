using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using back.Contracts;
using back.Data;
using back.Models;
using back.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace back.Controllers;

[ApiController]
[Route("api/estoque")]
public class EstoqueImportacaoController(AppDbContext db) : ControllerBase
{
    private const int MaxXmlBytes = 5_000_000;
    [HttpGet("entradas")]
    public async Task<ActionResult<IReadOnlyCollection<EntradaCompraResumoResponse>>> ListarEntradas([FromQuery] long tenantId = 0)
    {
        if (tenantId <= 0) return BadRequest("TenantId e obrigatorio.");
        return Ok(await db.EntradasCompra.AsNoTracking().Where(e => e.TenantId == tenantId)
            .OrderByDescending(e => e.ImportadoEm).ThenByDescending(e => e.Id)
            .Select(e => new EntradaCompraResumoResponse(e.Id, e.NumeroNfe, e.Serie, e.ChaveNfe,
                e.Fornecedor != null ? e.Fornecedor.NomeRazaoSocial : "Fornecedor nao encontrado",
                e.ImportadoEm, e.ValorTotal, e.Status)).ToListAsync());
    }

    [HttpGet("entradas/{id:long}")]
    public async Task<ActionResult<ImportarNfeResponse>> ObterEntrada(long id, [FromQuery] long tenantId = 0)
    {
        if (tenantId <= 0) return BadRequest("TenantId e obrigatorio.");
        var entrada = await db.EntradasCompra.AsNoTracking().Include(e => e.Fornecedor).Include(e => e.Itens)
            .SingleOrDefaultAsync(e => e.Id == id && e.TenantId == tenantId);
        return entrada is null ? NotFound() : Ok(ToResponse(entrada, entrada.Fornecedor));
    }

    [HttpPut("entradas/{id:long}/conferencia")]
    public async Task<ActionResult<ImportarNfeResponse>> SalvarConferencia(long id, [FromBody] ConferirNfeRequest request,
        [FromQuery] long tenantId = 0)
    {
        if (tenantId <= 0) return BadRequest("TenantId e obrigatorio.");
        var entrada = await db.EntradasCompra.Include(e => e.Fornecedor).Include(e => e.Itens)
            .SingleOrDefaultAsync(e => e.Id == id && e.TenantId == tenantId);
        if (entrada is null) return NotFound();
        if (entrada.Status == "Conferida") return Conflict("Esta NF-e ja foi conferida.");
        if (request.Itens is null || request.Itens.Count != entrada.Itens.Count ||
            request.Itens.Select(i => i.NumeroItem).Distinct().Count() != entrada.Itens.Count ||
            request.Itens.Any(i => !entrada.Itens.Any(original => original.NumeroItem == i.NumeroItem)))
            return BadRequest("Informe todos os itens da nota, sem repeticoes.");
        if (request.Itens.Any(i => i.QuantidadeRecebida < 0 || i.QuantidadeRecebida >= 100000000000000m ||
            decimal.Round(i.QuantidadeRecebida, 4) != i.QuantidadeRecebida))
            return BadRequest("Informe quantidades recebidas validas, com ate quatro casas decimais.");
        var produtoIds = request.Itens.Where(i => i.ProdutoId.HasValue).Select(i => i.ProdutoId!.Value).Distinct().ToArray();
        var produtosValidos = await db.CadastroItens.AsNoTracking()
            .CountAsync(p => p.EmpresaId == tenantId && produtoIds.Contains(p.Id));
        if (produtosValidos != produtoIds.Length) return BadRequest("Selecione produtos cadastrados nesta empresa.");
        if (request.Concluir && request.Itens.Any(i => i.ProdutoId is null))
            return BadRequest("Associe todos os itens a produtos antes de concluir a conferencia.");
        var recebidos = request.Itens.ToDictionary(i => i.NumeroItem);
        foreach (var item in entrada.Itens)
        {
            var recebido = recebidos[item.NumeroItem];
            item.ProdutoId = recebido.ProdutoId;
            item.QuantidadeRecebida = recebido.QuantidadeRecebida;
        }
        if (request.Concluir) entrada.Status = "Conferida";
        entrada.VersaoEstoque++;
        await new NfeEstoqueService(db).SincronizarAsync(entrada);
        if (!await SalvarAlteracoesAsync()) return Conflict("A nota foi atualizada por outra operacao. Reabra a conferencia e tente novamente.");
        return Ok(ToResponse(entrada, entrada.Fornecedor));
    }

    [HttpPost("importar-nfe")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxXmlBytes + 64 * 1024)]
    public async Task<ActionResult<ImportarNfeResponse>> ImportarNfe([FromForm] IFormFile arquivo, [FromForm] long tenantId = 0)
    {
        if (tenantId <= 0)
        {
            return BadRequest("TenantId e obrigatorio.");
        }

        if (arquivo is null || arquivo.Length == 0)
        {
            return BadRequest("Informe o XML da NF-e.");
        }

        if (arquivo.Length > MaxXmlBytes) return BadRequest("O XML deve ter até 5 MB.");
        XDocument document;
        try
        {
            await using var stream = arquivo.OpenReadStream();
            using var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                Async = true, DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxXmlBytes
            });
            document = await XDocument.LoadAsync(reader, LoadOptions.PreserveWhitespace, HttpContext.RequestAborted);
        }
        catch (XmlException)
        {
            return BadRequest("Arquivo XML invalido ou corrompido.");
        }

        var ns = NotaFiscalXml.Ns;
        var chaveNfe = document.Root?.Element(ns + "protNFe")?.Element(ns + "infProt")?.Element(ns + "chNFe")?.Value ?? "";
        var infNfe = NotaFiscalXml.LerInfoComProtocolo(document.Root, chaveNfe, "1");

        if (infNfe is null)
        {
            return BadRequest("Importe o XML processado de produção, com protocolo de autorização e chave correspondente.");
        }

        var ide = Filho(infNfe, "ide");
        if (Texto(ide, "mod") != "55") return BadRequest("Selecione uma NF-e modelo 55 para entrada em estoque.");
        var emitente = Filho(infNfe, "emit");
        var destinatario = Filho(infNfe, "dest");
        var operacao = Texto(ide, "tpNF");
        if (emitente is null || destinatario is null || operacao is not ("0" or "1"))
            return BadRequest("Confira emitente, destinatário e tipo da operação no XML.");
        var documentoEmpresa = await db.Empresas.AsNoTracking().Where(e => e.Id == tenantId)
            .Select(e => e.Cnpj).SingleOrDefaultAsync(HttpContext.RequestAborted);
        var participante = operacao == "0" ? emitente : destinatario;
        if (documentoEmpresa is null || ApenasDigitos(documentoEmpresa) is not { Length: 14 } cnpj ||
            Texto(participante, "CNPJ") != cnpj)
            return BadRequest("O CNPJ da empresa deve corresponder ao destinatário da compra ou ao emitente da NF-e própria de entrada.");

        var jaImportada = await BuscarImportadaAsync(tenantId, chaveNfe);
        if (jaImportada is not null) return Ok(jaImportada);

        var total = Filho(Filho(infNfe, "total"), "ICMSTot");
        List<EntradaCompraItem> itens;
        try { itens = MontarItens(infNfe); }
        catch (FormatException error) { return BadRequest(error.Message); }
        if (itens.Count == 0) return BadRequest("XML de NF-e sem itens para importar.");
        var fornecedor = await ObterOuCriarFornecedor(tenantId, operacao == "0" ? destinatario : emitente);

        var entrada = new EntradaCompra
        {
            TenantId = tenantId,
            Fornecedor = fornecedor,
            ChaveNfe = chaveNfe,
            NumeroNfe = Texto(ide, "nNF") ?? string.Empty,
            Serie = Texto(ide, "serie") ?? string.Empty,
            Modelo = Texto(ide, "mod") ?? string.Empty,
            DataEmissao = Data(Texto(ide, "dhEmi")),
            DataEntrada = Data(Texto(ide, "dhSaiEnt")),
            TipoOperacao = operacao,
            Finalidade = Texto(ide, "finNFe") ?? string.Empty,
            NaturezaOperacao = Texto(ide, "natOp") ?? string.Empty,
            ValorProdutos = Decimal(total, "vProd"),
            ValorFrete = Decimal(total, "vFrete"),
            ValorSeguro = Decimal(total, "vSeg"),
            ValorDesconto = Decimal(total, "vDesc"),
            ValorOutrasDespesas = Decimal(total, "vOutro"),
            ValorTotal = Decimal(total, "vNF"),
            XmlOriginal = document.ToString(SaveOptions.DisableFormatting),
            Itens = itens
        };

        db.EntradasCompra.Add(entrada);
        await new NfeProdutosService(db).AssociarAsync(entrada);
        await new NfeEstoqueService(db).SincronizarAsync(entrada);
        // Uma unica gravacao usa a transacao implicita do EF, compativel com
        // EnableRetryOnFailure, e salva fornecedor, produtos, nota, itens e saldos atomicamente.
        if (!await SalvarAlteracoesAsync())
        {
            jaImportada = await BuscarImportadaAsync(tenantId, chaveNfe);
            if (jaImportada is not null) return Ok(jaImportada);
            return Conflict("Outra operacao atualizou o cadastro. Importe a nota novamente.");
        }

        return Created($"/api/estoque/entradas/{entrada.Id}", ToResponse(entrada, fornecedor));
    }

    private async Task<ImportarNfeResponse?> BuscarImportadaAsync(long tenantId, string chaveNfe)
    {
        var entrada = await db.EntradasCompra.AsNoTracking().Include(e => e.Fornecedor).Include(e => e.Itens)
            .SingleOrDefaultAsync(e => e.TenantId == tenantId && e.ChaveNfe == chaveNfe, HttpContext.RequestAborted);
        return entrada is null ? null : ToResponse(entrada, entrada.Fornecedor) with { JaImportada = true };
    }

    [HttpPut("entradas/{id:long}/cadastro-produtos")]
    public async Task<ActionResult> AtualizarCadastroProdutos(long id, [FromQuery] long tenantId,
        CancellationToken cancellationToken)
    {
        if (tenantId <= 0) return BadRequest("TenantId e obrigatorio.");
        var entrada = await db.EntradasCompra.AsNoTracking().Include(e => e.Itens)
            .SingleOrDefaultAsync(e => e.Id == id && e.TenantId == tenantId, cancellationToken);
        if (entrada is null) return NotFound();

        var atualizados = await new NfeProdutosService(db).PreencherCodigosXmlAsync(entrada, cancellationToken);
        if (!await SalvarAlteracoesAsync()) return Conflict("O cadastro foi atualizado por outra operação. Tente novamente.");
        return Ok(new { ProdutosAtualizados = atualizados });
    }

    [HttpPost("entradas/{id:long}/produtos")]
    public async Task<ActionResult<ImportarNfeResponse>> CadastrarProdutosPendentes(long id, [FromQuery] long tenantId = 0)
    {
        if (tenantId <= 0) return BadRequest("TenantId e obrigatorio.");
        var entrada = await db.EntradasCompra.Include(e => e.Fornecedor).Include(e => e.Itens)
            .SingleOrDefaultAsync(e => e.Id == id && e.TenantId == tenantId);
        if (entrada is null) return NotFound();
        if (entrada.Status != "Conferida")
        {
            await new NfeProdutosService(db).AssociarAsync(entrada);
            entrada.VersaoEstoque++;
        }
        await new NfeEstoqueService(db).SincronizarAsync(entrada);
        if (!await SalvarAlteracoesAsync()) return Conflict("A nota foi atualizada por outra operacao. Reabra a conferencia e tente novamente.");
        return Ok(ToResponse(entrada, entrada.Fornecedor));
    }

    private async Task<bool> SalvarAlteracoesAsync()
    {
        try { await db.SaveChangesAsync(); return true; }
        catch (DbUpdateConcurrencyException) { return false; }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "IX_Estoques_EntradaCompraItemId" or
                "IX_EntradasCompra_TenantId_ChaveNfe" or "IX_CadastroItens_EmpresaId_SKU" or
                "IX_Marcas_TenantId_Nome" or "IX_Categorias_TenantId_Nome_CategoriaPaiId" })
        { return false; }
    }

    private async Task<Cliente> ObterOuCriarFornecedor(long tenantId, XElement emit)
    {
        var documento = ApenasDigitos(Texto(emit, "CNPJ") ?? Texto(emit, "CPF") ?? string.Empty);
        var fornecedor = await db.Clientes.FirstOrDefaultAsync(cliente =>
            cliente.TenantId == tenantId &&
            cliente.CpfCnpj == documento);

        if (fornecedor is not null)
        {
            if (fornecedor.Relacionamento == RelacionamentoCadastro.Cliente)
            {
                fornecedor.Relacionamento = RelacionamentoCadastro.Ambos;
            }

            return fornecedor;
        }

        var nome = Texto(emit, "xNome") ?? "Fornecedor NF-e";
        fornecedor = new Cliente
        {
            TenantId = tenantId,
            TipoPessoa = documento.Length == 11 ? TipoPessoa.fisica : TipoPessoa.juridica,
            Relacionamento = RelacionamentoCadastro.Fornecedor,
            NomeRazaoSocial = nome,
            NomeFantasia = Texto(emit, "xFant"),
            CpfCnpj = documento,
            InscricaoEstadual = Texto(emit, "IE"),
            IndicadorIe = string.IsNullOrWhiteSpace(Texto(emit, "IE")) ? IndicadorIe.NaoContribuinte : IndicadorIe.Contribuinte,
            ConsumidorFinal = false,
            Ativo = true,
            CriadoEm = DateTime.UtcNow
        };

        db.Clientes.Add(fornecedor);

        return fornecedor;
    }

    private static List<EntradaCompraItem> MontarItens(XElement infNfe)
    {
        var itens = new List<EntradaCompraItem>();

        var numeros = new HashSet<int>();
        foreach (var det in infNfe.Elements(NotaFiscalXml.Ns + "det"))
        {
            var prod = Filho(det, "prod");
            if (prod is null || !int.TryParse(det.Attribute("nItem")?.Value, out var numeroItem) ||
                numeroItem is < 1 or > 990 || !numeros.Add(numeroItem))
                throw new FormatException("O XML possui itens incompletos, com numeração inválida ou repetida.");

            var codigoFornecedor = Texto(prod, "cProd") ?? string.Empty;

            if (!decimal.TryParse(Texto(prod, "qCom"), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var quantidadeComercial) ||
                quantidadeComercial is <= 0 or >= 100_000_000_000m || decimal.Round(quantidadeComercial, 4) != quantidadeComercial ||
                !decimal.TryParse(Texto(prod, "vProd"), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var valorProduto) ||
                valorProduto is < 0 or >= 100_000_000_000m || decimal.Round(valorProduto, 2) != valorProduto ||
                valorProduto / quantidadeComercial >= 1_000_000_000_000m)
                throw new FormatException("O XML possui item com quantidade ou valor inválido para a entrada em estoque.");
            var tributacaoXml = Filho(det, "imposto")?.ToString(SaveOptions.DisableFormatting);

            itens.Add(new EntradaCompraItem
            {
                NumeroItem = numeroItem,
                CodigoFornecedor = codigoFornecedor,
                Ean = Texto(prod, "cEAN"),
                DescricaoXml = Texto(prod, "xProd") ?? string.Empty,
                Ncm = Texto(prod, "NCM"),
                Cest = Texto(prod, "CEST"),
                Cfop = Texto(prod, "CFOP"),
                UnidadeComercial = Texto(prod, "uCom") ?? string.Empty,
                QuantidadeComercial = quantidadeComercial,
                ValorUnitarioComercial = Decimal(prod, "vUnCom"),
                UnidadeTributavel = Texto(prod, "uTrib") ?? string.Empty,
                QuantidadeTributavel = Decimal(prod, "qTrib"),
                ValorUnitarioTributavel = Decimal(prod, "vUnTrib"),
                ValorProduto = valorProduto,
                ValorFrete = Decimal(prod, "vFrete"),
                ValorSeguro = Decimal(prod, "vSeg"),
                ValorDesconto = Decimal(prod, "vDesc"),
                ValorOutrasDespesas = Decimal(prod, "vOutro"),
                QuantidadeRecebida = quantidadeComercial,
                CustoUnitario = quantidadeComercial > 0 ? valorProduto / quantidadeComercial : 0,
                PedidoCompra = Texto(prod, "xPed"),
                ItemPedido = Texto(prod, "nItemPed"),
                TributacaoXml = tributacaoXml
            });
        }

        return itens;
    }

    private static ImportarNfeResponse ToResponse(EntradaCompra entrada, Cliente? fornecedor)
    {
        var itens = entrada.Itens
            .OrderBy(item => item.NumeroItem)
            .Select(item => new ImportarNfeItemResponse(
                item.NumeroItem,
                item.CodigoFornecedor,
                item.Ean,
                item.DescricaoXml,
                item.Ncm,
                item.Cest,
                item.Cfop,
                item.UnidadeComercial,
                item.QuantidadeComercial,
                item.ValorUnitarioComercial,
                item.UnidadeTributavel,
                item.QuantidadeTributavel,
                item.ValorUnitarioTributavel,
                item.ValorProduto,
                item.ValorFrete,
                item.ValorSeguro,
                item.ValorDesconto,
                item.ValorOutrasDespesas,
                item.QuantidadeRecebida,
                item.CustoUnitario,
                item.ProdutoId is not null,
                item.ProdutoId))
            .ToList();

        var produtosIdentificados = itens.Count(item => item.ProdutoIdentificado);

        return new ImportarNfeResponse(
            entrada.Id,
            entrada.ChaveNfe,
            entrada.NumeroNfe,
            entrada.Serie,
            entrada.Modelo,
            entrada.DataEmissao,
            entrada.DataEntrada,
            entrada.NaturezaOperacao,
            fornecedor?.NomeRazaoSocial ?? "Fornecedor nao encontrado",
            fornecedor?.CpfCnpj ?? string.Empty,
            entrada.ValorProdutos,
            entrada.ValorFrete,
            entrada.ValorSeguro,
            entrada.ValorDesconto,
            entrada.ValorOutrasDespesas,
            entrada.ValorTotal,
            itens.Count,
            produtosIdentificados,
            itens.Count - produtosIdentificados,
            itens,
            entrada.Status);
    }

    private static XElement? Filho(XElement? element, string name)
    {
        return element?.Element(NotaFiscalXml.Ns + name);
    }

    private static string? Texto(XElement? element, string name)
    {
        var value = Filho(element, name)?.Value.Trim();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static decimal Decimal(XElement? element, string name)
    {
        var value = Texto(element, name);
        return decimal.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
    }

    private static DateTime? Data(string? value)
    {
        return DateTimeOffset.TryParse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal,
            out var parsed) ? parsed.UtcDateTime : null;
    }

    private static string ApenasDigitos(string value)
    {
        return new string(value.Where(char.IsDigit).ToArray());
    }
}
