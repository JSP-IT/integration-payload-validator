# JSON report format (version 1.0)

`payload-validator validate --format json` and `ValidationReport.ToJson()` write one JSON object. The output is deterministic: the same schema and payloads give byte-identical reports, with no timestamps or absolute paths added by the tool.

```json
{
  "reportVersion": "1.0",
  "tool": { "name": "integration-payload-validator", "version": "0.1.0" },
  "schema": { "label": "invoice.xsd", "format": "xml", "version": "xsd-1.0" },
  "summary": { "payloads": 2, "valid": 1, "invalid": 1, "errors": 0 },
  "results": [
    {
      "payload": "examples/invoice-xml/invalid-invoice.xml",
      "status": "invalid",
      "issuesTruncated": false,
      "issues": [
        {
          "code": "schema-violation",
          "message": "The 'urn:example:invoice:1:total' element is invalid - The value '[redacted]' is invalid according to its datatype 'urn:example:invoice:1:AmountType' - The FractionDigits constraint failed.",
          "location": { "line": 11, "column": 19, "path": "/invoice/total" }
        }
      ]
    }
  ],
  "notice": "Schema validation checks structure and data types only. ..."
}
```

| Field | Meaning |
| --- | --- |
| `reportVersion` | `"1.0"`. A change in the major number means an incompatible structure; new optional fields may be added in minor versions. |
| `schema.version` | `draft-04`, `draft-06`, `draft-07`, `draft-07 (assumed, no $schema)` or `xsd-1.0`. |
| `results[].status` | `valid`, `invalid` or `error`. |
| `results[].issues[].code` | See [library-api.md](library-api.md). |
| `results[].issues[].location` | `null`, or an object whose `line`, `column` and `path` may each be `null`. |
| `notice` | A reminder that schema validity is not business correctness. |

Messages may change wording between versions; use `code` and `location` in automation.
