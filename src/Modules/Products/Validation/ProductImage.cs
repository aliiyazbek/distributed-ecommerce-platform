using Microsoft.AspNetCore.Http;

namespace Modules.Products.Validation;

public static class ProductImage
{
    public const long MaxBytes = 5 * 1024 * 1024;
    public const string ValidationMessage = "Image must be a non-empty JPEG, PNG or WebP file up to 5 MB, with matching file contents.";

    public static bool IsValid(IFormFile image)
    {
        if (image.Length is <= 0 or > MaxBytes) return false;
        var extension = Path.GetExtension(image.FileName).ToLowerInvariant();
        if (extension is not (".jpg" or ".jpeg" or ".png" or ".webp")) return false;

        using var stream = image.OpenReadStream();
        Span<byte> header = stackalloc byte[12];
        var count = 0;
        while (count < header.Length)
        {
            var read = stream.Read(header[count..]);
            if (read == 0) break;
            count += read;
        }
        return extension switch
        {
            ".jpg" or ".jpeg" => count >= 3 && header[0] == 0xff && header[1] == 0xd8 && header[2] == 0xff,
            ".png" => count >= 8 && header[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a }),
            ".webp" => count >= 12 && header[..4].SequenceEqual("RIFF"u8) && header[8..12].SequenceEqual("WEBP"u8),
            _ => false
        };
    }
}
