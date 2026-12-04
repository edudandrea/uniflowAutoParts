namespace back.Models;

public sealed class IntegracaoC6
{
    public int EmpresaId { get; set; }
    public string Produto { get; set; } = "";
    public string Ambiente { get; set; } = "";
    public string ClientId { get; set; } = "";
    public string SegredoProtegido { get; set; } = "";
    public string CertificadoProtegido { get; set; } = "";
}
