namespace back.Models;

public sealed class CertificadoFiscal
{
    public int EmpresaId { get; set; }
    public int UsuarioId { get; set; }
    public string NomeArquivo { get; set; } = "";
    public DateTime Validade { get; set; }
    public byte[] CredenciaisProtegidas { get; set; } = [];
}
