using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace JspIt.PayloadValidation.Reporting;

/// <summary>A report of one schema and the results for the payloads validated against it.</summary>
/// <param name="Schema">The schema that was used.</param>
/// <param name="Results">The results, in the order the payloads were given.</param>
public sealed record ValidationReport(PayloadSchema Schema, IReadOnlyList<ValidationResult> Results)
{
    /// <summary>The version of the JSON report format. A major change means incompatible structure.</summary>
    public const string ReportVersion = "1.0";

    /// <summary>The note included in every report.</summary>
    public const string Notice =
        "Schema validation checks structure and data types only. A valid payload can still be wrong for the business " +
        "process that receives it.";

    /// <summary>Number of valid payloads.</summary>
    public int Valid => Results.Count(r => r.Status == ValidationStatus.Valid);

    /// <summary>Number of invalid payloads.</summary>
    public int Invalid => Results.Count(r => r.Status == ValidationStatus.Invalid);

    /// <summary>Number of payloads that could not be validated.</summary>
    public int Errors => Results.Count(r => r.Status == ValidationStatus.Error);

    private static string ToolVersion =>
        typeof(ValidationReport).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? "0.0.0";

    /// <summary>Writes the versioned JSON report. The output is deterministic for the same input.</summary>
    public string ToJson()
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.Default }))
        {
            writer.WriteStartObject();
            writer.WriteString("reportVersion", ReportVersion);
            writer.WriteStartObject("tool");
            writer.WriteString("name", "integration-payload-validator");
            writer.WriteString("version", ToolVersion);
            writer.WriteEndObject();
            writer.WriteStartObject("schema");
            writer.WriteString("label", Schema.Label);
            writer.WriteString("format", Format(Schema.Format));
            writer.WriteString("version", Schema.Version);
            writer.WriteEndObject();
            writer.WriteStartObject("summary");
            writer.WriteNumber("payloads", Results.Count);
            writer.WriteNumber("valid", Valid);
            writer.WriteNumber("invalid", Invalid);
            writer.WriteNumber("errors", Errors);
            writer.WriteEndObject();
            writer.WriteStartArray("results");
            foreach (var result in Results)
            {
                writer.WriteStartObject();
                writer.WriteString("payload", result.PayloadLabel);
                writer.WriteString("status", Status(result.Status));
                writer.WriteBoolean("issuesTruncated", result.IssuesTruncated);
                writer.WriteStartArray("issues");
                foreach (var issue in result.Issues)
                {
                    writer.WriteStartObject();
                    writer.WriteString("code", issue.Code);
                    writer.WriteString("message", issue.Message);
                    if (issue.Location is { } location)
                    {
                        writer.WriteStartObject("location");
                        WriteOptional(writer, "line", location.Line);
                        WriteOptional(writer, "column", location.Column);
                        if (location.Path is null)
                        {
                            writer.WriteNull("path");
                        }
                        else
                        {
                            writer.WriteString("path", location.Path);
                        }

                        writer.WriteEndObject();
                    }
                    else
                    {
                        writer.WriteNull("location");
                    }

                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteString("notice", Notice);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray()) + "\n";
    }

    /// <summary>Writes a plain-text report for terminals. Control characters in labels and messages are escaped.</summary>
    public string ToText()
    {
        var builder = new StringBuilder();
        var culture = CultureInfo.InvariantCulture;
        builder.Append(culture, $"Schema: {EscapeControlCharacters(Schema.Label)} ({Format(Schema.Format)}, {Schema.Version})\n\n");
        foreach (var result in Results)
        {
            var label = result.Status switch
            {
                ValidationStatus.Valid => "VALID  ",
                ValidationStatus.Invalid => "INVALID",
                _ => "ERROR  ",
            };
            builder.Append(culture, $"{label} {EscapeControlCharacters(result.PayloadLabel)}\n");
            foreach (var issue in result.Issues)
            {
                var where = issue.Location is null ? string.Empty : $" [{EscapeControlCharacters(issue.Location.ToString())}]";
                builder.Append(culture, $"  - {issue.Code}{where}: {EscapeControlCharacters(issue.Message)}\n");
            }

            if (result.IssuesTruncated)
            {
                builder.Append("  - more issues were found but are not listed (limit reached)\n");
            }
        }

        builder.Append(culture, $"\n{Results.Count} payload(s): {Valid} valid, {Invalid} invalid, {Errors} could not be validated.\n");
        builder.Append(Notice).Append('\n');
        return builder.ToString();
    }

    private static void WriteOptional(Utf8JsonWriter writer, string name, int? value)
    {
        if (value is { } v)
        {
            writer.WriteNumber(name, v);
        }
        else
        {
            writer.WriteNull(name);
        }
    }

    internal static string Format(PayloadFormat format) => format == PayloadFormat.Json ? "json" : "xml";

    internal static string Status(ValidationStatus status) => status switch
    {
        ValidationStatus.Valid => "valid",
        ValidationStatus.Invalid => "invalid",
        _ => "error",
    };

    /// <summary>Escapes control and bidirectional formatting characters for terminal output.</summary>
    /// <param name="text">Text that may come from file names, schemas or messages.</param>
    /// <returns>The text with each such character replaced by a backslash-u escape with four hex digits.</returns>
    public static string EscapeControlCharacters(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var builder = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            var category = char.GetUnicodeCategory(ch);
            if (char.IsControl(ch) || category == UnicodeCategory.Format)
            {
                builder.Append(CultureInfo.InvariantCulture, $"\\u{(int)ch:x4}");
            }
            else
            {
                builder.Append(ch);
            }
        }

        return builder.ToString();
    }
}
