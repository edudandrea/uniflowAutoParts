using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using back.Models;

namespace back.Services;

internal static class PixEstatico
{
    public static bool ValorValido(decimal valor) => valor > 0 && valor <= 9_999_999_999.99m &&
        decimal.Round(valor, 2) == valor;

    public static bool ChaveValida(string chave) => chave.Length <= 77 &&
        (Regex.IsMatch(chave, @"\A(?:[0-9]{11}|[0-9]{14}|\+[1-9][0-9]{1,14})\z") ||
         Regex.IsMatch(chave, @"\A[a-z0-9.!#$%&'*+/=?^_`{|}~-]+@[a-z0-9-]+(?:\.[a-z0-9-]+)+\z") ||
         Regex.IsMatch(chave, @"\A[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\z"));

    public static string NormalizarRecebedor(string? texto)
    {
        var baseTexto = (texto ?? "").Normalize(NormalizationForm.FormD).ToUpperInvariant();
        return Regex.Replace(Regex.Replace(baseTexto, @"[^A-Z0-9 ]", ""), " +", " ").Trim();
    }

    public static string Gerar(FormaPagamento forma, decimal valor, Guid pagamentoId)
    {
        static string Campo(string id, string valor) => id + valor.Length.ToString("00", CultureInfo.InvariantCulture) + valor;
        // O identificador alfanumérico acompanha o Pix no extrato do recebedor.
        var txid = pagamentoId.ToString("N")[..25];
        var payload = Campo("00", "01") + Campo("26", Campo("00", "br.gov.bcb.pix") + Campo("01", forma.ChavePix!)) +
            Campo("52", "0000") + Campo("53", "986") + Campo("54", valor.ToString("0.00", CultureInfo.InvariantCulture)) +
            Campo("58", "BR") + Campo("59", forma.NomeRecebedor!) + Campo("60", forma.CidadeRecebedor!) +
            Campo("62", Campo("05", txid)) + "6304";
        ushort crc = 0xffff;
        foreach (var b in Encoding.ASCII.GetBytes(payload))
        {
            crc ^= (ushort)(b << 8);
            for (var bit = 0; bit < 8; bit++)
                crc = unchecked((ushort)((crc << 1) ^ ((crc & 0x8000) != 0 ? 0x1021 : 0)));
        }
        return payload + crc.ToString("X4", CultureInfo.InvariantCulture);
    }

    public static string Codigo(string payload) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
}
