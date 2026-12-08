using back.Contracts;
using back.Data;
using back.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using System.Globalization;
using System.Text;

namespace back.Controllers;

[ApiController]
[Route("api/produtos")]
public class ProdutosController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ProdutoListaResponse>> Listar(
        [FromQuery] int empresaId,
        [FromQuery] int pagina = 1,
        [FromQuery] int tamanhoPagina = 50,
        [FromQuery] string? busca = null)
    {
        if (empresaId <= 0)
        {
            return BadRequest("EmpresaId e obrigatorio.");
        }

        pagina = Math.Max(1, pagina);
        tamanhoPagina = Math.Clamp(tamanhoPagina, 10, 100);

        var query = db.CadastroItens
            .AsNoTracking()
            .Where(produto => produto.EmpresaId == empresaId);

        var buscaNormalizada = TextoOuNull(busca);
        if (buscaNormalizada is not null)
        {
            var buscaLower = buscaNormalizada.ToLower();
            query = query.Where(produto =>
                produto.Descricao.ToLower().Contains(buscaLower) ||
                produto.SKU.ToString().Contains(buscaNormalizada) ||
                (produto.Codfabricante != 0
                    ? produto.Codfabricante.ToString().Contains(buscaNormalizada)
                    : produto.CodigoProdutoXml != null && produto.CodigoProdutoXml.ToLower().Contains(buscaLower)));
        }

        var total = await query.CountAsync();
        var totalAtivos = await query.CountAsync(produto => produto.Ativo);
        var produtos = await query
            .OrderBy(produto => produto.Descricao)
            .ThenBy(produto => produto.Id)
            .Skip((int)Math.Min((long)(pagina - 1) * tamanhoPagina, total))
            .Take(tamanhoPagina)
            .Select(produto => new ProdutoResponse(
                produto.Id,
                produto.EmpresaId,
                produto.SKU,
                produto.Codintern,
                produto.Codfabricante,
                produto.Descricao,
                produto.CategoriaId,
                produto.Categoria != null ? produto.Categoria.Nome : string.Empty,
                produto.MarcaId,
                produto.Marca != null ? produto.Marca.Nome : string.Empty,
                produto.FabricanteId,
                produto.Custo,
                produto.Preco,
                produto.EstoqueMinimo,
                produto.EstoqueMaximo,
                produto.NCM,
                produto.CEST,
                produto.OrigemMercadoria,
                produto.AliquotaIpi,
                produto.AliquotaIcms,
                produto.AliquotaMva,
                produto.ImpostosFabricante,
                produto.Ativo, produto.UnidadeComercial,
                produto.Codfabricante != 0 ? produto.Codfabricante.ToString() : produto.CodigoProdutoXml))
            .ToListAsync();

        return Ok(new ProdutoListaResponse(
            pagina,
            tamanhoPagina,
            total,
            totalAtivos,
            total - totalAtivos,
            produtos));
    }

    [HttpPost]
    public async Task<ActionResult<ProdutoResponse>> Criar(CriarProdutoRequest request)
    {
        if (request.EmpresaId <= 0)
        {
            return BadRequest("EmpresaId e obrigatorio.");
        }

        var descricao = TextoOuNull(request.Descricao);
        if (descricao is null)
        {
            return BadRequest("Descricao e obrigatoria.");
        }

        var categoria = await db.Categorias.FirstOrDefaultAsync(categoria =>
            categoria.Id == request.CategoriaId &&
            categoria.TenantId == request.EmpresaId);

        if (categoria is null)
        {
            return BadRequest("Categoria nao encontrada para esta empresa.");
        }

        var marca = await db.Marcas.FirstOrDefaultAsync(marca =>
            marca.Id == request.MarcaId &&
            marca.TenantId == request.EmpresaId);

        if (marca is null)
        {
            return BadRequest("Marca nao encontrada para esta empresa.");
        }

        var skuJaExiste = await db.CadastroItens.AnyAsync(produto =>
            produto.EmpresaId == request.EmpresaId &&
            produto.SKU == request.SKU);

        if (skuJaExiste)
        {
            return Conflict("Ja existe um produto com este SKU para esta empresa.");
        }

        var produtoNovo = new CadastroItens
        {
            EmpresaId = request.EmpresaId,
            SKU = request.SKU,
            Codintern = request.Codintern,
            Codfabricante = request.Codfabricante,
            Descricao = descricao,
            CategoriaId = request.CategoriaId,
            Categoria = categoria,
            MarcaId = request.MarcaId,
            Marca = marca,
            FabricanteId = request.FabricanteId,
            Custo = request.Custo,
            Preco = request.Preco,
            EstoqueMinimo = request.EstoqueMinimo,
            EstoqueMaximo = request.EstoqueMaximo,
            NCM = request.Ncm,
            CEST = request.Cest,
            OrigemMercadoria = TextoOuNull(request.OrigemMercadoria) ?? string.Empty,
            AliquotaIpi = request.AliquotaIpi,
            AliquotaIcms = request.AliquotaIcms,
            AliquotaMva = request.AliquotaMva,
            ImpostosFabricante = TextoOuNull(request.ImpostosFabricante) ?? string.Empty,
            UnidadeComercial = request.UnidadeComercial,
            Ativo = request.Ativo
        };

        db.CadastroItens.Add(produtoNovo);
        await db.SaveChangesAsync();

        return Created($"/api/produtos/{produtoNovo.Id}", ToResponse(produtoNovo));
    }

    [HttpPost("importar-fabricante")]
    [RequestSizeLimit(100_000_000)]
    public async Task<ActionResult<ImportarProdutosFabricanteResponse>> ImportarFabricante(
        [FromForm] int empresaId,
        [FromForm] string fabricante,
        [FromForm] bool atualizarPrecos,
        [FromForm] IFormFile arquivo,
        CancellationToken token)
    {
        if (empresaId <= 0)
        {
            return BadRequest("EmpresaId e obrigatorio.");
        }

        if (arquivo.Length == 0)
        {
            return BadRequest("Arquivo vazio.");
        }

        var fabricanteNormalizado = TextoOuNull(fabricante)?.ToUpperInvariant();
        if (fabricanteNormalizado is not "STELLANTIS")
        {
            return BadRequest("Fabricante nao suportado para importacao.");
        }

        var erros = new List<string>();
        var lidas = 0;
        var ignoradas = 0;
        var itensPorSku = new Dictionary<int, StellantisItem>();

        using var stream = arquivo.OpenReadStream();
        using var reader = new StreamReader(stream, Encoding.Latin1, detectEncodingFromByteOrderMarks: true);

        while (await reader.ReadLineAsync(token) is { } line)
        {
            lidas++;

            if (string.IsNullOrWhiteSpace(line))
            {
                ignoradas++;
                continue;
            }

            if (!TryParseStellantis(line, out var item, out var erro))
            {
                ignoradas++;
                if (erros.Count < 50)
                {
                    erros.Add($"Linha {lidas}: {erro}");
                }
                continue;
            }

            itensPorSku[item.CodigoProduto] = item;
        }

        if (itensPorSku.Count == 0)
            return BadRequest("O arquivo não contém registros Stellantis válidos.");

        (int Criados, int Atualizados) resultado;
        try
        {
            resultado = await db.Database.CreateExecutionStrategy().ExecuteAsync(
                () => GravarImportacao(empresaId, atualizarPrecos, itensPorSku, token));
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Conflict("O cadastro mudou durante a importação. Tente importar o arquivo novamente.");
        }

        return Ok(new ImportarProdutosFabricanteResponse(
            "Stellantis", arquivo.FileName, lidas, resultado.Criados, resultado.Atualizados, ignoradas, erros,
            Array.Empty<ProdutoResponse>()));
    }

    private async Task<(int Criados, int Atualizados)> GravarImportacao(
        int empresaId, bool atualizarPrecos, Dictionary<int, StellantisItem> itensPorSku, CancellationToken token)
    {
        db.ChangeTracker.Clear();
        await using var transacao = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(token) : null;
        var criados = 0;
        var atualizados = 0;
        var marca = await ObterOuCriarMarca(empresaId, "Stellantis", "STELLANTIS", token);
        var categorias = await db.Categorias.Where(c => c.TenantId == empresaId && c.CategoriaPaiId == null &&
            c.Nome.StartsWith("Stellantis ")).OrderBy(c => c.Id).ToListAsync(token);
        var categoriasPorNome = categorias.GroupBy(c => c.Nome, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(grupo => grupo.Key, grupo => grupo.First(), StringComparer.OrdinalIgnoreCase);
        foreach (var categoriaCodigo in itensPorSku.Values.Select(item => item.CategoriaCodigo).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            GarantirCategoria(empresaId, categoriaCodigo, categoriasPorNome);
        }

        var produtosPorSku = await db.CadastroItens
            .Where(produto => produto.EmpresaId == empresaId)
            .ToDictionaryAsync(produto => produto.SKU, token);

        foreach (var item in itensPorSku.Values)
        {
            var categoria = categoriasPorNome[$"Stellantis {item.CategoriaCodigo}"];
            var produto = produtosPorSku.GetValueOrDefault(item.CodigoProduto);

            if (produto is null)
            {
                produto = new CadastroItens
                {
                    EmpresaId = empresaId,
                    SKU = item.CodigoProduto,
                    Codintern = item.CodigoProduto,
                    Codfabricante = item.CodigoProduto,
                    Descricao = item.Descricao,
                    CategoriaId = categoria.Id,
                    Categoria = categoria,
                    MarcaId = marca.Id,
                    Marca = marca,
                    FabricanteId = (int)marca.Id,
                    Custo = item.Preco,
                    Preco = item.Preco,
                    EstoqueMinimo = 0,
                    EstoqueMaximo = 0,
                    NCM = item.Ncm,
                    CEST = 0,
                    OrigemMercadoria = item.Origem,
                    AliquotaIpi = item.AliquotaIpi,
                    AliquotaIcms = item.AliquotaIcms,
                    AliquotaMva = item.AliquotaMva,
                    ImpostosFabricante = item.ImpostosRaw,
                    Ativo = true
                };

                db.CadastroItens.Add(produto);
                produtosPorSku[item.CodigoProduto] = produto;
                criados++;
            }
            else
            {
                produto.Descricao = item.Descricao;
                produto.CategoriaId = categoria.Id;
                produto.Categoria = categoria;
                produto.MarcaId = marca.Id;
                produto.Marca = marca;
                produto.FabricanteId = (int)marca.Id;
                produto.NCM = item.Ncm;
                produto.OrigemMercadoria = item.Origem;
                produto.AliquotaIpi = item.AliquotaIpi;
                produto.AliquotaIcms = item.AliquotaIcms;
                produto.AliquotaMva = item.AliquotaMva;
                produto.ImpostosFabricante = item.ImpostosRaw;
                produto.Ativo = true;

                if (atualizarPrecos)
                {
                    produto.Custo = item.Preco;
                    produto.Preco = item.Preco;
                    produto.AtualizarPrecoPelaMargem();
                }

                atualizados++;
            }
        }

        await db.SaveChangesAsync(token);
        if (transacao is not null) await transacao.CommitAsync(token);
        return (criados, atualizados);
    }

    private async Task<Marca> ObterOuCriarMarca(int empresaId, string nome, string codigo, CancellationToken token)
    {
        var marca = await db.Marcas.FirstOrDefaultAsync(marca =>
            marca.TenantId == empresaId &&
            (marca.Codigo == codigo || marca.Nome.ToLower() == nome.ToLower()), token);

        if (marca is not null)
        {
            return marca;
        }

        marca = new Marca
        {
            TenantId = empresaId,
            Nome = nome,
            Codigo = codigo,
            Descricao = "Criada automaticamente na importacao de produtos.",
            Ativo = true,
            CriadoEm = DateTime.UtcNow
        };

        db.Marcas.Add(marca);
        await db.SaveChangesAsync(token);
        return marca;
    }

    private void GarantirCategoria(
        int empresaId,
        string categoriaCodigo,
        Dictionary<string, Categoria> categoriasPorNome)
    {
        var nome = $"Stellantis {categoriaCodigo}";
        if (categoriasPorNome.ContainsKey(nome)) return;

        var categoria = new Categoria
        {
            TenantId = empresaId,
            Nome = nome,
            Descricao = $"Categoria do arquivo Stellantis: {categoriaCodigo}",
            Icone = "category",
            Ordem = 0,
            Ativo = true,
            CriadoEm = DateTime.UtcNow
        };

        db.Categorias.Add(categoria);
        categoriasPorNome[nome] = categoria;
    }

    private static bool TryParseStellantis(string line, out StellantisItem item, out string erro)
    {
        item = default!;
        erro = string.Empty;

        if (line.Length < 163)
        {
            erro = "registro menor que o layout esperado.";
            return false;
        }

        var codigo = Inteiro(line, 0, 12);
        var descricao = Campo(line, 12, 15);
        var categoriaCodigo = Campo(line, 35, 6);
        var ncm = Inteiro(line, 41, 8);
        var origem = Campo(line, 49, 1);
        if (!long.TryParse(Campo(line, 163, 16), NumberStyles.None, CultureInfo.InvariantCulture, out var centavos))
        {
            erro = "preço ausente ou inválido.";
            return false;
        }
        var preco = centavos / 100.0;
        var impostosRaw = Campo(line, 135, 26);
        var aliquotaIpi = Percentual(line, 135, 6, 2);
        var aliquotaIcms = Percentual(line, 141, 6, 3);
        var aliquotaMva = Percentual(line, 147, 6, 3);

        if (codigo <= 0)
        {
            erro = "codigo do produto invalido.";
            return false;
        }

        if (descricao.Length == 0)
        {
            erro = "descricao vazia.";
            return false;
        }

        item = new StellantisItem(codigo, descricao, categoriaCodigo, ncm, origem, preco, aliquotaIpi, aliquotaIcms, aliquotaMva, impostosRaw);
        return true;
    }

    private static ProdutoResponse ToResponse(CadastroItens produto)
    {
        return new ProdutoResponse(
            produto.Id,
            produto.EmpresaId,
            produto.SKU,
            produto.Codintern,
            produto.Codfabricante,
            produto.Descricao,
            produto.CategoriaId,
            produto.Categoria?.Nome ?? string.Empty,
            produto.MarcaId,
            produto.Marca?.Nome ?? string.Empty,
            produto.FabricanteId,
            produto.Custo,
            produto.Preco,
            produto.EstoqueMinimo,
            produto.EstoqueMaximo,
            produto.NCM,
            produto.CEST,
            produto.OrigemMercadoria,
            produto.AliquotaIpi,
            produto.AliquotaIcms,
            produto.AliquotaMva,
            produto.ImpostosFabricante,
            produto.Ativo, produto.UnidadeComercial,
            produto.Codfabricante != 0 ? produto.Codfabricante.ToString(CultureInfo.InvariantCulture) : produto.CodigoProdutoXml);
    }

    private static string? TextoOuNull(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static string Campo(string value, int start, int length)
    {
        if (value.Length <= start)
        {
            return string.Empty;
        }

        return value.Substring(start, Math.Min(length, value.Length - start)).Trim();
    }

    private static int Inteiro(string value, int start, int length)
    {
        var digits = new string(Campo(value, start, length).Where(char.IsDigit).ToArray());
        return int.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
    }

    private static decimal Percentual(string value, int start, int length, int casas)
    {
        var divisor = (decimal)Math.Pow(10, casas);
        return divisor == 0 ? 0 : Inteiro(value, start, length) / divisor;
    }

    private record StellantisItem(
        int CodigoProduto,
        string Descricao,
        string CategoriaCodigo,
        int Ncm,
        string Origem,
        double Preco,
        decimal AliquotaIpi,
        decimal AliquotaIcms,
        decimal AliquotaMva,
        string ImpostosRaw);
}
