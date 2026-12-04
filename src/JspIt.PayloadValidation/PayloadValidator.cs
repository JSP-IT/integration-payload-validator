using System.Text;
using JspIt.PayloadValidation.Internal;
using JspIt.PayloadValidation.Json;
using JspIt.PayloadValidation.Xml;

namespace JspIt.PayloadValidation;

/// <summary>
/// Loads JSON Schema and XML Schema documents and validates explicitly supplied payloads against them.
/// </summary>
/// <remarks>
/// <para>Nothing is fetched over the network: remote schema references are refused, XML DTDs are prohibited,
/// external XML entities are never resolved, and <c>xsi:schemaLocation</c> hints in payloads are ignored.</para>
/// <para>Payload content is never logged or written anywhere by this class. Results carry locations and
/// messages; payload values are redacted from messages unless <see cref="ValidationOptions.RedactValues"/> is false.</para>
/// <para>Schema validity is not business correctness: a valid payload can still be wrong for its purpose.</para>
/// <para>Instances are safe to share between threads once created.</para>
/// </remarks>
public sealed class PayloadValidator
{
    /// <summary>Creates a validator with the given options, or the defaults.</summary>
    public PayloadValidator(ValidationOptions? options = null)
    {
        Options = options ?? new ValidationOptions();
        Options.Validate();
    }

    /// <summary>The limits and behaviour in use.</summary>
    public ValidationOptions Options { get; }

    /// <summary>
    /// Loads a schema file. The format comes from the extension (<c>.json</c> for JSON Schema, <c>.xsd</c> for
    /// XML Schema) unless <paramref name="format"/> is given. Local references are resolved in the file's directory tree.
    /// </summary>
    /// <exception cref="SchemaLoadException">The schema is unreadable, invalid, unsupported or refers to an external location.</exception>
    public async Task<PayloadSchema> LoadSchemaFileAsync(string path, PayloadFormat? format = null, string? label = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var resolved = format ?? FormatFromExtension(path)
            ?? throw new SchemaLoadException(SchemaErrorCodes.UnsupportedSchema,
                $"Cannot tell the schema format of {Path.GetFileName(path)}; use a .json or .xsd file or specify the format.");
        label ??= Path.GetFileName(path);
        byte[]? bytes;
        try
        {
            bytes = InputReader.ReadFileBounded(path, Options.MaxSchemaBytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new SchemaLoadException(SchemaErrorCodes.SchemaUnreadable, $"Schema {label} could not be read.", ex);
        }

        if (bytes is null)
        {
            throw new SchemaLoadException(SchemaErrorCodes.SchemaTooLarge, $"Schema {label} is larger than {Options.MaxSchemaBytes} bytes.");
        }

        return resolved == PayloadFormat.Json
            ? await LoadJsonAsync(bytes, label, path, cancellationToken).ConfigureAwait(false)
            : XmlSchemaLoader.Load(bytes, label, path, Options);
    }

    /// <summary>
    /// Loads a JSON Schema from text. Without <paramref name="baseDirectory"/> it cannot refer to other files.
    /// </summary>
    /// <exception cref="SchemaLoadException">The schema is invalid, unsupported or refers to an external location.</exception>
    public Task<PayloadSchema> LoadJsonSchemaAsync(string schemaText, string label, string? baseDirectory = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(schemaText);
        ArgumentException.ThrowIfNullOrEmpty(label);
        var documentPath = baseDirectory is null ? null : Path.Combine(baseDirectory, label);
        return LoadJsonAsync(Encoding.UTF8.GetBytes(schemaText), label, documentPath, cancellationToken);
    }

    /// <summary>
    /// Loads an XML Schema from text. Without <paramref name="baseDirectory"/> it cannot include or import other files.
    /// </summary>
    /// <exception cref="SchemaLoadException">The schema is invalid, unsupported or refers to an external location.</exception>
    public PayloadSchema LoadXmlSchema(string schemaText, string label, string? baseDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(schemaText);
        ArgumentException.ThrowIfNullOrEmpty(label);
        var documentPath = baseDirectory is null ? null : Path.Combine(baseDirectory, label);
        return XmlSchemaLoader.Load(Encoding.UTF8.GetBytes(schemaText), label, documentPath, Options);
    }

    /// <summary>Validates a payload held in memory.</summary>
    public ValidationResult Validate(PayloadSchema schema, byte[] payload, string label)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentException.ThrowIfNullOrEmpty(label);
        if (payload.LongLength > Options.MaxPayloadBytes)
        {
            return TooLarge(schema, label);
        }

        try
        {
            var (status, issues, truncated) = schema switch
            {
                JsonPayloadSchema json => JsonPayloadCheck.Validate(json, payload, Options),
                XmlPayloadSchema xml => XmlPayloadCheck.Validate(xml, payload, Options),
                _ => throw new ArgumentException("Unknown schema type.", nameof(schema)),
            };
            return new ValidationResult(label, schema.Label, schema.Format, status, issues, truncated);
        }
        catch (System.Text.RegularExpressions.RegexMatchTimeoutException)
        {
            return new ValidationResult(label, schema.Label, schema.Format, ValidationStatus.Error,
                [new ValidationIssue(IssueCodes.ValidationTimeout,
                    "A pattern in the schema took too long to evaluate on this payload; it was not validated.", null)],
                false);
        }
    }

    /// <summary>Validates a payload from a stream. At most <see cref="ValidationOptions.MaxPayloadBytes"/> are read.</summary>
    public ValidationResult Validate(PayloadSchema schema, Stream payload, string label)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentException.ThrowIfNullOrEmpty(label);
        byte[]? bytes;
        try
        {
            bytes = InputReader.ReadBounded(payload, Options.MaxPayloadBytes);
        }
        catch (IOException)
        {
            return Unreadable(schema, label);
        }

        return bytes is null ? TooLarge(schema, label) : Validate(schema, bytes, label);
    }

    /// <summary>Validates a payload file. Its size is checked before it is read.</summary>
    public ValidationResult ValidateFile(PayloadSchema schema, string path, string? label = null)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentException.ThrowIfNullOrEmpty(path);
        label ??= path;
        byte[]? bytes;
        try
        {
            bytes = InputReader.ReadFileBounded(path, Options.MaxPayloadBytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Unreadable(schema, label);
        }

        return bytes is null ? TooLarge(schema, label) : Validate(schema, bytes, label);
    }

    /// <summary>The format implied by a file extension, or null.</summary>
    public static PayloadFormat? FormatFromExtension(string path) =>
        Path.GetExtension(path).ToUpperInvariant() switch
        {
            ".JSON" => PayloadFormat.Json,
            ".XSD" or ".XML" => PayloadFormat.Xml,
            _ => null,
        };

    private async Task<PayloadSchema> LoadJsonAsync(byte[] bytes, string label, string? documentPath, CancellationToken cancellationToken)
    {
        var text = InputReader.DecodeUtf8(bytes)
            ?? throw new SchemaLoadException(SchemaErrorCodes.InvalidSchema, $"Schema {label} is not valid UTF-8.");
        return await JsonSchemaLoader.LoadAsync(text, label, documentPath, Options, cancellationToken).ConfigureAwait(false);
    }

    private ValidationResult TooLarge(PayloadSchema schema, string label) =>
        new(label, schema.Label, schema.Format, ValidationStatus.Error,
            [new ValidationIssue(IssueCodes.PayloadTooLarge, $"The payload is larger than {Options.MaxPayloadBytes} bytes and was not parsed.", null)],
            false);

    private static ValidationResult Unreadable(PayloadSchema schema, string label) =>
        new(label, schema.Label, schema.Format, ValidationStatus.Error,
            [new ValidationIssue(IssueCodes.PayloadUnreadable, "The payload could not be read.", null)], false);
}
