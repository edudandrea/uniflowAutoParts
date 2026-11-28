namespace back.Services;

internal static class LogoImage
{
    public static (string ContentType, string Extension)? Identify(ReadOnlySpan<byte> header)
    {
        if (header.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return ("image/png", ".png");
        if (header.StartsWith(new byte[] { 255, 216, 255 })) return ("image/jpeg", ".jpg");
        if (header.StartsWith("GIF87a"u8) || header.StartsWith("GIF89a"u8)) return ("image/gif", ".gif");
        if (header.Length >= 12 && header.StartsWith("RIFF"u8) && header[8..12].SequenceEqual("WEBP"u8))
            return ("image/webp", ".webp");
        return null;
    }

    public static bool IsRasterContentType(string contentType) =>
        contentType is "image/png" or "image/jpeg" or "image/gif" or "image/webp";
}
