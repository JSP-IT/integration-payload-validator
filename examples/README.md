# Integration examples

Synthetic payloads and schemas. Every name, number and value here is made up.

| Directory | Schema | Payloads |
| --- | --- | --- |
| `order-json/` | `order.schema.json` (draft-07) with a `$ref` to the local `common.schema.json` | `valid-order.json`, `invalid-order.json` (missing property, wrong pattern and date, out-of-range values, an unknown currency and an extra property) |
| `invoice-xml/` | `invoice.xsd` (XSD 1.0) with `xs:include` of `common-types.xsd` | `valid-invoice.xml`, `invalid-invoice.xml` (unknown currency, wrong number pattern, non-positive quantity, a non-numeric price, too many decimals) |

Run them from the repository root:

```shell
dotnet run --project src/JspIt.PayloadValidation.Cli -- validate --schema examples/order-json/order.schema.json examples/order-json/valid-order.json examples/order-json/invalid-order.json
dotnet run --project src/JspIt.PayloadValidation.Cli -- validate --schema examples/invoice-xml/invoice.xsd --format json examples/invoice-xml/valid-invoice.xml examples/invoice-xml/invalid-invoice.xml
```

The valid payloads exit with `0`. Any run that includes an invalid payload exits with `1`. The invalid payloads contain values such as `secret-price-value`, which must not appear in the output, and the tests check that they don't.

The library example in [samples/JspIt.PayloadValidation.Sample](../samples/JspIt.PayloadValidation.Sample/Program.cs) uses the same files.
