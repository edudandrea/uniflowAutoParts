using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Schema;
using back.Contracts;
using back.Data;
using back.Models;
using back.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace back.Controllers;

[ApiController]
[Route("api/notas-fiscais")]
public sealed class EmissaoNfeController(AppDbContext db, TenantContext tenant, NfeAutorizacaoService sefaz, SefazEventosService eventos,
    CertificadoFiscalService certificados) : ControllerBase
{
    [HttpPost("emitir")]
    [RequestSizeLimit(2_000_000)]
    public async Task<IActionResult> Emitir(EmitirNfeRequest request, CancellationToken token)
    {
        if (tenant.EmpresaId <= 0) return Unauthorized();
        await using var gate = await FiscalLock.AdquirirAsync(db, tenant.EmpresaId, token);
        if (gate is null) return Conflict("Existe uma emissao em andamento para esta empresa.");
        // Preserve o formato anterior para recuperar tentativas já registradas.
        var dados = JsonSerializer.Serialize(new { request.ClienteId, request.Ambiente, request.Serie, request.Natureza,
            request.Cfop, request.Modelo, request.Desconto, request.Frete, request.Despesas, request.Observacoes,
            request.Itens, request.Pagamentos, request.Destinatario, request.ModalidadeFrete, request.IndicadorPresenca });
        if (request.Csosn is not null) dados += "|CSOSN:" + request.Csosn;
        if (request.VendaOrigemId is not null) dados += "|VENDA:" + request.VendaOrigemId;
        if (request.RetiradaNoEstabelecimento) dados += "|RETIRADA";
        if (request.ConfirmacoesPix is { Count: > 0 } confirmacoes)
            dados += "|PIX:" + string.Join(",", confirmacoes.Order());
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(dados)));
        var existing = await db.NotasFiscais.SingleOrDefaultAsync(n => n.EmpresaId == tenant.EmpresaId && n.SolicitacaoId == request.SolicitacaoId, token);
        if (existing is not null)
            return existing.HashSolicitacao == hash ? Ok(ToResponse(existing)) : Conflict("Esta solicitacao ja esta vinculada a outra nota. Consulte a nota antes de alterar a venda.");
        try
        {
            long? origemId = null;
            var solicitacoesVenda = new List<Guid> { request.SolicitacaoId };
            if (request.VendaOrigemId is { } origem)
            {
                var anterior = await db.NotasFiscais.SingleOrDefaultAsync(n => n.Id == origem && n.EmpresaId == tenant.EmpresaId, token);
                if (anterior is null) return BadRequest("Venda de origem nao encontrada.");
                origemId = anterior.VendaOrigemId ?? anterior.Id;
                var revisoes = await db.NotasFiscais.Where(n => n.EmpresaId == tenant.EmpresaId && (n.Id == origemId || n.VendaOrigemId == origemId)).ToListAsync(token);
                if (revisoes.Any(n => n.Situacao != "Rejeitada" || n.XmlEnvioNfe.Length == 0))
                    return Conflict("Somente vendas com todas as tentativas rejeitadas podem ter uma nova revisao fiscal. Consulte a nota pendente no menu NF-e.");
                solicitacoesVenda.AddRange(revisoes.Where(n => n.SolicitacaoId.HasValue).Select(n => n.SolicitacaoId!.Value));
            }
            var erroPagamento = await ValidarPagamentos(request, solicitacoesVenda, token);
            if (erroPagamento is not null) return BadRequest(erroPagamento);
            var empresa = await db.Empresas.SingleAsync(e => e.Id == tenant.EmpresaId, token);
            var config = await db.ConfiguracoesFiscais.SingleOrDefaultAsync(c => c.EmpresaId == tenant.EmpresaId, token) ?? new ConfiguracaoFiscal { EmpresaId = tenant.EmpresaId };
            var tax = await db.ConfiguracoesTributarias.SingleOrDefaultAsync(c => c.EmpresaId == tenant.EmpresaId, token);
            if (tax is null) return BadRequest("Configure a tributacao da empresa antes de emitir.");
            var cliente = await db.Clientes.Include(c => c.CadastroEndereco).Include(c => c.Enderecos).SingleOrDefaultAsync(c => c.Id == request.ClienteId && c.TenantId == tenant.EmpresaId, token);
            if (cliente is null) return BadRequest("Cliente nao encontrado na empresa.");
            if (request.Itens is null) return BadRequest("Informe os itens da venda.");
            var ids = request.Itens.Select(i => i.ProdutoId).ToArray();
            var produtos = await db.CadastroItens.Where(p => p.EmpresaId == tenant.EmpresaId && ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, token);
            var numeracao = await db.NumeracoesNfe.SingleOrDefaultAsync(n => n.EmpresaId == tenant.EmpresaId && n.Ambiente == config.Ambiente && n.Serie == request.Serie, token);
            var numero = Math.Max(numeracao?.ProximoNumero ?? 1, await EmitenteFiscalController.ProximoLivre(db, tenant.EmpresaId, config.Ambiente, request.Serie, token));
            using var cert = await certificados.CarregarAsync(request.Base64, request.Password, token);
            var nota = NfeGerador.Criar(empresa, config, tax, cliente, produtos, request, numero, tenant.UsuarioId, cert);
            nota.HashSolicitacao = hash; nota.VendaOrigemId = origemId;
            db.NotasFiscais.Add(nota);
            if (numeracao is null) { numeracao = new NumeracaoNfe { EmpresaId = tenant.EmpresaId, Ambiente = config.Ambiente, Serie = request.Serie }; db.NumeracoesNfe.Add(numeracao); }
            numeracao.ProximoNumero = checked(numero + 1);
            // Uma gravação usa a transação implícita do EF, compatível com EnableRetryOnFailure.
            // Confirma nota, itens, numeração e baixa da venda juntos antes de qualquer chamada externa.
            await new NfeEstoqueSaidaService(db).SincronizarAsync(nota, token);
            await db.SaveChangesAsync(token);
            await using var noteGate = await FiscalLock.AdquirirAsync(db, -nota.Id, CancellationToken.None);
            if (noteGate is null) return Ok(ToResponse(nota));
            await Transmitir(nota, cert, token);
            return Ok(ToResponse(nota));
        }
        catch (Exception e) when (e is ArgumentException or CryptographicException or XmlSchemaException)
        { return BadRequest(e is CryptographicException ? "Certificado A1 invalido ou senha incorreta." : e.Message); }
        catch (DbUpdateException e) when (e.InnerException is Npgsql.PostgresException { SqlState: "23505" })
        { return Conflict("A solicitacao ou numeracao ja foi registrada. Consulte as notas antes de repetir a operacao."); }
    }

    private async Task<string?> ValidarPagamentos(EmitirNfeRequest request, List<Guid> solicitacoesVenda, CancellationToken token)
    {
        if (request.Pagamentos is not { Count: > 0 and <= 100 } || request.SolicitacaoId == Guid.Empty)
            return "Informe os pagamentos e a identificação da venda.";
        if (request.Pagamentos.Any(p => p.Forma is "Cartão de crédito" or "Cartão de débito" or "Boleto"))
            return "O C6 precisa confirmar o cartão ou registrar o boleto antes da emissão. A integração bancária está indisponível.";

        var valoresPix = request.Pagamentos.Where(p => p.Forma is "Pix" or "Pix (estatico)").Select(p => p.Valor).Order().ToArray();
        var ids = request.ConfirmacoesPix ?? [];
        if (ids.Count != valoresPix.Length || ids.Distinct().Count() != ids.Count)
            return "Confirme cada pagamento Pix antes de emitir a nota.";
        var confirmacoes = await db.ConfirmacoesPix.AsNoTracking()
            .Where(p => solicitacoesVenda.Contains(p.VendaId)).ToListAsync(token);
        return confirmacoes.Count == ids.Count &&
            confirmacoes.All(p => p.ClienteId == request.ClienteId && ids.Contains(p.Id)) &&
            valoresPix.SequenceEqual(confirmacoes.Select(p => p.Valor).Order())
            ? null
            : "Confira se os pagamentos Pix confirmados correspondem ao cliente e aos valores desta venda.";
    }

    [HttpPost("{id:long}/autorizacao/consultar")]
    public async Task<IActionResult> Consultar(long id, CertificadoRequest request, CancellationToken token)
    {
        await using var gate = await FiscalLock.AdquirirAsync(db, -id, token);
        if (gate is null) return Conflict("Existe uma operacao em andamento nesta nota.");
        var nota = await db.NotasFiscais.SingleOrDefaultAsync(n => n.Id == id && n.EmpresaId == tenant.EmpresaId, token);
        if (nota is null) return NotFound();
        if (nota.XmlEnvioNfe.Length == 0) return BadRequest("Utilize a consulta da nota importada.");
        if (nota.Situacao is "Autorizada" or "Cancelada" or "Rejeitada") return Ok(ToResponse(nota));
        try
        {
            using var cert = await certificados.CarregarAsync(request.Base64, request.Password, token);
            NfeAssinatura.ValidarTitular(cert, nota.ChaveAcesso.Substring(6, 14));
            var retorno = nota.Recibo.Length > 0 ? await sefaz.ConsultarReciboAsync(nota, cert, token) : new System.Xml.Linq.XDocument(await eventos.ConsultarAsync(nota, cert, token));
            NfeAutorizacaoService.AplicarRetorno(nota, retorno);
            await new NfeEstoqueSaidaService(db).SincronizarAsync(nota, CancellationToken.None);
            await db.SaveChangesAsync(CancellationToken.None);
            return Ok(ToResponse(nota));
        }
        catch (Exception e) when (e is ArgumentException or CryptographicException) { return BadRequest("Nao foi possivel validar o certificado: " + e.Message); }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or XmlException)
        { return Problem(statusCode: 502, detail: "Consulta sem confirmacao. A nota mantem a mesma chave e deve ser consultada novamente."); }
    }

    [HttpPost("{id:long}/autorizacao/reenviar")]
    public async Task<IActionResult> Reenviar(long id, CertificadoRequest request, CancellationToken token)
    {
        await using var companyGate = await FiscalLock.AdquirirAsync(db, tenant.EmpresaId, token);
        if (companyGate is null) return Conflict("Existe uma emissao em andamento para esta empresa.");
        await using var gate = await FiscalLock.AdquirirAsync(db, -id, token);
        if (gate is null) return Conflict("Existe uma operacao em andamento nesta nota.");
        var nota = await db.NotasFiscais.SingleOrDefaultAsync(n => n.Id == id && n.EmpresaId == tenant.EmpresaId, token);
        if (nota is null) return NotFound();
        var origemId = nota.VendaOrigemId ?? nota.Id;
        if (await db.NotasFiscais.AnyAsync(n => n.EmpresaId == tenant.EmpresaId && n.VendaOrigemId == origemId && n.Id > id, token))
            return Conflict("Esta tentativa foi substituida por uma revisao fiscal. Consulte a nota mais recente da venda.");
        if (!PodeReenviar(nota.Tipo, nota.Situacao, nota.CodigoAutorizacao, nota.XmlEnvioNfe.Length > 0, nota.Recibo.Length > 0))
            return Conflict("Consulte a SEFAZ antes de reenviar. O reenvio exige XML salvo e nota rejeitada ou nao localizada, sem recibo pendente.");
        try
        {
            using var cert = await certificados.CarregarAsync(request.Base64, request.Password, token);
            NfeAssinatura.ValidarTitular(cert, nota.ChaveAcesso.Substring(6, 14));
            if (await db.NotaFiscalEventos.AnyAsync(e => e.NotaFiscalId == id && (e.Situacao == "Pendente" || e.Situacao == "Indeterminado"), token))
                return Conflict("Existe evento sem confirmacao. Consulte a nota antes de reenviar.");
            // Reconfirma a ausencia na autorizadora antes de qualquer retransmissao.
            using var consultaTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            consultaTimeout.CancelAfter(TimeSpan.FromSeconds(20)); // Preconsulta + transmissao (60s) cabem no prazo do proxy (90s).
            var consulta = new System.Xml.Linq.XDocument(await eventos.ConsultarAsync(nota, cert, consultaTimeout.Token));
            NfeAutorizacaoService.AplicarRetorno(nota, consulta);
            await new NfeEstoqueSaidaService(db).SincronizarAsync(nota, CancellationToken.None);
            await db.SaveChangesAsync(CancellationToken.None);
            if (nota.Situacao != "Processando" || nota.CodigoAutorizacao != "217") return Ok(ToResponse(nota));
            nota.CodigoAutorizacao = ""; nota.MotivoAutorizacao = "Reenvio do mesmo XML assinado em andamento.";
            await db.SaveChangesAsync(token);
            await Transmitir(nota, cert, token);
            return Ok(ToResponse(nota));
        }
        catch (Exception e) when (e is ArgumentException or CryptographicException) { return BadRequest(e.Message); }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or XmlException)
        { return Problem(statusCode: 502, detail: "Nao foi possivel confirmar a situacao na SEFAZ antes do reenvio. Nenhum novo XML foi transmitido nesta tentativa; consulte a mesma nota."); }
    }

    private async Task Transmitir(NotaFiscal nota, System.Security.Cryptography.X509Certificates.X509Certificate2 cert, CancellationToken token)
    {
        try
        {
            var result = await sefaz.AutorizarAsync(nota, cert, token);
            NfeAutorizacaoService.AplicarRetorno(nota, result);
            await new NfeEstoqueSaidaService(db).SincronizarAsync(nota, CancellationToken.None);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or XmlException)
        {
            nota.MotivoAutorizacao = "Sem confirmacao da SEFAZ. Consulte a mesma nota antes de qualquer novo envio.";
        }
        await db.SaveChangesAsync(CancellationToken.None);
    }
    public static EmissaoNfeResponse ToResponse(NotaFiscal n) => new(n.Id, n.Numero, n.Serie, n.ChaveAcesso, n.Ambiente,
        n.Situacao, n.CodigoAutorizacao, n.MotivoAutorizacao, n.Protocolo,
        PodeReenviar(n.Tipo, n.Situacao, n.CodigoAutorizacao, n.XmlEnvioNfe.Length > 0, n.Recibo.Length > 0), LerCfop(n.XmlEnvioNfe));

    private static string? LerCfop(string xml)
    {
        if (xml.Length == 0) return null;
        try { return NotaFiscalXml.Ler(xml).Descendants(NotaFiscalXml.Ns + "CFOP").FirstOrDefault()?.Value; }
        catch (XmlException) { return null; }
    }
    public static bool PodeReenviar(string tipo, string situacao, string codigo, bool temXml, bool temRecibo)
        => tipo == "NFe" && temXml && !temRecibo && (situacao == "Rejeitada" || situacao == "Processando" && codigo == "217");
}
