using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using back.Data;
using back.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace back.Services;

public sealed class CertificadoFiscalService(AppDbContext db, TenantContext tenant, IDataProtectionProvider protection)
{
    public Task<CertificadoFiscalResponse?> ObterAsync(CancellationToken token) =>
        db.CertificadosFiscais.AsNoTracking().Select(c => new CertificadoFiscalResponse(c.NomeArquivo, c.Validade))
            .SingleOrDefaultAsync(token);

    public async Task<CertificadoFiscalResponse> SalvarAsync(string nomeArquivo, string base64, string password, CancellationToken token)
    {
        nomeArquivo = Path.GetFileName(nomeArquivo.Replace('\\', '/')).Trim();
        var extensao = Path.GetExtension(nomeArquivo).ToLowerInvariant();
        if (nomeArquivo.Length > 255 || nomeArquivo.Any(char.IsControl) || extensao is not (".pfx" or ".p12"))
            throw new ArgumentException("Informe um arquivo de certificado .pfx ou .p12 com nome válido.");

        using var certificado = SefazEventosService.CarregarCertificado(base64, password);
        var cnpj = await db.Empresas.AsNoTracking().Select(e => e.Cnpj).SingleOrDefaultAsync(token);
        NfeAssinatura.ValidarTitular(certificado, new string((cnpj ?? "").Where(char.IsAsciiDigit).ToArray()));
        using var rsa = certificado.GetRSAPrivateKey() ?? throw new ArgumentException("O certificado deve possuir chave RSA.");

        var registro = await db.CertificadosFiscais.SingleOrDefaultAsync(token);
        if (registro is null)
        {
            registro = new CertificadoFiscal { EmpresaId = tenant.EmpresaId, UsuarioId = tenant.UsuarioId };
            db.CertificadosFiscais.Add(registro);
        }
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new Credenciais(base64, password));
        try { registro.CredenciaisProtegidas = Protetor().Protect(bytes); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
        registro.NomeArquivo = nomeArquivo;
        registro.Validade = certificado.NotAfter.ToUniversalTime();
        await db.SaveChangesAsync(token);
        return new(registro.NomeArquivo, registro.Validade);
    }

    public async Task RemoverAsync(CancellationToken token)
    {
        var registro = await db.CertificadosFiscais.SingleOrDefaultAsync(token);
        if (registro is null) return;
        db.CertificadosFiscais.Remove(registro);
        await db.SaveChangesAsync(token);
    }

    public async Task<X509Certificate2> CarregarAsync(string? base64, string? password, CancellationToken token)
    {
        if (!string.IsNullOrEmpty(base64) || !string.IsNullOrEmpty(password))
            return SefazEventosService.CarregarCertificado(base64, password);

        var protegido = await db.CertificadosFiscais.AsNoTracking()
            .Select(c => c.CredenciaisProtegidas).SingleOrDefaultAsync(token);
        if (protegido is null)
            throw new ArgumentException("Cadastre o certificado A1 em Configurações > Certificado e Tributações.");

        Credenciais credenciais;
        try
        {
            var bytes = Protetor().Unprotect(protegido);
            try { credenciais = JsonSerializer.Deserialize<Credenciais>(bytes) ?? throw new JsonException(); }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        catch (Exception error) when (error is CryptographicException or JsonException)
        {
            throw new ArgumentException("O certificado salvo não pôde ser aberto. Cadastre o certificado A1 novamente.");
        }
        return SefazEventosService.CarregarCertificado(credenciais.Base64, credenciais.Password);
    }

    private IDataProtector Protetor() => protection.CreateProtector("AutoParts.CertificadoFiscal.v1",
        tenant.EmpresaId.ToString(CultureInfo.InvariantCulture), tenant.UsuarioId.ToString(CultureInfo.InvariantCulture));

    private sealed record Credenciais(string Base64, string Password);
}

public sealed record CertificadoFiscalResponse(string NomeArquivo, DateTime Validade);
