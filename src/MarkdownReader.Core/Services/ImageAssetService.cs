using System.Security.Cryptography;
using System.Text;

namespace MarkdownReader.Core.Services;

public sealed record ImportedImage(string AbsolutePath, string RelativeMarkdownPath, string AltText);

public sealed class ImageAssetService
{
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".svg", ".avif"
    };

    public async Task<ImportedImage> ImportAsync(
        string sourcePath,
        string documentPath,
        CancellationToken cancellationToken = default)
    {
        var extension = Path.GetExtension(sourcePath);
        if (!AllowedExtensions.Contains(extension))
        {
            throw new NotSupportedException($"Unsupported image type: {extension}");
        }

        var bytes = await File.ReadAllBytesAsync(sourcePath, cancellationToken);
        return await SaveBytesAsync(bytes, Path.GetFileNameWithoutExtension(sourcePath), extension, documentPath, cancellationToken);
    }

    public Task<ImportedImage> SaveClipboardPngAsync(
        byte[] pngBytes,
        string documentPath,
        CancellationToken cancellationToken = default)
    {
        return SaveBytesAsync(pngBytes, "pasted-image", ".png", documentPath, cancellationToken);
    }

    public Task<ImportedImage> SaveDroppedBytesAsync(
        byte[] bytes,
        string originalName,
        string documentPath,
        CancellationToken cancellationToken = default)
    {
        var extension = Path.GetExtension(originalName);
        if (!AllowedExtensions.Contains(extension))
        {
            throw new NotSupportedException($"Unsupported image type: {extension}");
        }

        return SaveBytesAsync(
            bytes,
            Path.GetFileNameWithoutExtension(originalName),
            extension,
            documentPath,
            cancellationToken);
    }

    private static async Task<ImportedImage> SaveBytesAsync(
        byte[] bytes,
        string originalName,
        string extension,
        string documentPath,
        CancellationToken cancellationToken)
    {
        var documentDirectory = Path.GetDirectoryName(Path.GetFullPath(documentPath))
            ?? throw new InvalidOperationException("The document does not have a parent directory.");
        var assetsDirectory = Path.Combine(documentDirectory, "assets");
        Directory.CreateDirectory(assetsDirectory);

        var hash = Convert.ToHexString(SHA256.HashData(bytes))[..10].ToLowerInvariant();
        var safeName = SanitizeName(originalName);
        var fileName = $"{safeName}-{hash}{extension.ToLowerInvariant()}";
        var targetPath = Path.Combine(assetsDirectory, fileName);

        if (!File.Exists(targetPath))
        {
            await File.WriteAllBytesAsync(targetPath, bytes, cancellationToken);
        }

        var relativePath = Path.GetRelativePath(documentDirectory, targetPath).Replace('\\', '/');
        return new ImportedImage(targetPath, relativePath, string.IsNullOrWhiteSpace(originalName) ? "image" : originalName);
    }

    private static string SanitizeName(string name)
    {
        var builder = new StringBuilder();
        foreach (var character in name.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(character))
            {
                builder.Append(character);
            }
            else if (builder.Length == 0 || builder[^1] != '-')
            {
                builder.Append('-');
            }
        }

        var result = builder.ToString().Trim('-');
        return string.IsNullOrWhiteSpace(result) ? "image" : result[..Math.Min(result.Length, 48)];
    }
}
