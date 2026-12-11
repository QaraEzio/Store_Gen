using Microsoft.AspNetCore.Components.Forms;

namespace GrocerySaaS.ShopAdmin.Services;

/// <summary>Stores raster images under a generated tenant-scoped path; never trusts client filenames.</summary>
public sealed class StoreImageStorage(IWebHostEnvironment environment)
{
    private const long MaxBytes = 5 * 1024 * 1024;

    public async Task<string> SaveAsync(Guid tenantId, string folder, IBrowserFile file,
        CancellationToken cancellationToken = default)
    {
        if (file.Size is <= 0 or > MaxBytes)
            throw new InvalidOperationException("Image files must be smaller than 5 MB.");
        if (folder is not ("products" or "categories" or "branding"))
            throw new InvalidOperationException("Unsupported image location.");

        await using var input = file.OpenReadStream(MaxBytes, cancellationToken);
        await using var buffer = new MemoryStream();
        await input.CopyToAsync(buffer, cancellationToken);
        var bytes = buffer.ToArray();
        var extension = DetectImageExtension(bytes);
        var root = environment.WebRootPath ?? Path.Combine(environment.ContentRootPath, "wwwroot");
        var directory = Path.Combine(root, "uploads", tenantId.ToString("N"), folder);
        Directory.CreateDirectory(directory);
        var generatedName = $"{Guid.NewGuid():N}{extension}";
        await File.WriteAllBytesAsync(Path.Combine(directory, generatedName), bytes, cancellationToken);
        return $"/uploads/{tenantId:N}/{folder}/{generatedName}";
    }

    public void Delete(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || !relativePath.StartsWith("/uploads/", StringComparison.Ordinal)) return;
        var root = Path.GetFullPath(environment.WebRootPath ?? Path.Combine(environment.ContentRootPath, "wwwroot"));
        var fullPath = Path.GetFullPath(Path.Combine(root, relativePath.TrimStart('/').Replace('/', Path.DirectorySeparatorChar)));
        if (!fullPath.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal)) return;
        if (File.Exists(fullPath)) File.Delete(fullPath);
    }

    private static string DetectImageExtension(byte[] bytes)
    {
        if (bytes.Length >= 8 && bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return ".png";
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF) return ".jpg";
        if (bytes.Length >= 12 && bytes.AsSpan(0, 4).SequenceEqual("RIFF"u8) && bytes.AsSpan(8, 4).SequenceEqual("WEBP"u8)) return ".webp";
        throw new InvalidOperationException("Use a valid PNG, JPEG, or WebP image. SVG and other file types are not supported.");
    }
}
