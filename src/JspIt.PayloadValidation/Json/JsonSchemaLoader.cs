using System.Text.Json;
using JspIt.PayloadValidation.Internal;
using NJsonSchema;
using NJsonSchema.Generation;
using NJsonSchema.References;

namespace JspIt.PayloadValidation.Json;

/// <summary>Loads JSON Schema documents with version checks and restricted reference resolution.</summary>
internal static class JsonSchemaLoader
{
    private static readonly Dictionary<string, string> KnownDrafts = new(StringComparer.Ordinal)
    {
        ["http://json-schema.org/draft-04/schema"] = "draft-04",
        ["http://json-schema.org/draft-06/schema"] = "draft-06",
        ["http://json-schema.org/draft-07/schema"] = "draft-07",
    };

    private static readonly Dictionary<string, string> UnsupportedDrafts = new(StringComparer.Ordinal)
    {
        ["https://json-schema.org/draft/2019-09/schema"] = "2019-09",
        ["https://json-schema.org/draft/2020-12/schema"] = "2020-12",
        ["http://json-schema.org/draft-03/schema"] = "draft-03",
    };

    // Keywords introduced in 2019-09/2020-12. Without a $schema they mean the document was written for a
    // newer draft, and the validator would silently ignore them.
    private static readonly HashSet<string> NewerKeywords = new(StringComparer.Ordinal)
    {
        "$anchor", "$dynamicRef", "$dynamicAnchor", "$recursiveRef", "$recursiveAnchor", "$vocabulary",
        "dependentRequired", "dependentSchemas", "unevaluatedProperties", "unevaluatedItems", "prefixItems",
        "minContains", "maxContains",
    };

    public static async Task<JsonPayloadSchema> LoadAsync(
        string text, string label, string? documentPath, ValidationOptions options, CancellationToken cancellationToken)
    {
        var utf8 = System.Text.Encoding.UTF8.GetBytes(text);
        if (utf8.LongLength > options.MaxSchemaBytes)
        {
            throw new SchemaLoadException(SchemaErrorCodes.SchemaTooLarge, $"The schema is larger than {options.MaxSchemaBytes} bytes.");
        }

        var version = CheckDocument(utf8, documentPath ?? label, options, isRoot: true);
        var state = new ResolverState(documentPath is null ? null : Path.GetDirectoryName(Path.GetFullPath(documentPath)), options);
        try
        {
            var schema = await JsonSchema.FromJsonAsync(
                text, documentPath is null ? null : Path.GetFullPath(documentPath), s => state.CreateResolver(s), cancellationToken).ConfigureAwait(false);
            return new JsonPayloadSchema(schema, label, version);
        }
        catch (Exception ex) when (Unwrap(ex) is SchemaLoadException inner)
        {
            throw inner;
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not SchemaLoadException)
        {
            // Library messages can quote schema content; the schema is not secret, but keep the message short.
            throw new SchemaLoadException(SchemaErrorCodes.InvalidSchema, "The JSON Schema could not be loaded: " + FirstLine(ex.Message), ex);
        }
    }

    /// <summary>Checks well-formedness, size and version, and refuses remote references. Returns the version.</summary>
    internal static string CheckDocument(byte[] utf8, string name, ValidationOptions options, bool isRoot)
    {
        var problem = StrictJsonCheck.Check(utf8, options.MaxDepth * 4);
        if (problem is not null)
        {
            var code = problem.Code == IssueCodes.PayloadTooDeep ? SchemaErrorCodes.SchemaTooLarge : SchemaErrorCodes.InvalidSchema;
            throw new SchemaLoadException(code, $"Schema {name}: {problem.Message} ({problem.Location})");
        }

        var hasBom = utf8.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]);
        using var document = JsonDocument.Parse(hasBom ? utf8.AsMemory(3) : utf8.AsMemory(),
            new JsonDocumentOptions { MaxDepth = options.MaxDepth * 4 + 1 });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new SchemaLoadException(SchemaErrorCodes.InvalidSchema, $"Schema {name}: the root of a JSON Schema must be an object.");
        }

        string version;
        if (root.TryGetProperty("$schema", out var declared))
        {
            var uri = (declared.ValueKind == JsonValueKind.String ? declared.GetString() : null)?.TrimEnd('#') ?? string.Empty;
            if (KnownDrafts.TryGetValue(uri, out var known))
            {
                version = known;
            }
            else if (UnsupportedDrafts.TryGetValue(uri, out var unsupported))
            {
                throw new SchemaLoadException(SchemaErrorCodes.UnsupportedSchema,
                    $"Schema {name} declares JSON Schema {unsupported}. Supported versions are draft-04, draft-06 and draft-07.");
            }
            else
            {
                throw new SchemaLoadException(SchemaErrorCodes.UnsupportedSchema,
                    $"Schema {name} declares an unrecognised $schema. Supported versions are draft-04, draft-06 and draft-07.");
            }
        }
        else
        {
            var newer = FindNewerKeyword(root);
            if (newer is not null)
            {
                throw new SchemaLoadException(SchemaErrorCodes.UnsupportedSchema,
                    $"Schema {name} has no $schema and uses '{newer}', a JSON Schema 2019-09/2020-12 keyword that is not supported.");
            }

            version = isRoot ? "draft-07 (assumed, no $schema)" : "draft-07";
        }

        CheckReferences(root, name);
        return version;
    }

    private static string? FindNewerKeyword(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    if (NewerKeywords.Contains(property.Name))
                    {
                        return property.Name;
                    }

                    var found = FindNewerKeyword(property.Value);
                    if (found is not null)
                    {
                        return found;
                    }
                }

                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    var found = FindNewerKeyword(item);
                    if (found is not null)
                    {
                        return found;
                    }
                }

                break;
        }

        return null;
    }

    private static void CheckReferences(JsonElement element, string name)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    if (property.Name is "$ref" or "$id" or "id" && property.Value.ValueKind == JsonValueKind.String)
                    {
                        var value = property.Value.GetString() ?? string.Empty;
                        if (IsRemote(value))
                        {
                            throw new SchemaLoadException(SchemaErrorCodes.ExternalReference,
                                $"Schema {name} uses a remote {property.Name} ({Describe(value)}). Remote schemas are never fetched; " +
                                "download the referenced schema and refer to it as a local file.");
                        }
                    }

                    CheckReferences(property.Value, name);
                }

                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    CheckReferences(item, name);
                }

                break;
        }
    }

    private static bool IsRemote(string reference)
    {
        if (reference.StartsWith('#'))
        {
            return false;
        }

        return Uri.TryCreate(reference, UriKind.Absolute, out var uri)
            && !uri.IsFile
            && !(uri.Scheme.Length == 1); // a Windows drive letter is not a scheme
    }

    private static string Describe(string reference)
    {
        return Uri.TryCreate(reference, UriKind.Absolute, out var uri) ? $"{uri.Scheme}:" : "absolute URI";
    }

    private static Exception Unwrap(Exception ex)
    {
        var current = ex;
        while (current.InnerException is not null
               && current is AggregateException or InvalidOperationException or System.Reflection.TargetInvocationException)
        {
            current = current.InnerException;
        }

        return current;
    }

    private static string FirstLine(string message)
    {
        var line = message.Split('\n')[0].Trim();
        return line.Length > 200 ? line[..200] + "..." : line;
    }

    /// <summary>Shared limits and the allowed directory for all documents of one root schema.</summary>
    internal sealed class ResolverState(string? baseDirectory, ValidationOptions options)
    {
        private readonly Lock gate = new();
        private int filesLoaded = 1;

        public ValidationOptions Options { get; } = options;

        public string? BaseDirectory { get; } = baseDirectory;

        public JsonReferenceResolver CreateResolver(JsonSchema schema) =>
            new RestrictedReferenceResolver(new JsonSchemaAppender(schema, new DefaultTypeNameGenerator()), this);

        public void CountFile()
        {
            lock (gate)
            {
                filesLoaded++;
                if (filesLoaded > Options.MaxSchemaFiles)
                {
                    throw new SchemaLoadException(SchemaErrorCodes.SchemaTooLarge,
                        $"The schema refers to more than {Options.MaxSchemaFiles} files.");
                }
            }
        }
    }

    /// <summary>Follows local file references inside the base directory only; never remote ones.</summary>
    private sealed class RestrictedReferenceResolver(JsonSchemaAppender appender, ResolverState state) : JsonReferenceResolver(appender)
    {
        public override Task<IJsonReference> ResolveUrlReferenceAsync(string url, CancellationToken cancellationToken)
        {
            throw new SchemaLoadException(SchemaErrorCodes.ExternalReference,
                "The schema refers to a remote URL. Remote schemas are never fetched; download it and refer to it as a local file.");
        }

        public override async Task<IJsonReference> ResolveFileReferenceAsync(string filePath, CancellationToken cancellationToken)
        {
            if (!state.Options.AllowLocalSchemaReferences)
            {
                throw new SchemaLoadException(SchemaErrorCodes.ExternalReference,
                    "The schema refers to another file, and local schema references are disabled.");
            }

            if (state.BaseDirectory is null)
            {
                throw new SchemaLoadException(SchemaErrorCodes.ExternalReference,
                    "The schema refers to another file, but it was not loaded from a file, so there is no directory to resolve it in.");
            }

            var full = Path.GetFullPath(filePath);
            var root = Path.TrimEndingDirectorySeparator(state.BaseDirectory) + Path.DirectorySeparatorChar;
            if (!full.StartsWith(root, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            {
                throw new SchemaLoadException(SchemaErrorCodes.ExternalReference,
                    "The schema refers to a file outside the schema's directory; only files in the same directory tree are followed.");
            }

            if (!File.Exists(full))
            {
                throw new SchemaLoadException(SchemaErrorCodes.SchemaUnreadable,
                    $"The referenced schema file {Path.GetRelativePath(state.BaseDirectory, full)} does not exist.");
            }

            state.CountFile();
            var bytes = InputReader.ReadFileBounded(full, state.Options.MaxSchemaBytes)
                ?? throw new SchemaLoadException(SchemaErrorCodes.SchemaTooLarge,
                    $"The referenced schema file {Path.GetRelativePath(state.BaseDirectory, full)} is larger than {state.Options.MaxSchemaBytes} bytes.");
            var relative = Path.GetRelativePath(state.BaseDirectory, full);
            CheckDocument(bytes, relative, state.Options, isRoot: false);
            var text = InputReader.DecodeUtf8(bytes)
                ?? throw new SchemaLoadException(SchemaErrorCodes.InvalidSchema, $"Schema {relative} is not valid UTF-8.");
            return await JsonSchema.FromJsonAsync(text, full, s => state.CreateResolver(s), cancellationToken).ConfigureAwait(false);
        }
    }
}
