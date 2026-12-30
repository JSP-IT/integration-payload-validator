# Integration Payload Validator

[![CI](https://github.com/JSP-IT/integration-payload-validator/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/JSP-IT/integration-payload-validator/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/JSP-IT/integration-payload-validator)](https://github.com/JSP-IT/integration-payload-validator/releases)
[![License: Apache-2.0](https://img.shields.io/badge/license-Apache--2.0-blue.svg)](LICENSE)
![.NET 10](https://img.shields.io/badge/.NET-10-512bd4)
![JSON Schema and XSD](https://img.shields.io/badge/JSON%20Schema%20%7C%20XSD-555555)

Validate explicitly supplied **JSON** and **XML** integration payloads against **JSON Schema** and **XML Schema (XSD)**, as a .NET library or a command-line tool.

- **One result model for both formats.** Every payload is `valid`, `invalid` or `error`, with coded issues and the line, column and path where they occur, whenever the parser reports them reliably.
- **Safe with untrusted input.** Remote schemas are never fetched. XML DTDs and external entities are refused. Payload size and nesting depth are limited before parsing.
- **Payloads stay private.** Payloads are only read locally. Values are redacted from messages by default, and reports contain labels, codes and locations, never payload content.
- **Terminal and versioned JSON reports**, deterministic for the same input.

> **Schema validity is not business correctness.** A payload that matches its schema can still have the wrong customer, a total that doesn't add up, or a date in the past. This tool checks structure and data types only.

## Install

Requires the .NET 10 SDK or runtime. The packages are attached to each [GitHub release](https://github.com/JSP-IT/integration-payload-validator/releases); they are not published to nuget.org.

```shell
# Command-line tool
dotnet tool install --global JspIt.PayloadValidator.Tool --version 0.1.0 --add-source ./downloads
payload-validator --version

# Library
dotnet add package JspIt.PayloadValidation --version 0.1.0 --source ./downloads
```

Or build from source with `dotnet build IntegrationPayloadValidator.slnx` and run `dotnet run --project src/JspIt.PayloadValidation.Cli -- --help`.

## Command line

```shell
payload-validator validate --schema examples/order-json/order.schema.json examples/order-json/*.json
payload-validator validate --schema examples/invoice-xml/invoice.xsd --format json --output report.json examples/invoice-xml/*.xml
```

```text
Schema: order.schema.json (json, draft-07)

VALID   examples/order-json/valid-order.json
INVALID examples/order-json/invalid-order.json
  - schema-violation [line 1, column 1, /]: Required property 'customerId' is missing.
  - schema-violation [line 2, column 24, /orderId]: The string does not match the required pattern.
  - schema-violation [line 5, column 38, /lines/0/quantity]: The number is smaller than allowed.
  - schema-violation [line 8, column 17, /[redacted]]: A property is not allowed here.
  ...
```

| Option | Default | Meaning |
| --- | --- | --- |
| `--schema <file>` | required | `.json` for JSON Schema, `.xsd` for XML Schema. |
| `--schema-format json\|xml` | from extension | Use this when the extension does not show the format. |
| `--format text\|json` | `text` | `json` writes the [versioned report](docs/report-format.md). |
| `--output <file>` | standard output | Write the report to a file. It never overwrites the schema or a payload. |
| `--max-bytes <n>` | 10485760 | Largest payload, in bytes. Larger payloads are not parsed. |
| `--max-depth <n>` | 64 | Deepest nesting of JSON arrays and objects, or of XML elements. |
| `--max-issues <n>` | 100 | Most issues listed per payload. |
| `--no-local-refs` | off | Do not follow references to other local schema files. |
| `--show-values` | off | Do not redact payload values from messages. Use for local debugging only. |

**Exit codes:**
- `0`: every payload is valid.
- `1`: at least one payload is invalid or could not be validated (malformed, too large, too deep, unreadable).
- `2`: usage error, or the schema is unreadable, invalid, unsupported or refers to an external location.

## Library

```csharp
using JspIt.PayloadValidation;
using JspIt.PayloadValidation.Reporting;

var validator = new PayloadValidator(new ValidationOptions { MaxPayloadBytes = 1024 * 1024 });
var schema = await validator.LoadSchemaFileAsync("schemas/order.schema.json");

ValidationResult result = validator.Validate(schema, payloadBytes, label: "queue-message-124");
if (result.Status != ValidationStatus.Valid)
{
    foreach (var issue in result.Issues)
    {
        logger.LogWarning("{Code} at {Location}: {Message}", issue.Code, issue.Location, issue.Message);
    }
}

string json = new ValidationReport(schema, [result]).ToJson();
```

The API, its options and its error codes are described in [docs/library-api.md](docs/library-api.md). A runnable example is in [samples/JspIt.PayloadValidation.Sample](samples/JspIt.PayloadValidation.Sample/Program.cs). Run it from the repository root with `dotnet run --project samples/JspIt.PayloadValidation.Sample`.

## Supported schemas

| Format | Supported | Not supported |
| --- | --- | --- |
| JSON Schema | draft-04, draft-06, draft-07. A schema without `$schema` is treated as draft-07. | 2019-09, 2020-12 and draft-03 are refused with `unsupported-schema`, and so are 2019+ keywords (such as `unevaluatedProperties` or `prefixItems`) in a schema without `$schema`. |
| XML Schema | XSD 1.0, including `xs:include`, `xs:import` and `xs:redefine` of files in the schema's directory tree. | XSD 1.1 (`vc:minVersion="1.1"`, `xs:assert`, `xs:alternative`, ...) is refused. |

Details, including what each version check means, are in [docs/schema-support.md](docs/schema-support.md).

## Security and privacy

- **No network access.** Schema references to `http:`, `https:` or any other remote URI are refused with `external-reference`. Payloads cannot choose their own schema: `xsi:schemaLocation` is ignored. This rules out SSRF through schemas or payloads.
- **Local references stay local.** A reference to another file is followed only inside the schema file's own directory tree. There is a limit on the number and size of referenced files, and following local references can be turned off.
- **XML hardening.** DTDs are prohibited in payloads and schemas, so external entities and entity expansion (XXE, billion laughs) cannot occur.
- **Resource limits.** Payload size is checked before parsing. Nesting depth is checked by a streaming pass before the document is built in memory. The number of issues is capped. The command-line tool gives schema patterns a 2-second regex timeout (`validation-timeout`); library users should set one too (see [docs/library-api.md](docs/library-api.md)).
- **Strict JSON.** Comments, trailing commas, single quotes, `NaN` and duplicate property names are refused, even though the underlying schema library would accept some of them.
- **No payload content in output.** JSON messages are built from error kinds, never from values. XML messages have quoted values replaced with `[redacted]`; element, attribute and type names are kept. Property names that are not in the schema are redacted too. Nothing is logged.

See [docs/security.md](docs/security.md) for the threat model and its limits, and [SECURITY.md](SECURITY.md) to report a vulnerability.

## Integration examples

[examples/](examples) contains synthetic payloads and schemas:
- a sales order in JSON, whose schema refers to a local `common.schema.json`;
- an invoice in XML, whose schema includes `common-types.xsd`.

Each has a valid and an invalid payload. CI runs them all with the exit codes documented above. See [examples/README.md](examples/README.md).

## Limitations

- Only the JSON Schema and XSD versions above are supported. Unsupported versions are refused rather than partly checked.
- JSON `format` keywords (`date`, `email`, `uri`, ...) are checked as implemented by NJsonSchema, which may differ in edge cases from other validators.
- Locations come from the parsers. JSON issues have a line, column and JSON Pointer. XML issues have a line and column, and an element path without positions (`/invoice/line/quantity`). Errors on the root element's attributes may have no path.
- Redaction is pattern based for XML messages. A value that happens to equal an element name in the same document is not redacted.
- The whole payload (up to the size limit) is held in memory while it is validated.
- Schema validity is not business correctness; see the note at the top.

## Development

```shell
dotnet build IntegrationPayloadValidator.slnx
dotnet test --solution IntegrationPayloadValidator.slnx
```

[docs/dependencies.md](docs/dependencies.md) has the dependency license review (Apache-2.0 compatibility), and [CHANGELOG.md](CHANGELOG.md) the release history.

## License

[Apache-2.0](LICENSE). See [NOTICE](NOTICE) and [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
