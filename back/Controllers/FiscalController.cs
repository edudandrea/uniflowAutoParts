using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using back.Data;
using back.Services;

namespace back.Controllers;

[ApiController]
[Route("api/fiscal")]
public class FiscalController(AppDbContext db, TenantContext tenant, CertificadoFiscalService certificados) : ControllerBase
{
    [HttpGet("certificado")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> ObterCertificado(CancellationToken token)
    {
        if (tenant.UsuarioId <= 0) return Unauthorized();
        var certificado = await certificados.ObterAsync(token);
        return certificado is null ? NoContent() : Ok(certificado);
    }

    [HttpPut("certificado")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(1_048_576)]
    public async Task<IActionResult> SalvarCertificado(IFormFile arquivo, [FromForm] string password, CancellationToken token)
    {
        if (tenant.UsuarioId <= 0) return Unauthorized();
        if (arquivo.Length is 0 or > 1_000_000) return BadRequest("O certificado deve ter até 1 MB.");
        await using var gate = await FiscalLock.AdquirirAsync(db, tenant.EmpresaId, token);
        if (gate is null) return Conflict("Há uma operação fiscal em andamento. Tente novamente.");
        var bytes = new byte[arquivo.Length];
        try
        {
            await using var stream = arquivo.OpenReadStream();
            await stream.ReadExactlyAsync(bytes, token);
            return Ok(await certificados.SalvarAsync(arquivo.FileName, Convert.ToBase64String(bytes), password, token));
        }
        catch (Exception error) when (error is ArgumentException or CryptographicException)
        {
            return Problem(statusCode: 400, detail: error is ArgumentException ? error.Message : "Arquivo de certificado inválido ou senha incorreta.");
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    [HttpDelete("certificado")]
    public async Task<IActionResult> RemoverCertificado(CancellationToken token)
    {
        if (tenant.UsuarioId <= 0) return Unauthorized();
        await using var gate = await FiscalLock.AdquirirAsync(db, tenant.EmpresaId, token);
        if (gate is null) return Conflict("Há uma operação fiscal em andamento. Tente novamente.");
        await certificados.RemoverAsync(token);
        return NoContent();
    }

    [HttpPost("sefaz/status")]
    [RequestSizeLimit(1_500_000)]
    public async Task<IActionResult> ConsultarStatus(CertificadoRequest request, CancellationToken cancellationToken)
    {
        if (tenant.EmpresaId <= 0) return Unauthorized();
        var ambiente = await db.ConfiguracoesFiscais.AsNoTracking().Where(c => c.EmpresaId == tenant.EmpresaId)
            .Select(c => (int?)c.Ambiente).SingleOrDefaultAsync(cancellationToken) ?? 2;
        try
        {
            using var certificate = await certificados.CarregarAsync(request.Base64, request.Password, cancellationToken);
            using var handler = new HttpClientHandler { AllowAutoRedirect = false };
            handler.ClientCertificates.Add(certificate);
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
            var envelope = SefazAmbientes.EnvelopeStatus(ambiente);
            using var content = new StringContent(envelope, Encoding.UTF8, "application/soap+xml");
            content.Headers.ContentType!.Parameters.Add(new System.Net.Http.Headers.NameValueHeaderValue(
                "action", "\"http://www.portalfiscal.inf.br/nfe/wsdl/NFeStatusServico4/nfeStatusServicoNF\""));
            using var message = new HttpRequestMessage(HttpMethod.Post, SefazAmbientes.UrlStatus(ambiente)) { Content = content };
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(30));
            var operation = deadline.Token;
            using var response = await client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, operation);
            if (!response.IsSuccessStatusCode)
                return Problem(statusCode: 502, detail: "A SEFAZ/RS não aceitou a conexão. Verifique o certificado e o credenciamento do emitente.");
            if (response.Content.Headers.ContentLength > 1_000_000)
                return Problem(statusCode: 502, detail: "A resposta da SEFAZ excede o tamanho permitido.");
            await using var stream = await response.Content.ReadAsStreamAsync(operation);
            using var cancelBody = operation.Register(stream.Dispose);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                Async = true, DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 1_000_000
            });
            var document = await XDocument.LoadAsync(reader, LoadOptions.None, operation);
            XNamespace ns = "http://www.portalfiscal.inf.br/nfe";
            var result = document.Descendants(ns + "retConsStatServ").SingleOrDefault();
            var code = result?.Element(ns + "cStat")?.Value;
            var reason = result?.Element(ns + "xMotivo")?.Value;
            if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(reason) || result?.Element(ns + "tpAmb")?.Value != ambiente.ToString(System.Globalization.CultureInfo.InvariantCulture))
                return Problem(statusCode: 502, detail: "A SEFAZ retornou uma resposta de status inesperada.");
            return Ok(new { codigo = code, motivo = reason, ambiente = SefazAmbientes.Nome(ambiente), uf = "RS" });
        }
        catch (Exception exception) when (exception is ArgumentException or CryptographicException)
        {
            return Problem(statusCode: 400, detail: exception is ArgumentException ? exception.Message : "Arquivo de certificado inválido ou senha incorreta.");
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or XmlException or InvalidOperationException or IOException)
        {
            return Problem(statusCode: 502, detail: "Não foi possível consultar a SEFAZ/RS. Verifique o certificado, a conexão e tente novamente.");
        }
    }

    [HttpPost("certificado/validar")]
    [RequestSizeLimit(1_500_000)]
    public IActionResult ValidarCertificado(CertificadoRequest request)
    {
        try
        {
            using var certificate = SefazEventosService.CarregarCertificado(request.Base64, request.Password);
            return Ok(new { validade = certificate.NotAfter.ToUniversalTime() });
        }
        catch (Exception exception) when (exception is ArgumentException or CryptographicException)
        {
            return Problem(statusCode: 400, detail: exception is ArgumentException ? exception.Message : "Arquivo de certificado inválido ou senha incorreta.");
        }
    }
}

public record CertificadoRequest(string? Base64 = null, string? Password = null);
