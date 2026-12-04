using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Schema;

namespace JspIt.PayloadValidation.Xml;

/// <summary>Validates one XML payload with DTDs prohibited and no external resolution of any kind.</summary>
internal static partial class XmlPayloadCheck
{
    private const string XsdNamespace = "http://www.w3.org/2001/XMLSchema";

    public static (ValidationStatus Status, List<ValidationIssue> Issues, bool Truncated) Validate(
        XmlPayloadSchema schema, byte[] bytes, ValidationOptions options)
    {
        var issues = new List<ValidationIssue>();
        var truncated = false;
        var path = new List<string>();
        var names = CollectNames(bytes, options);

        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersFromEntities = 1024,
            MaxCharactersInDocument = options.MaxPayloadBytes,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            ValidationType = ValidationType.Schema,
            Schemas = schema.Schemas,
            // No ProcessInlineSchema or ProcessSchemaLocation: the payload cannot choose its own schema.
            ValidationFlags = XmlSchemaValidationFlags.ReportValidationWarnings | XmlSchemaValidationFlags.ProcessIdentityConstraints,
            CloseInput = false,
        };
        var namespaces = schema.Namespaces;
        settings.ValidationEventHandler += (_, e) =>
        {
            if (issues.Count >= options.MaxIssues)
            {
                truncated = true;
                return;
            }

            var message = e.Message.Split('\n')[0].Trim();
            if (options.RedactValues)
            {
                message = Redact(message, names, namespaces);
            }

            var line = e.Exception?.LineNumber > 0 ? e.Exception.LineNumber : (int?)null;
            var column = e.Exception?.LinePosition > 0 ? e.Exception.LinePosition : (int?)null;
            var location = new SourceLocation(line, column, path.Count == 0 ? null : "/" + string.Join('/', path));
            var prefix = e.Severity == XmlSeverityType.Warning ? "Warning: " : string.Empty;
            issues.Add(new ValidationIssue(IssueCodes.SchemaViolation, prefix + message, location));
        };

        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            using var reader = XmlReader.Create(stream, settings);
            while (reader.Read())
            {
                switch (reader.NodeType)
                {
                    case XmlNodeType.Element:
                        if (reader.Depth + 1 > options.MaxDepth)
                        {
                            return Error(IssueCodes.PayloadTooDeep, $"The document is nested more than {options.MaxDepth} levels deep.", reader, path);
                        }

                        while (path.Count > reader.Depth)
                        {
                            path.RemoveAt(path.Count - 1);
                        }

                        path.Add(reader.Name);
                        Remember(names, reader);
                        if (reader.HasAttributes)
                        {
                            while (reader.MoveToNextAttribute())
                            {
                                Remember(names, reader);
                            }

                            reader.MoveToElement();
                        }

                        if (reader.IsEmptyElement)
                        {
                            path.RemoveAt(path.Count - 1);
                        }

                        break;
                    case XmlNodeType.EndElement:
                        if (path.Count > 0)
                        {
                            path.RemoveAt(path.Count - 1);
                        }

                        break;
                }
            }
        }
        catch (XmlException ex)
        {
            var dtd = ex.Message.Contains("DTD", StringComparison.OrdinalIgnoreCase);
            var issue = new ValidationIssue(
                dtd ? IssueCodes.UnsupportedPayload : IssueCodes.MalformedPayload,
                dtd ? "The payload contains a DTD (DOCTYPE), which is prohibited." : "The payload is not well-formed XML.",
                new SourceLocation(ex.LineNumber > 0 ? ex.LineNumber : null, ex.LinePosition > 0 ? ex.LinePosition : null, null));
            return (ValidationStatus.Error, [issue], false);
        }

        return (issues.Count == 0 ? ValidationStatus.Valid : ValidationStatus.Invalid, issues, truncated);
    }

    private static (ValidationStatus, List<ValidationIssue>, bool) Error(string code, string message, XmlReader reader, List<string> path)
    {
        var info = reader as IXmlLineInfo;
        var location = new SourceLocation(
            info?.HasLineInfo() == true ? info.LineNumber : null,
            info?.HasLineInfo() == true ? info.LinePosition : null,
            path.Count == 0 ? null : "/" + string.Join('/', path));
        return (ValidationStatus.Error, [new ValidationIssue(code, message, location)], false);
    }

    /// <summary>
    /// Collects element and attribute names before validation, so messages about an element keep its name
    /// even when the validator reports it before the main pass has seen it. Names are structure, not values.
    /// </summary>
    private static HashSet<string> CollectNames(byte[] bytes, ValidationOptions options)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = options.MaxPayloadBytes,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
        };
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            using var reader = XmlReader.Create(stream, settings);
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element)
                {
                    continue;
                }

                if (reader.Depth + 1 > options.MaxDepth)
                {
                    break;
                }

                Remember(names, reader);
                while (reader.MoveToNextAttribute())
                {
                    Remember(names, reader);
                }
            }
        }
        catch (XmlException)
        {
            // The main pass reports malformed input.
        }

        return names;
    }

    private static void Remember(HashSet<string> names, XmlReader reader)
    {
        names.Add(reader.LocalName);
        names.Add(reader.Name);
        if (reader.NamespaceURI.Length > 0)
        {
            names.Add(reader.NamespaceURI + ":" + reader.LocalName);
        }
    }

    /// <summary>
    /// Replaces quoted text in a validator message unless it is a node name from the document or a type name
    /// from the schema's namespaces or XML Schema itself. Values ('abc', '42') are the remaining quoted parts.
    /// </summary>
    internal static string Redact(string message, IReadOnlySet<string> names, IReadOnlyCollection<string> namespaces)
    {
        return QuotedText().Replace(message, match =>
        {
            var quoted = match.Groups[1].Value;
            if (quoted.Length == 0
                || names.Contains(quoted)
                || quoted.StartsWith(XsdNamespace + ":", StringComparison.Ordinal)
                || namespaces.Any(ns => quoted.StartsWith(ns + ":", StringComparison.Ordinal)))
            {
                return match.Value;
            }

            return "'" + Json.JsonPayloadCheck.Redacted + "'";
        });
    }

    [GeneratedRegex("'([^']*)'", RegexOptions.CultureInvariant)]
    private static partial Regex QuotedText();
}
