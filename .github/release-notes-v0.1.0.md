# Integration Payload Validator v0.1.0

First release of a .NET 10 library and command-line tool for validating explicitly supplied JSON and XML integration payloads against JSON Schema and XML Schema.

> **Schema validity is not business correctness.** A payload that matches its schema can still be wrong for the process that receives it.

## Packages

- `JspIt.PayloadValidation` 0.1.0: the library.
- `JspIt.PayloadValidator.Tool` 0.1.0: the `payload-validator` command-line tool (a .NET tool).

Both are attached to this release and are not published to nuget.org. Install the tool with `dotnet tool install --global JspIt.PayloadValidator.Tool --version 0.1.0 --add-source <download folder>`.

## Highlights

- **JSON Schema draft-04, -06 and -07, and XML Schema 1.0.** Newer JSON Schema drafts and XSD 1.1 are refused with `unsupported-schema` instead of being partly checked.
- **Unified results:** `valid`, `invalid` or `error`, with coded issues and line, column and path (JSON Pointer or element path) where the parser reports them.
- **Terminal and versioned JSON reports** (`reportVersion` 1.0), deterministic for the same input.
- **Exit codes for CI:** 0 all valid, 1 invalid or unvalidated payloads, 2 usage or schema errors.

## Security and privacy

- Remote schema references are never fetched (`external-reference`). Local references must stay inside the schema's directory tree.
- XML DTDs, external entities and entity expansion are refused. Payloads cannot choose their schema (`xsi:schemaLocation` is ignored).
- Payload size and nesting depth are checked before parsing. Duplicate JSON properties and non-standard JSON are refused.
- Payloads are only read locally and never logged. Values are redacted from messages by default.

## Known limitations

- XML redaction relies on quoting in `System.Xml` messages. A value identical to a node name in the same document is not redacted.
- The command-line tool limits schema patterns to 2 seconds per match (`validation-timeout`). Library users must set `REGEX_DEFAULT_MATCH_TIMEOUT` themselves.
- The whole payload, up to the size limit, is held in memory.

See the [README](https://github.com/JSP-IT/integration-payload-validator/blob/v0.1.0/README.md), [docs](https://github.com/JSP-IT/integration-payload-validator/tree/v0.1.0/docs) and [CHANGELOG](https://github.com/JSP-IT/integration-payload-validator/blob/v0.1.0/CHANGELOG.md).
