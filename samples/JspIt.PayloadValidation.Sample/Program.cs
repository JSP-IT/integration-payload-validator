// Runnable library example. Run from the repository root:
//   dotnet run --project samples/JspIt.PayloadValidation.Sample
// It validates synthetic payloads from examples/ and prints the structured results.
using System.Globalization;
using System.Text;
using JspIt.PayloadValidation;
using JspIt.PayloadValidation.Reporting;

var validator = new PayloadValidator(new ValidationOptions
{
    MaxPayloadBytes = 1024 * 1024, // 1 MiB is plenty for these messages
    MaxDepth = 32,
});

// 1. A JSON Schema that refers to a local file (examples/order-json/common.schema.json).
var orderSchema = await validator.LoadSchemaFileAsync(Path.Combine("examples", "order-json", "order.schema.json"));

// 2. A payload received in memory, for example from a message queue. Only its label appears in results.
var payload = Encoding.UTF8.GetBytes("""
    {
      "orderId": "SO-000124",
      "orderDate": "2026-12-02",
      "customerId": "CUST-0042",
      "lines": [ { "sku": "ABC-1001", "quantity": 0, "unitPrice": { "amount": 19.90, "currency": "EUR" } } ]
    }
    """);
var result = validator.Validate(orderSchema, payload, "queue-message-124");
Console.WriteLine($"{result.PayloadLabel}: {result.Status}");
foreach (var issue in result.Issues)
{
    Console.WriteLine($"  {issue.Code} at {issue.Location}: {issue.Message}");
}

// 3. An XML Schema with a local include, and two payload files, written as a versioned JSON report.
var invoiceSchema = await validator.LoadSchemaFileAsync(Path.Combine("examples", "invoice-xml", "invoice.xsd"));
var results = new[] { "valid-invoice.xml", "invalid-invoice.xml" }
    .Select(name => validator.ValidateFile(invoiceSchema, Path.Combine("examples", "invoice-xml", name), name))
    .ToList();
var report = new ValidationReport(invoiceSchema, results);
Console.WriteLine(report.ToJson());

// Schema errors are exceptions with stable codes; payload problems are results.
try
{
    await validator.LoadJsonSchemaAsync("""{"$ref":"https://example.test/remote.json"}""", "remote.json");
}
catch (SchemaLoadException ex)
{
    Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Refused schema: {ex.Code}"));
}

return result.Status == ValidationStatus.Invalid && report.Invalid == 1 ? 0 : 1;
