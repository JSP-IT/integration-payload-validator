using System.Text;

namespace JspIt.PayloadValidation.Internal;

/// <summary>Reads bounded input and decodes it strictly.</summary>
internal static class InputReader
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Reads at most <paramref name="maxBytes"/> bytes; returns null if the stream is longer.</summary>
    public static byte[]? ReadBounded(Stream stream, long maxBytes)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        long total = 0;
        int read;
        while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
        {
            total += read;
            if (total > maxBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    /// <summary>Reads a file of at most <paramref name="maxBytes"/> bytes; returns null if it is larger.</summary>
    public static byte[]? ReadFileBounded(string path, long maxBytes)
    {
        var info = new FileInfo(path);
        if (info.Length > maxBytes)
        {
            return null;
        }

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.SequentialScan);
        return ReadBounded(stream, maxBytes);
    }

    /// <summary>Decodes UTF-8, removing a byte order mark. Returns null for invalid UTF-8.</summary>
    public static string? DecodeUtf8(byte[] bytes)
    {
        var span = bytes.AsSpan();
        if (span.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
        {
            span = span[3..];
        }

        try
        {
            return StrictUtf8.GetString(span);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    /// <summary>Converts a 0-based byte offset into a 1-based line and column (characters).</summary>
    public static (int Line, int Column) LineAndColumn(ReadOnlySpan<byte> utf8, long byteOffset)
    {
        var end = (int)Math.Clamp(byteOffset, 0, utf8.Length);
        var line = 1;
        var lineStart = 0;
        for (var i = 0; i < end; i++)
        {
            if (utf8[i] == (byte)'\n')
            {
                line++;
                lineStart = i + 1;
            }
        }

        var column = 1;
        for (var i = lineStart; i < end; i++)
        {
            // Count characters, not bytes: skip UTF-8 continuation bytes.
            if ((utf8[i] & 0xC0) != 0x80)
            {
                column++;
            }
        }

        return (line, column);
    }
}
