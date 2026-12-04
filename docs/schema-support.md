# Supported schema versions

## JSON Schema

| `$schema` | Result |
| --- | --- |
| `http://json-schema.org/draft-04/schema#` | Supported (`draft-04`) |
| `http://json-schema.org/draft-06/schema#` | Supported (`draft-06`) |
| `http://json-schema.org/draft-07/schema#` | Supported (`draft-07`) |
| absent | Treated as draft-07; reported as `draft-07 (assumed, no $schema)`. Refused with `unsupported-schema` if the schema uses a keyword from 2019-09 or later anywhere (`$anchor`, `$dynamicRef`, `$dynamicAnchor`, `$recursiveRef`, `$recursiveAnchor`, `$vocabulary`, `dependentRequired`, `dependentSchemas`, `unevaluatedProperties`, `unevaluatedItems`, `prefixItems`, `minContains`, `maxContains`), because a draft-07 validator would silently ignore it. |
| `https://json-schema.org/draft/2019-09/schema` | Refused (`unsupported-schema`) |
| `https://json-schema.org/draft/2020-12/schema` | Refused (`unsupported-schema`) |
| `http://json-schema.org/draft-03/schema#` or anything else | Refused (`unsupported-schema`) |

The same check applies to every referenced schema file. `$defs` is accepted in draft-07 schemas, because it is commonly used there for local definitions and resolves as a JSON Pointer.

**References (`$ref`):**
- References inside the document (`#/definitions/...`) are always followed.
- References to other files are followed when the schema was loaded from a file and the target is inside that file's directory tree. With `AllowLocalSchemaReferences = false` (`--no-local-refs`), they are refused.
- A reference or `$id` with a remote URI (`http:`, `https:`, `urn:`, `ftp:`, ...) is refused with `external-reference` before anything is resolved. The resolver also refuses any remote lookup the schema library would make.

**Formats:** `format` values that NJsonSchema implements are checked: `date-time`, `date`, `time`, `duration`, `email`, `hostname`, `ipv4`, `ipv6`, `uri`, `uuid`/`guid` and `byte`/`base64`. Unknown formats are ignored, as the JSON Schema specification allows.

## XML Schema

- **XML Schema 1.0**, as implemented by .NET's `System.Xml.Schema` (`XmlSchemaSet`), is supported.
- **XML Schema 1.1** is refused with `unsupported-schema`. A schema counts as 1.1 when it uses `vc:minVersion="1.1"` or any of `xs:assert`, `xs:assertion`, `xs:alternative`, `xs:openContent`, `xs:defaultOpenContent` or `xs:override`.
- `xs:include`, `xs:import` and `xs:redefine` are followed only to files inside the main schema file's directory tree. Remote locations are refused.
- A DTD (`<!DOCTYPE`) in a schema is refused.

Payloads are validated with identity constraints (`xs:key`, `xs:unique`, `xs:keyref`) and warnings enabled. Inline schemas and `xsi:schemaLocation` / `xsi:noNamespaceSchemaLocation` hints in the payload are ignored: the payload is always validated against the schema you supplied.
