using back.Data;
using back.Models;
using back.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QRCoder;

namespace back.Controllers;

[ApiController]
[Route("api/formas-pagamento")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PagamentosController(AppDbContext db, TenantContext tenant) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<FormaPagamentoResponse>>> Listar(CancellationToken token) =>
        Ok(await db.FormasPagamento.AsNoTracking().OrderBy(f => f.Tipo)
            .Select(f => new FormaPagamentoResponse(f.Tipo, f.Ativa, f.ChavePix, f.NomeRecebedor, f.CidadeRecebedor))
            .ToListAsync(token));

    [HttpPut("{tipo}")]
    public async Task<ActionResult<FormaPagamentoResponse>> Salvar(string tipo, FormaPagamentoRequest request, CancellationToken token)
    {
        if (tipo is not ("pix" or "credito" or "debito" or "boleto")) return BadRequest("Forma de pagamento inválida.");
        string? chave = null, nome = null, cidade = null;
        if (tipo == "pix")
        {
            chave = request.ChavePix?.Trim() ?? "";
            nome = PixEstatico.NormalizarRecebedor(request.NomeRecebedor);
            cidade = PixEstatico.NormalizarRecebedor(request.CidadeRecebedor);
            if (!PixEstatico.ChaveValida(chave))
                return BadRequest("Informe a chave Pix cadastrada no banco. Use CPF ou CNPJ sem pontuação, telefone com código do país, e-mail em minúsculas ou chave aleatória.");
            if (nome.Length is < 1 or > 25 || cidade.Length is < 1 or > 15)
                return BadRequest("Informe o nome do recebedor com até 25 caracteres e a cidade com até 15 caracteres.");
        }

        await using var gate = await FiscalLock.AdquirirAsync(db, tenant.EmpresaId, token);
        if (gate is null) return Conflict("Há uma operação em andamento na empresa. Tente novamente.");
        var forma = await db.FormasPagamento.SingleOrDefaultAsync(f => f.Tipo == tipo, token);
        if (forma is null)
        {
            forma = new FormaPagamento { EmpresaId = tenant.EmpresaId, Tipo = tipo };
            db.FormasPagamento.Add(forma);
        }
        forma.Ativa = request.Ativa;
        forma.ChavePix = chave;
        forma.NomeRecebedor = nome;
        forma.CidadeRecebedor = cidade;
        await db.SaveChangesAsync(token);
        return Ok(new FormaPagamentoResponse(tipo, forma.Ativa, chave, nome, cidade));
    }

    [HttpGet("pix/qrcode")]
    public async Task<ActionResult<PixQrResponse>> QrCode(Guid pagamentoId, decimal valor, CancellationToken token)
    {
        if (pagamentoId == Guid.Empty || !PixEstatico.ValorValido(valor)) return BadRequest("Informe um valor válido para o Pix.");
        var forma = await db.FormasPagamento.AsNoTracking().SingleOrDefaultAsync(f => f.Tipo == "pix" && f.Ativa, token);
        if (forma is null) return BadRequest("Ative o Pix em Configurações antes de gerar o QR Code.");
        var payload = PixEstatico.Gerar(forma, valor, pagamentoId);
        using var qr = QRCodeGenerator.GenerateQrCode(payload, QRCodeGenerator.ECCLevel.M);
        using var png = new PngByteQRCode(qr);
        return Ok(new PixQrResponse(payload, Convert.ToBase64String(png.GetGraphic(5)), PixEstatico.Codigo(payload)));
    }

    [HttpPost("pix/confirmacoes")]
    public async Task<IActionResult> ConfirmarPix(ConfirmarPixRequest request, CancellationToken token)
    {
        if (request.PagamentoId == Guid.Empty || request.VendaId == Guid.Empty || !PixEstatico.ValorValido(request.Valor))
            return BadRequest("Informe a venda e um valor válido para confirmar o Pix.");
        await using var gate = await FiscalLock.AdquirirAsync(db, tenant.EmpresaId, token);
        if (gate is null) return Conflict("Há uma operação em andamento na empresa. Tente novamente.");
        var anterior = await db.ConfirmacoesPix.AsNoTracking().SingleOrDefaultAsync(p => p.Id == request.PagamentoId, token);
        if (anterior is not null)
        {
            return anterior.VendaId == request.VendaId && anterior.ClienteId == request.ClienteId &&
                anterior.Valor == request.Valor && anterior.CodigoQr == request.CodigoQr
                ? NoContent()
                : Conflict("Este identificador já foi usado para confirmar outro Pix.");
        }
        if (await db.NotasFiscais.AnyAsync(n => n.SolicitacaoId == request.VendaId, token))
            return BadRequest("Já existe uma nota fiscal registrada para esta solicitação.");
        if (!await db.Clientes.AnyAsync(c => c.Id == request.ClienteId, token))
            return BadRequest("Selecione um cliente da empresa antes de confirmar o Pix.");
        var forma = await db.FormasPagamento.AsNoTracking().SingleOrDefaultAsync(f => f.Tipo == "pix" && f.Ativa, token);
        if (forma is null || PixEstatico.Codigo(PixEstatico.Gerar(forma, request.Valor, request.PagamentoId)) != request.CodigoQr)
            return BadRequest("O QR Code mudou. Confira os dados do Pix antes de confirmar.");

        db.ConfirmacoesPix.Add(new ConfirmacaoPix
        {
            EmpresaId = tenant.EmpresaId, Id = request.PagamentoId, VendaId = request.VendaId, ClienteId = request.ClienteId,
            Valor = request.Valor, CodigoQr = request.CodigoQr, UsuarioId = tenant.UsuarioId, ConfirmadoEm = DateTime.UtcNow
        });
        await db.SaveChangesAsync(token);
        return NoContent();
    }
}

public sealed record FormaPagamentoRequest(bool Ativa, string? ChavePix, string? NomeRecebedor, string? CidadeRecebedor);
public sealed record FormaPagamentoResponse(string Tipo, bool Ativa, string? ChavePix, string? NomeRecebedor, string? CidadeRecebedor);
public sealed record PixQrResponse(string Payload, string PngBase64, string Codigo);
public sealed record ConfirmarPixRequest(Guid PagamentoId, Guid VendaId, long ClienteId, decimal Valor, string CodigoQr);
