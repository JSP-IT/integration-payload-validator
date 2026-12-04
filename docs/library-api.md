# Library API

Package: `JspIt.PayloadValidation` (.NET 10). Namespace: `JspIt.PayloadValidation`.

## `PayloadValidator`

```csharp
var validator = new PayloadValidator(new ValidationOptions { MaxPayloadBytes = 2 * 1024 * 1024 });
```

| Member | Purpose |
| --- | --- |
| `Task<PayloadSchema> LoadSchemaFileAsync(string path, PayloadFormat? format = null, string? label = null, CancellationToken ct = default)` | Loads a `.json` (JSON Schema) or `.xsd` (XML Schema) file. Local references resolve in the file's directory tree. |
| `Task<PayloadSchema> LoadJsonSchemaAsync(string schemaText, string label, string? baseDirectory = null, CancellationToken ct = default)` | Loads a JSON Schema from text. Without `baseDirectory`, references to other files are refused. |
| `PayloadSchema LoadXmlSchema(string schemaText, string label, string? baseDirectory = null)` | Loads an XML Schema from text. Without `baseDirectory`, includes and imports are refused. |
| `ValidationResult Validate(PayloadSchema schema, byte[] payload, string label)` | Validates a payload in memory. |
| `ValidationResult Validate(PayloadSchema schema, Stream payload, string label)` | Reads at most `MaxPayloadBytes` from the stream, then validates. |
| `ValidationResult ValidateFile(PayloadSchema schema, string path, string? label = null)` | Checks the file size, reads the file and validates it. |
| `static PayloadFormat? FormatFromExtension(string path)` | `.json` → JSON, `.xsd`/`.xml` → XML. |

Loaded `PayloadSchema` objects and the validator can be reused and shared between threads. Load each schema once and validate many payloads against it.

**Errors:** schema problems throw `SchemaLoadException` with a stable `Code`:

| Code | Meaning |
| --- | --- |
| `invalid-schema` | Not valid JSON Schema / XML Schema, or not well-formed. |
| `unsupported-schema` | A version or feature that is not supported (see [schema-support.md](schema-support.md)), or a DTD in an XSD. |
| `external-reference` | A remote reference, a local reference outside the schema's directory tree, or any file reference when local references are disabled. |
| `schema-too-large` | A schema file is over `MaxSchemaBytes`, nested too deeply, or refers to more than `MaxSchemaFiles` files. |
| `schema-unreadable` | The schema or a referenced file cannot be read or does not exist. |

Payload problems never throw. They are returned as results.

## `ValidationOptions`

| Property | Default | Meaning |
| --- | --- | --- |
| `MaxPayloadBytes` | 10 MiB | Largest payload. Larger payloads get `payload-too-large` and are not parsed. |
| `MaxSchemaBytes` | 5 MiB | Largest schema file, including each referenced file. |
| `MaxDepth` | 64 | Deepest nesting in payloads. Schemas may nest four times as deep. |
| `MaxIssues` | 100 | Most issues per payload. More set `IssuesTruncated`. |
| `MaxSchemaFiles` | 50 | Most files per schema, including the root. |
| `AllowLocalSchemaReferences` | `true` | Follow references to files in the schema's directory tree. Remote references are never followed. |
| `RedactValues` | `true` | Replace payload values (and unknown property names) in messages with `[redacted]`. |

## `ValidationResult`

| Property | Meaning |
| --- | --- |
| `Status` | `Valid`, `Invalid` (parsed, does not conform) or `Error` (could not be validated). |
| `Issues` | `ValidationIssue(Code, Message, Location)`, in document order where known. |
| `IssuesTruncated` | More issues existed than `MaxIssues`. |
| `PayloadLabel`, `SchemaLabel`, `Format` | What was validated, as labelled by the caller. |

Issue codes: `schema-violation`, `malformed-payload`, `payload-too-large`, `payload-too-deep`, `unsupported-payload` (DTD in XML, duplicate JSON property, unrepresentable number), `payload-unreadable`, `validation-timeout` (a schema pattern exceeded the process's regex timeout).

**Regular-expression timeout:** the schema libraries create regular expressions without a timeout. Set a process-wide default at startup, as the command-line tool does, so a catastrophic `pattern` cannot hang your service:

```csharp
AppDomain.CurrentDomain.SetData("REGEX_DEFAULT_MATCH_TIMEOUT", TimeSpan.FromSeconds(2));
```

`SourceLocation(Line, Column, Path)`: line and column are 1-based. For JSON, `Path` is a JSON Pointer (`/lines/0/quantity`). For XML, it is an element path without positions (`/invoice/line/quantity`). Any part can be `null` when the parser does not report it reliably.

## Reports

`new ValidationReport(schema, results)` writes `ToJson()` (the [versioned report format](report-format.md)) and `ToText()` (for terminals). `ValidationReport.EscapeControlCharacters(text)` escapes control and bidirectional characters for terminal output.
