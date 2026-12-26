using System.Text;
using MarkdownReader.Core.Models;

namespace MarkdownReader.Core.Services;

public sealed class DocumentFileService
{
    private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);
    private static readonly Encoding Gb18030 = CodePagesEncodingProvider.Instance.GetEncoding(54936)
        ?? throw new InvalidOperationException("GB18030 encoding is unavailable.");

    static DocumentFileService()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public async Task<LoadedDocument> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        var bytes = await File.ReadAllBytesAsync(path, cancellationToken);
        var (encoding, encodingName, preambleLength, hasBom) = DetectEncoding(bytes);
        var content = encoding.GetString(bytes, preambleLength, bytes.Length - preambleLength);
        var lineEnding = DetectLineEnding(content);

        return new LoadedDocument(
            Path.GetFullPath(path),
            content,
            encodingName,
            lineEnding,
            hasBom,
            File.GetLastWriteTimeUtc(path));
    }

    public async Task<DateTime> SaveAsync(
        string path,
        string content,
        string encodingName,
        DocumentLineEnding lineEnding,
        bool hasBom,
        CancellationToken cancellationToken = default)
    {
        var normalized = NormalizeLineEndings(content, lineEnding);
        var encoding = GetNamedEncoding(encodingName);
        var preamble = hasBom ? encoding.GetPreamble() : [];
        var body = encoding.GetBytes(normalized);
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath)
            ?? throw new InvalidOperationException("The document does not have a parent directory.");

        Directory.CreateDirectory(directory);
        var temporaryPath = Path.Combine(directory, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");

        try
        {
            await using (var stream = new FileStream(
                temporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                64 * 1024,
                FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                if (preamble.Length > 0)
                {
                    await stream.WriteAsync(preamble, cancellationToken);
                }

                await stream.WriteAsync(body, cancellationToken);
                await stream.FlushAsync(cancellationToken);
            }

            File.Move(temporaryPath, fullPath, true);
            return File.GetLastWriteTimeUtc(fullPath);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    public static string NormalizeLineEndings(string content, DocumentLineEnding lineEnding)
    {
        var normalized = content.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        return lineEnding switch
        {
            DocumentLineEnding.CrLf => normalized.Replace("\n", "\r\n", StringComparison.Ordinal),
            DocumentLineEnding.Cr => normalized.Replace('\n', '\r'),
            _ => normalized
        };
    }

    private static (Encoding Encoding, string Name, int PreambleLength, bool HasBom) DetectEncoding(byte[] bytes)
    {
        if (bytes.AsSpan().StartsWith(Encoding.UTF8.GetPreamble()))
        {
            return (new UTF8Encoding(true, true), "utf-8", Encoding.UTF8.GetPreamble().Length, true);
        }

        if (bytes.AsSpan().StartsWith(Encoding.Unicode.GetPreamble()))
        {
            return (new UnicodeEncoding(false, true, true), "utf-16le", Encoding.Unicode.GetPreamble().Length, true);
        }

        if (bytes.AsSpan().StartsWith(Encoding.BigEndianUnicode.GetPreamble()))
        {
            return (new UnicodeEncoding(true, true, true), "utf-16be", Encoding.BigEndianUnicode.GetPreamble().Length, true);
        }

        try
        {
            _ = StrictUtf8.GetString(bytes);
            return (new UTF8Encoding(false, false), "utf-8", 0, false);
        }
        catch (DecoderFallbackException)
        {
            return (Gb18030, "gb18030", 0, false);
        }
    }

    private static DocumentLineEnding DetectLineEnding(string content)
    {
        var crlf = content.IndexOf("\r\n", StringComparison.Ordinal);
        if (crlf >= 0)
        {
            return DocumentLineEnding.CrLf;
        }

        var lf = content.IndexOf('\n');
        if (lf >= 0)
        {
            return DocumentLineEnding.Lf;
        }

        return content.IndexOf('\r') >= 0 ? DocumentLineEnding.Cr : DocumentLineEnding.Lf;
    }

    private static Encoding GetNamedEncoding(string name)
    {
        return name.ToLowerInvariant() switch
        {
            "utf-8" => new UTF8Encoding(false, true),
            "utf-16le" => new UnicodeEncoding(false, false, true),
            "utf-16be" => new UnicodeEncoding(true, false, true),
            "gb18030" => Gb18030,
            _ => new UTF8Encoding(false, true)
        };
    }
}
