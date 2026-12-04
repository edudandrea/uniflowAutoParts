using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using back.Data;
using back.Models;
using back.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace back.Controllers;

[ApiController]
[Route("api/formas-pagamento/c6/{produto}")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class IntegracaoC6Controller(AppDbContext db, TenantContext tenant, IDataProtectionProvider protection) : ControllerBase
{
    private const int LimiteArquivo = 64 * 1024;

    [HttpGet]
    public async Task<ActionResult<IntegracaoC6Response>> Consultar(string produto, CancellationToken token)
    {
        if (produto is not ("boleto" or "cartoes")) return NotFound();
        var configuracao = await db.IntegracoesC6.AsNoTracking().Where(c => c.Produto == produto)
            .Select(c => new IntegracaoC6Response(c.Ambiente, c.ClientId, true)).SingleOrDefaultAsync(token);
        return Ok(configuracao ?? new IntegracaoC6Response("homologacao", "", false));
    }

    [HttpPut]
    [RequestSizeLimit(144 * 1024)]
    public async Task<ActionResult<IntegracaoC6Response>> Salvar(string produto, [FromForm] IntegracaoC6Request request, CancellationToken token)
    {
        if (produto is not ("boleto" or "cartoes")) return NotFound();
        if (request.Ambiente is not ("homologacao" or "producao")) return BadRequest("Selecione o ambiente do C6.");
        var clientId = request.ClientId?.Trim();
        var segredo = request.ClientSecret?.Trim();
        if (string.IsNullOrEmpty(clientId) || clientId.Length > 256)
            return BadRequest("Informe um Client ID de até 256 caracteres.");
        if (segredo?.Length > 1024)
            return BadRequest("Informe um Client Secret de até 1.024 caracteres.");

        string? parPem = null;
        if (request.Certificado is not null || request.ChavePrivada is not null)
        {
            if (request.Certificado?.Length is not (> 0 and <= LimiteArquivo) ||
                request.ChavePrivada?.Length is not (> 0 and <= LimiteArquivo))
                return BadRequest("Envie o certificado e a chave privada juntos. Cada arquivo pode ter até 64 KB.");
            using var certReader = new StreamReader(request.Certificado.OpenReadStream());
            using var keyReader = new StreamReader(request.ChavePrivada.OpenReadStream());
            var certificado = await certReader.ReadToEndAsync(token);
            var chave = await keyReader.ReadToEndAsync(token);
            try
            {
                using var certificadoC6 = X509Certificate2.CreateFromPem(certificado, chave);
            }
            catch (CryptographicException)
            {
                return BadRequest("Envie um certificado PEM do C6 e a chave privada correspondente.");
            }
            parPem = JsonSerializer.Serialize(new { Certificado = certificado, ChavePrivada = chave });
        }

        await using var gate = await FiscalLock.AdquirirAsync(db, tenant.EmpresaId, token);
        if (gate is null) return Conflict("Há uma operação em andamento na empresa. Tente novamente.");
        var configuracao = await db.IntegracoesC6.SingleOrDefaultAsync(c => c.Produto == produto, token);
        if ((configuracao is null || configuracao.Ambiente != request.Ambiente || configuracao.ClientId != clientId) &&
            (string.IsNullOrEmpty(segredo) || parPem is null))
            return BadRequest("Informe o Client Secret, o certificado e a chave privada para o ambiente e Client ID selecionados.");

        if (configuracao is null)
        {
            configuracao = new IntegracaoC6 { EmpresaId = tenant.EmpresaId, Produto = produto };
            db.IntegracoesC6.Add(configuracao);
        }
        var protetor = protection.CreateProtector("AutoParts.C6.v1", tenant.EmpresaId.ToString(CultureInfo.InvariantCulture), produto);
        configuracao.Ambiente = request.Ambiente;
        configuracao.ClientId = clientId;
        if (!string.IsNullOrEmpty(segredo)) configuracao.SegredoProtegido = protetor.CreateProtector("ClientSecret").Protect(segredo);
        if (parPem is not null) configuracao.CertificadoProtegido = protetor.CreateProtector("Certificado").Protect(parPem);
        await db.SaveChangesAsync(token);
        return Ok(new IntegracaoC6Response(configuracao.Ambiente, configuracao.ClientId, true));
    }
}

public sealed class IntegracaoC6Request
{
    public string? Ambiente { get; init; }
    public string? ClientId { get; init; }
    public string? ClientSecret { get; init; }
    public IFormFile? Certificado { get; init; }
    public IFormFile? ChavePrivada { get; init; }
}

public sealed record IntegracaoC6Response(string Ambiente, string ClientId, bool Configurada);
