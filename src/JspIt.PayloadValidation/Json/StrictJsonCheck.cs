using System.Text.Json;
using JspIt.PayloadValidation.Internal;

namespace JspIt.PayloadValidation.Json;

/// <summary>
/// Strict RFC 8259 well-formedness check with a nesting limit and duplicate-property detection.
/// The schema library's own parser is lenient (comments, single quotes, NaN), so every document is
/// checked here first.
/// </summary>
internal static class StrictJsonCheck
{
    public static ValidationIssue? Check(byte[] utf8, int maxDepth)
    {
        if (InputReader.DecodeUtf8(utf8) is null)
        {
            return new ValidationIssue(IssueCodes.MalformedPayload, "The document is not valid UTF-8.", null);
        }

        var data = utf8.AsSpan();
        if (data.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
        {
            data = data[3..];
        }

        var options = new JsonReaderOptions
        {
            CommentHandling = JsonCommentHandling.Disallow,
            AllowTrailingCommas = false,
            MaxDepth = maxDepth + 1,
        };
        var reader = new Utf8JsonReader(data, isFinalBlock: true, state: new JsonReaderState(options));
        var names = new Stack<HashSet<string>?>();
        try
        {
            while (reader.Read())
            {
                switch (reader.TokenType)
                {
                    case JsonTokenType.StartObject:
                    case JsonTokenType.StartArray:
                        if (reader.CurrentDepth + 1 > maxDepth)
                        {
                            return Issue(data, reader.TokenStartIndex, IssueCodes.PayloadTooDeep,
                                $"The document is nested more than {maxDepth} levels deep.");
                        }

                        names.Push(reader.TokenType == JsonTokenType.StartObject ? new HashSet<string>(StringComparer.Ordinal) : null);
                        break;
                    case JsonTokenType.EndObject:
                    case JsonTokenType.EndArray:
                        names.Pop();
                        break;
                    case JsonTokenType.PropertyName:
                        var current = names.Peek();
                        if (current is not null && !current.Add(reader.GetString() ?? string.Empty))
                        {
                            return Issue(data, reader.TokenStartIndex, IssueCodes.UnsupportedPayload,
                                "An object contains the same property name twice; duplicate properties are ambiguous and are refused.");
                        }

                        break;
                }
            }
        }
        catch (InvalidOperationException)
        {
            return new ValidationIssue(IssueCodes.MalformedPayload, "The document is not well-formed JSON.", null);
        }
        catch (JsonException ex)
        {
            // Build the message from the position only; the parser's own message can quote content.
            var line = (int)(ex.LineNumber ?? 0) + 1;
            return new ValidationIssue(IssueCodes.MalformedPayload, "The document is not well-formed JSON.",
                new SourceLocation(line, null, null));
        }

        return null;
    }

    private static ValidationIssue Issue(ReadOnlySpan<byte> data, long offset, string code, string message)
    {
        var (line, column) = InputReader.LineAndColumn(data, offset);
        return new ValidationIssue(code, message, new SourceLocation(line, column, null));
    }
}
