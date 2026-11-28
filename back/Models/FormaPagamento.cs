namespace back.Models;

public sealed class FormaPagamento
{
    public int EmpresaId { get; set; }
    public string Tipo { get; set; } = "";
    public bool Ativa { get; set; }
    public string? ChavePix { get; set; }
    public string? NomeRecebedor { get; set; }
    public string? CidadeRecebedor { get; set; }
}

public sealed class ConfirmacaoPix
{
    public int EmpresaId { get; set; }
    public Guid Id { get; set; }
    public Guid VendaId { get; set; }
    public long ClienteId { get; set; }
    public decimal Valor { get; set; }
    public string CodigoQr { get; set; } = "";
    public int UsuarioId { get; set; }
    public DateTime ConfirmadoEm { get; set; }
}
