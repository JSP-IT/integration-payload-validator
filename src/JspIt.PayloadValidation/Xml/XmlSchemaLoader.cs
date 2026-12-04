using System.Xml;
using System.Xml.Schema;
using JspIt.PayloadValidation.Internal;

namespace JspIt.PayloadValidation.Xml;

/// <summary>Loads XML Schema 1.0 documents with DTDs prohibited and restricted include/import resolution.</summary>
internal static class XmlSchemaLoader
{
    private const string XsdNamespace = "http://www.w3.org/2001/XMLSchema";
    private const string VersioningNamespace = "http://www.w3.org/2007/XMLSchema-versioning";

    // XSD 1.1 constructs; .NET implements XSD 1.0 only.
    private static readonly HashSet<string> Xsd11Elements = new(StringComparer.Ordinal)
    {
        "assert", "assertion", "alternative", "openContent", "defaultOpenContent", "override",
    };

    public static XmlPayloadSchema Load(byte[] bytes, string label, string? documentPath, ValidationOptions options)
    {
        if (bytes.LongLength > options.MaxSchemaBytes)
        {
            throw new SchemaLoadException(SchemaErrorCodes.SchemaTooLarge, $"The schema is larger than {options.MaxSchemaBytes} bytes.");
        }

        var baseDirectory = documentPath is null ? null : Path.GetDirectoryName(Path.GetFullPath(documentPath));
        var resolver = new LocalSchemaResolver(baseDirectory, options);
        var errors = new List<string>();
        var set = new XmlSchemaSet { XmlResolver = resolver };
        set.ValidationEventHandler += (_, e) =>
        {
            if (e.Severity == XmlSeverityType.Error)
            {
                errors.Add(Describe(e.Exception, e.Message));
            }
        };

        try
        {
            CheckVersion(bytes, label, options);
            using var stream = new MemoryStream(bytes, writable: false);
            using var reader = XmlReader.Create(stream, ReaderSettings(options),
                documentPath is null ? null : new Uri(Path.GetFullPath(documentPath)).AbsoluteUri);
            var schema = XmlSchema.Read(reader, (_, e) => errors.Add(Describe(e.Exception, e.Message)));
            if (schema is null || errors.Count > 0)
            {
                throw new SchemaLoadException(SchemaErrorCodes.InvalidSchema, $"Schema {label} is not a valid XML Schema: {First(errors)}");
            }

            set.Add(schema);
            set.Compile();
        }
        catch (SchemaLoadException)
        {
            throw;
        }
        catch (XmlSchemaException) when (resolver.Failure is not null)
        {
            throw resolver.Failure;
        }
        catch (XmlException ex) when (resolver.Failure is not null || ex.InnerException is SchemaLoadException)
        {
            throw resolver.Failure ?? (SchemaLoadException)ex.InnerException!;
        }
        catch (XmlException ex)
        {
            var dtd = ex.Message.Contains("DTD", StringComparison.OrdinalIgnoreCase);
            throw new SchemaLoadException(
                dtd ? SchemaErrorCodes.UnsupportedSchema : SchemaErrorCodes.InvalidSchema,
                dtd
                    ? $"Schema {label} contains a DTD (DOCTYPE), which is prohibited."
                    : $"Schema {label} is not well-formed XML (line {ex.LineNumber}, position {ex.LinePosition}).",
                ex);
        }
        catch (XmlSchemaException ex)
        {
            throw new SchemaLoadException(SchemaErrorCodes.InvalidSchema, $"Schema {label} is not a valid XML Schema: {Describe(ex, ex.Message)}", ex);
        }

        if (resolver.Failure is not null)
        {
            throw resolver.Failure;
        }

        if (errors.Count > 0)
        {
            throw new SchemaLoadException(SchemaErrorCodes.InvalidSchema, $"Schema {label} is not a valid XML Schema: {First(errors)}");
        }

        return new XmlPayloadSchema(set, label);
    }

    internal static XmlReaderSettings ReaderSettings(ValidationOptions options) => new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersFromEntities = 1024,
        MaxCharactersInDocument = options.MaxSchemaBytes,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true,
        CloseInput = false,
    };

    /// <summary>Refuses XSD 1.1 documents and checks the nesting depth before the schema compiler sees them.</summary>
    private static void CheckVersion(byte[] bytes, string label, ValidationOptions options)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        using var reader = XmlReader.Create(stream, ReaderSettings(options));
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            if (reader.Depth + 1 > options.MaxDepth * 4)
            {
                throw new SchemaLoadException(SchemaErrorCodes.SchemaTooLarge, $"Schema {label} is nested more than {options.MaxDepth * 4} levels deep.");
            }

            var minVersion = reader.GetAttribute("minVersion", VersioningNamespace);
            if (reader.NamespaceURI == XsdNamespace && (Xsd11Elements.Contains(reader.LocalName) || minVersion is "1.1"))
            {
                throw new SchemaLoadException(SchemaErrorCodes.UnsupportedSchema,
                    $"Schema {label} uses XML Schema 1.1 ('{reader.LocalName}'). Only XML Schema 1.0 is supported.");
            }
        }
    }

    private static string Describe(XmlSchemaException? ex, string message)
    {
        var where = ex is { LineNumber: > 0 }
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $" (line {ex.LineNumber}, position {ex.LinePosition})")
            : string.Empty;
        var text = message.Split('\n')[0].Trim();
        return (text.Length > 300 ? text[..300] + "..." : text) + where;
    }

    private static string First(List<string> errors) => errors.Count == 0 ? "unknown error" : errors[0];

    /// <summary>
    /// Resolves xs:include, xs:import and xs:redefine to files in the schema's directory tree only.
    /// Remote URIs are refused; nothing is ever fetched over the network.
    /// </summary>
    private sealed class LocalSchemaResolver(string? baseDirectory, ValidationOptions options) : XmlResolver
    {
        private int files = 1;

        public SchemaLoadException? Failure { get; private set; }

        public override object? GetEntity(Uri absoluteUri, string? role, Type? ofObjectToReturn)
        {
            ArgumentNullException.ThrowIfNull(absoluteUri);
            try
            {
                return Open(absoluteUri);
            }
            catch (SchemaLoadException ex)
            {
                Failure ??= ex;
                throw;
            }
        }

        private MemoryStream Open(Uri uri)
        {
            if (!uri.IsFile)
            {
                throw new SchemaLoadException(SchemaErrorCodes.ExternalReference,
                    $"The schema includes or imports a remote document ({uri.Scheme}:). Remote schemas are never fetched; " +
                    "download it and refer to it as a local file.");
            }

            if (!options.AllowLocalSchemaReferences || baseDirectory is null)
            {
                throw new SchemaLoadException(SchemaErrorCodes.ExternalReference,
                    "The schema includes or imports another file, and local schema references are disabled or the schema was not loaded from a file.");
            }

            var full = Path.GetFullPath(uri.LocalPath);
            var root = Path.TrimEndingDirectorySeparator(baseDirectory) + Path.DirectorySeparatorChar;
            if (!full.StartsWith(root, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            {
                throw new SchemaLoadException(SchemaErrorCodes.ExternalReference,
                    "The schema includes or imports a file outside the schema's directory; only files in the same directory tree are followed.");
            }

            if (++files > options.MaxSchemaFiles)
            {
                throw new SchemaLoadException(SchemaErrorCodes.SchemaTooLarge, $"The schema refers to more than {options.MaxSchemaFiles} files.");
            }

            var relative = Path.GetRelativePath(baseDirectory, full);
            if (!File.Exists(full))
            {
                throw new SchemaLoadException(SchemaErrorCodes.SchemaUnreadable, $"The referenced schema file {relative} does not exist.");
            }

            var bytes = InputReader.ReadFileBounded(full, options.MaxSchemaBytes)
                ?? throw new SchemaLoadException(SchemaErrorCodes.SchemaTooLarge, $"The referenced schema file {relative} is larger than {options.MaxSchemaBytes} bytes.");
            CheckVersion(bytes, relative, options);
            return new MemoryStream(bytes, writable: false);
        }
    }
}
