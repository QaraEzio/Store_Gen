using Microsoft.AspNetCore.Components.Forms;

namespace GrocerySaaS.SuperAdmin.Services;

public sealed class LogoStorage(IWebHostEnvironment environment)
{
    public const long MaximumLogoBytes = 2 * 1024 * 1024;

    public async Task<string> SaveAsync(IBrowserFile file, CancellationToken cancellationToken = default)
    {
        if (file.Size is <= 0 or > MaximumLogoBytes)
            throw new InvalidOperationException("Logo files must be smaller than 2 MB.");
        if (file.Size < 12)
            throw new InvalidOperationException("Upload a PNG, JPEG, or WebP image.");

        var webRoot = environment.WebRootPath;
        if (string.IsNullOrWhiteSpace(webRoot))
            throw new InvalidOperationException("The portal web root is not configured.");

        var header = new byte[12];
        await using var source = file.OpenReadStream(MaximumLogoBytes, cancellationToken);
        await source.ReadExactlyAsync(header, cancellationToken);
        var extension = GetImageExtension(header);
        if (extension is null)
            throw new InvalidOperationException("Upload a PNG, JPEG, or WebP image. The file content must match one of these formats.");

        var relativeDirectory = Path.Combine("uploads", "tenant-logos");
        var absoluteDirectory = Path.Combine(webRoot, relativeDirectory);
        Directory.CreateDirectory(absoluteDirectory);
        var fileName = $"{Guid.NewGuid():N}{extension}";
        var destination = Path.Combine(absoluteDirectory, fileName);
        var temporary = destination + ".tmp";

        try
        {
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                81920, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await output.WriteAsync(header, cancellationToken);
                await source.CopyToAsync(output, cancellationToken);
                await output.FlushAsync(cancellationToken);
            }

            File.Move(temporary, destination);
            return "/" + Path.Combine(relativeDirectory, fileName).Replace(Path.DirectorySeparatorChar, '/');
        }
        catch
        {
            if (File.Exists(temporary)) File.Delete(temporary);
            throw;
        }
    }

    private static string? GetImageExtension(ReadOnlySpan<byte> bytes)
    {
        if (bytes[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return ".png";
        if (bytes[0] == 0xff && bytes[1] == 0xd8 && bytes[2] == 0xff) return ".jpg";
        if (bytes[..4].SequenceEqual("RIFF"u8) && bytes[8..12].SequenceEqual("WEBP"u8)) return ".webp";
        return null;
    }
}
