using System.Text.Json;
using JspIt.PayloadValidation.Cli;
using JspIt.PayloadValidation.Reporting;

namespace JspIt.PayloadValidation.Tests;

public sealed class CliAndReportTests
{
    private static readonly string Examples = FindExamples();

    private static string FindExamples()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "examples");
            if (Directory.Exists(Path.Combine(candidate, "order-json")))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException("examples directory not found");
    }

    private static async Task<(int Code, string Out, string Err)> Run(params string[] args)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var code = await CliApp.RunAsync(args, stdout, stderr);
        return (code, stdout.ToString(), stderr.ToString());
    }

    private static string Ex(params string[] parts) => Path.Combine([Examples, .. parts]);

    [Fact]
    public async Task ExamplesValidateAsDocumented()
    {
        var json = await Run("validate", "--schema", Ex("order-json", "order.schema.json"), Ex("order-json", "valid-order.json"));
        Assert.Equal(CliApp.ExitValid, json.Code);
        var xml = await Run("validate", "--schema", Ex("invoice-xml", "invoice.xsd"), Ex("invoice-xml", "valid-invoice.xml"));
        Assert.Equal(CliApp.ExitValid, xml.Code);
        var invalid = await Run("validate", "--schema", Ex("order-json", "order.schema.json"), Ex("order-json", "invalid-order.json"));
        Assert.Equal(CliApp.ExitInvalid, invalid.Code);
        Assert.Contains("INVALID", invalid.Out, StringComparison.Ordinal);
        Assert.DoesNotContain("Synthetic value that should never appear", invalid.Out, StringComparison.Ordinal);
        var invoice = await Run("validate", "--schema", Ex("invoice-xml", "invoice.xsd"), Ex("invoice-xml", "invalid-invoice.xml"));
        Assert.DoesNotContain("secret-price-value", invoice.Out, StringComparison.Ordinal);
        Assert.DoesNotContain("GBP", invoice.Out, StringComparison.Ordinal);
    }

    [Fact]
    public async Task JsonReportIsVersionedAndDeterministic()
    {
        string[] args = ["validate", "--format", "json", "--schema", Ex("order-json", "order.schema.json"),
            Ex("order-json", "valid-order.json"), Ex("order-json", "invalid-order.json")];
        var first = await Run(args);
        var second = await Run(args);
        Assert.Equal(first.Out, second.Out);
        using var doc = JsonDocument.Parse(first.Out);
        var root = doc.RootElement;
        Assert.Equal("1.0", root.GetProperty("reportVersion").GetString());
        Assert.Equal("integration-payload-validator", root.GetProperty("tool").GetProperty("name").GetString());
        Assert.Equal("draft-07", root.GetProperty("schema").GetProperty("version").GetString());
        Assert.Equal(1, root.GetProperty("summary").GetProperty("valid").GetInt32());
        Assert.Equal(1, root.GetProperty("summary").GetProperty("invalid").GetInt32());
        var invalid = root.GetProperty("results")[1];
        Assert.Equal("invalid", invalid.GetProperty("status").GetString());
        var issue = invalid.GetProperty("issues")[0];
        Assert.Equal("schema-violation", issue.GetProperty("code").GetString());
        Assert.Equal(JsonValueKind.Number, issue.GetProperty("location").GetProperty("line").ValueKind);
        Assert.Contains("business", root.GetProperty("notice").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task OutputFileAndRefusalToOverwriteInputs()
    {
        using var dir = new TempDir();
        var schema = dir.Write("s.json", """{"type":"object"}""");
        var payload = dir.Write("p.json", "{}");
        var report = Path.Combine(dir.Path, "report.json");
        var ok = await Run("validate", "--schema", schema, "--format", "json", "--output", report, payload);
        Assert.Equal(CliApp.ExitValid, ok.Code);
        Assert.Equal(string.Empty, ok.Out);
        Assert.Contains("\"reportVersion\"", await File.ReadAllTextAsync(report), StringComparison.Ordinal);
        var refused = await Run("validate", "--schema", schema, "--output", payload, payload);
        Assert.Equal(CliApp.ExitUsage, refused.Code);
        Assert.Equal("{}", await File.ReadAllTextAsync(payload));
    }

    [Theory]
    [InlineData(new string[] { "validate", "x.json" }, "--schema is required")]
    [InlineData(new string[] { "validate", "--schema", "s.json" }, "at least one payload")]
    [InlineData(new string[] { "validate", "--schema", "s.json", "--max-bytes", "-1", "p.json" }, "positive integer")]
    [InlineData(new string[] { "validate", "--schema", "s.json", "--format", "yaml", "p.json" }, "text or json")]
    [InlineData(new string[] { "check" }, "unknown command")]
    [InlineData(new string[] { "validate", "--schema", "s.json", "--bogus", "p.json" }, "unknown option")]
    public async Task UsageErrorsExitWith2(string[] args, string message)
    {
        var result = await Run(args);
        Assert.Equal(CliApp.ExitUsage, result.Code);
        Assert.Contains(message, result.Err, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnusableSchemaExitsWith2WithoutReadingPayloads()
    {
        using var dir = new TempDir();
        var schema = dir.Write("remote.json", """{"type":"object","properties":{"a":{"$ref":"https://example.test/a.json"}}}""");
        var result = await Run("validate", "--schema", schema, Path.Combine(dir.Path, "does-not-exist.json"));
        Assert.Equal(CliApp.ExitUsage, result.Code);
        Assert.Contains(SchemaErrorCodes.ExternalReference, result.Err, StringComparison.Ordinal);
        var missing = await Run("validate", "--schema", Path.Combine(dir.Path, "nope.json"), "p.json");
        Assert.Equal(CliApp.ExitUsage, missing.Code);
    }

    [Fact]
    public async Task MissingOrOversizedPayloadsAreErrorsNotCrashes()
    {
        using var dir = new TempDir();
        var schema = dir.Write("s.json", """{"type":"object"}""");
        var big = dir.Write("big.json", "{\"a\":\"" + new string('x', 200) + "\"}");
        var result = await Run("validate", "--schema", schema, "--max-bytes", "100", "--format", "json", big, Path.Combine(dir.Path, "missing.json"));
        Assert.Equal(CliApp.ExitInvalid, result.Code);
        using var doc = JsonDocument.Parse(result.Out);
        var codes = doc.RootElement.GetProperty("results").EnumerateArray()
            .Select(r => r.GetProperty("issues")[0].GetProperty("code").GetString()).ToList();
        Assert.Equal([IssueCodes.PayloadTooLarge, IssueCodes.PayloadUnreadable], codes);
    }

    [Fact]
    public async Task VersionAndHelp()
    {
        var version = await Run("--version");
        Assert.StartsWith("payload-validator ", version.Out, StringComparison.Ordinal);
        var help = await Run("--help");
        Assert.Contains("Exit codes", help.Out, StringComparison.Ordinal);
    }

    [Fact]
    public void TextReportEscapesControlCharacters()
    {
        var schema = new PayloadValidator().LoadXmlSchema(Samples.InvoiceXsd, "invoice.xsd");
        var result = new ValidationResult("evil\u001b[2Jname\u202e.xml", "invoice.xsd", PayloadFormat.Xml, ValidationStatus.Valid, [], false);
        var text = new ValidationReport(schema, [result]).ToText();
        Assert.DoesNotContain("\u001b", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\u202e", text, StringComparison.Ordinal);
        Assert.Contains("\\u001b", text, StringComparison.Ordinal);
    }

    [Fact]
    public void SourceLocationText()
    {
        Assert.Equal("line 3, column 7, /a/0", new SourceLocation(3, 7, "/a/0").ToString());
        Assert.Equal("line 3", new SourceLocation(3, null, null).ToString());
        Assert.Equal("unknown location", new SourceLocation(null, null, null).ToString());
    }

    [Fact]
    public void OptionsRejectNonPositiveLimits()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new PayloadValidator(new ValidationOptions { MaxDepth = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PayloadValidator(new ValidationOptions { MaxPayloadBytes = -1 }));
    }
}

public sealed class RegexTimeoutTests
{
    [Fact]
    public async Task CatastrophicPatternTimesOutInsteadOfHanging()
    {
        using var dir = new TempDir();
        var schema = dir.Write("s.json", """{"type":"object","properties":{"a":{"type":"string","pattern":"^(a+)+$"}}}""");
        var payload = dir.Write("p.json", "{\"a\":\"" + new string('a', 40) + "!\"}");
        var cli = Path.Combine(AppContext.BaseDirectory, "payload-validator.dll");
        var start = new System.Diagnostics.ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var arg in new[] { cli, "validate", "--format", "json", "--schema", schema, payload })
        {
            start.ArgumentList.Add(arg);
        }

        using var process = System.Diagnostics.Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await process.WaitForExitAsync(timeout.Token);
        Assert.Equal(1, process.ExitCode);
        Assert.Contains("\"validation-timeout\"", await output, StringComparison.Ordinal);
    }
}
