# Security model

The validator is meant to run on **untrusted payloads**, such as messages from a partner system, and **semi-trusted schemas** written by your team or by a partner. It reads only what it is given and never contacts other systems.

## What is protected

| Threat | Protection |
| --- | --- |
| SSRF or data exfiltration through schema references | Remote `$ref`/`$id` and `xs:include`/`xs:import`/`xs:redefine` locations are refused before resolution. The JSON reference resolver and the XML resolver both refuse remote URIs; nothing is fetched over the network. |
| Payload choosing its own schema | `xsi:schemaLocation` and inline schemas in payloads are ignored. |
| Path traversal through schema references | Local references must resolve inside the schema file's directory tree (`..` that leaves it is refused). |
| XML external entities (XXE), entity expansion (billion laughs) | DTD processing is prohibited for payloads and schemas, and no XML resolver is available to payloads. |
| Memory exhaustion from large input | Payload and schema size limits are checked before parsing (file length first, then a bounded read). |
| Stack or memory exhaustion from deep nesting | A streaming pass checks nesting depth before a document tree is built (JSON: `System.Text.Json` reader; XML: `XmlReader` depth). Schemas allow four times the payload depth. |
| Catastrophic regular expressions in schemas (CLI) | A 2-second default regex timeout; affected payloads get `validation-timeout`. |
| Reference amplification | At most `MaxSchemaFiles` (default 50) files per schema, each within `MaxSchemaBytes`. |
| Ambiguous JSON | Duplicate property names, comments, trailing commas and non-standard tokens are refused before validation, so different parsers cannot disagree about the document. |
| Leaking payload data | No logging. JSON messages are built from error kinds and schema-defined names only. XML messages have quoted values replaced. Unknown property names (from the payload) are redacted. Reports contain labels supplied by the caller, codes, locations and messages, never content. Terminal output escapes control and bidirectional characters. |

## What is not protected

- **Regular-expression cost, in library use.** `pattern` keywords and `xs:pattern` facets run on .NET regular expressions created by the libraries involved, without their own timeout. The command-line tool sets a process-wide default timeout of 2 seconds (`REGEX_DEFAULT_MATCH_TIMEOUT`), and a payload that hits it gets `validation-timeout` instead of hanging the tool. Applications using the library should set the same `AppContext` value at startup; otherwise a catastrophic pattern in a schema can be slow on crafted input. Review patterns in schemas you did not write.
- **Business correctness.** A valid payload is only structurally valid.
- **Redaction is best effort.** XML messages come from `System.Xml`, and redaction relies on its quoting. A value that is identical to an element or attribute name in the same document stays visible. With `RedactValues = false` (`--show-values`) values appear in messages; use that only locally.
- **Labels are not redacted.** Payload labels (file paths in the CLI) appear in reports as given.
- **Trust in the schema directory.** Files in the schema's directory tree are trusted as schema input. Do not point the validator at a schema inside a directory that untrusted parties can write to.

To report a vulnerability, see [SECURITY.md](../SECURITY.md).
