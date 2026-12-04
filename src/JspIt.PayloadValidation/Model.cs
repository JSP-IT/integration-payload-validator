namespace JspIt.PayloadValidation;

/// <summary>Payload and schema formats supported by the validator.</summary>
public enum PayloadFormat
{
    /// <summary>JSON payloads validated against JSON Schema.</summary>
    Json,

    /// <summary>XML payloads validated against XML Schema (XSD) 1.0.</summary>
    Xml,
}

/// <summary>Outcome of validating one payload.</summary>
public enum ValidationStatus
{
    /// <summary>The payload conforms to the schema. This says nothing about business correctness.</summary>
    Valid,

    /// <summary>The payload was parsed and does not conform to the schema.</summary>
    Invalid,

    /// <summary>The payload could not be validated: it is malformed, too large, too deeply nested, unreadable, or uses unsupported input.</summary>
    Error,
}

/// <summary>A position in the payload. Any part may be unknown.</summary>
/// <param name="Line">1-based line number, when the parser reported it.</param>
/// <param name="Column">1-based column (character position), when the parser reported it.</param>
/// <param name="Path">JSON Pointer (JSON) or element path (XML), when known.</param>
public sealed record SourceLocation(int? Line, int? Column, string? Path)
{
    /// <summary>A human-readable form such as <c>line 4, column 12, /order/items/0</c>.</summary>
    public override string ToString()
    {
        var parts = new List<string>(3);
        if (Line is { } line)
        {
            parts.Add(Column is { } column
                ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"line {line}, column {column}")
                : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"line {line}"));
        }

        if (!string.IsNullOrEmpty(Path))
        {
            parts.Add(Path);
        }

        return parts.Count == 0 ? "unknown location" : string.Join(", ", parts);
    }
}

/// <summary>One finding about a payload.</summary>
/// <param name="Code">A stable, machine-readable code from <see cref="IssueCodes"/>.</param>
/// <param name="Message">A description. Payload values are redacted unless <see cref="ValidationOptions.RedactValues"/> is false.</param>
/// <param name="Location">Where the issue was found, when reliably known.</param>
public sealed record ValidationIssue(string Code, string Message, SourceLocation? Location);

/// <summary>The result of validating one payload against one schema.</summary>
/// <param name="PayloadLabel">The caller-supplied name of the payload, for example a file name. Never its content.</param>
/// <param name="SchemaLabel">The caller-supplied name of the schema.</param>
/// <param name="Format">The payload format.</param>
/// <param name="Status">The outcome.</param>
/// <param name="Issues">Findings, in document order where the parser provides it. Empty when valid.</param>
/// <param name="IssuesTruncated">True when more issues existed than <see cref="ValidationOptions.MaxIssues"/>.</param>
public sealed record ValidationResult(
    string PayloadLabel,
    string SchemaLabel,
    PayloadFormat Format,
    ValidationStatus Status,
    IReadOnlyList<ValidationIssue> Issues,
    bool IssuesTruncated);

/// <summary>Stable issue codes used in results and reports.</summary>
public static class IssueCodes
{
    /// <summary>The payload does not conform to the schema.</summary>
    public const string SchemaViolation = "schema-violation";

    /// <summary>The payload is not well-formed JSON or XML.</summary>
    public const string MalformedPayload = "malformed-payload";

    /// <summary>The payload is larger than <see cref="ValidationOptions.MaxPayloadBytes"/>.</summary>
    public const string PayloadTooLarge = "payload-too-large";

    /// <summary>The payload is nested deeper than <see cref="ValidationOptions.MaxDepth"/>.</summary>
    public const string PayloadTooDeep = "payload-too-deep";

    /// <summary>The payload uses input that is refused for safety, such as a DTD or a duplicate JSON property.</summary>
    public const string UnsupportedPayload = "unsupported-payload";

    /// <summary>The payload could not be read.</summary>
    public const string PayloadUnreadable = "payload-unreadable";

    /// <summary>
    /// A pattern in the schema took longer than the process's regular-expression timeout on this payload
    /// (see <c>REGEX_DEFAULT_MATCH_TIMEOUT</c>; the command-line tool sets 2 seconds).
    /// </summary>
    public const string ValidationTimeout = "validation-timeout";
}

/// <summary>Limits and behaviour for loading schemas and validating payloads.</summary>
public sealed record ValidationOptions
{
    /// <summary>Default <see cref="MaxPayloadBytes"/>: 10 MiB.</summary>
    public const long DefaultMaxPayloadBytes = 10L * 1024 * 1024;

    /// <summary>Largest accepted payload, in bytes. Larger payloads are not parsed.</summary>
    public long MaxPayloadBytes { get; init; } = DefaultMaxPayloadBytes;

    /// <summary>Largest accepted schema file, in bytes (each file, including referenced local files).</summary>
    public long MaxSchemaBytes { get; init; } = 5L * 1024 * 1024;

    /// <summary>Deepest accepted nesting of JSON objects and arrays or XML elements, in payloads and schemas.</summary>
    public int MaxDepth { get; init; } = 64;

    /// <summary>Most issues reported per payload; further issues set <see cref="ValidationResult.IssuesTruncated"/>.</summary>
    public int MaxIssues { get; init; } = 100;

    /// <summary>Most schema files loaded for one schema, including local references.</summary>
    public int MaxSchemaFiles { get; init; } = 50;

    /// <summary>
    /// Whether schema references to other files in the schema's own directory tree are followed.
    /// Remote (network) references are never followed.
    /// </summary>
    public bool AllowLocalSchemaReferences { get; init; } = true;

    /// <summary>Whether payload values are replaced with <c>[redacted]</c> in messages. On by default.</summary>
    public bool RedactValues { get; init; } = true;

    /// <summary>Checks that the limits are positive.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A limit is zero or negative.</exception>
    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxPayloadBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxSchemaBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxDepth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxIssues);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxSchemaFiles);
    }
}

/// <summary>A schema could not be loaded or is not supported.</summary>
public sealed class SchemaLoadException : Exception
{
    /// <summary>Creates the exception.</summary>
    public SchemaLoadException()
        : this(SchemaErrorCodes.InvalidSchema, "The schema could not be loaded.")
    {
    }

    /// <summary>Creates the exception with a message.</summary>
    public SchemaLoadException(string message)
        : this(SchemaErrorCodes.InvalidSchema, message)
    {
    }

    /// <summary>Creates the exception with a message and inner exception.</summary>
    public SchemaLoadException(string message, Exception innerException)
        : base(message, innerException)
    {
        Code = SchemaErrorCodes.InvalidSchema;
    }

    /// <summary>Creates the exception with a code and message.</summary>
    public SchemaLoadException(string code, string message)
        : base(message)
    {
        Code = code;
    }

    /// <summary>Creates the exception with a code, message and inner exception.</summary>
    public SchemaLoadException(string code, string message, Exception? innerException)
        : base(message, innerException)
    {
        Code = code;
    }

    /// <summary>A stable code from <see cref="SchemaErrorCodes"/>.</summary>
    public string Code { get; }
}

/// <summary>Stable codes for schema loading failures.</summary>
public static class SchemaErrorCodes
{
    /// <summary>The schema is not valid JSON Schema or XML Schema.</summary>
    public const string InvalidSchema = "invalid-schema";

    /// <summary>The schema uses a version or feature this tool does not support.</summary>
    public const string UnsupportedSchema = "unsupported-schema";

    /// <summary>The schema refers to a remote location, or to a file outside its directory tree.</summary>
    public const string ExternalReference = "external-reference";

    /// <summary>A schema file is too large, too deep, or there are too many referenced files.</summary>
    public const string SchemaTooLarge = "schema-too-large";

    /// <summary>The schema could not be read.</summary>
    public const string SchemaUnreadable = "schema-unreadable";
}
