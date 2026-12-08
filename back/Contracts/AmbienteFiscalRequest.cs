using System.ComponentModel.DataAnnotations;

namespace back.Contracts;

public sealed record AmbienteFiscalRequest(
    [Required, RegularExpression("^(homologacao|producao)$")] string Environment);
public sealed record AmbienteFiscalResponse(string Environment, bool EmissaoDisponivel = true, int SeriePadrao = 1, string? Regime = null,
    bool RtcSimplesDisponivel = false, bool RtcSimplesObrigatoria = false, bool RtcRegular = false,
    bool RtcRegularCompoeTotal = false, decimal? AliquotaCbsRegular = null, decimal? AliquotaIcms = null);
