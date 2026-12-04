namespace JspIt.PayloadValidation.Tests;

public sealed class JsonValidationTests
{
    private static async Task<(PayloadValidator Validator, PayloadSchema Schema)> Order(ValidationOptions? options = null)
    {
        var validator = new PayloadValidator(options);
        return (validator, await validator.LoadJsonSchemaAsync(Samples.OrderSchema, "order.schema.json"));
    }

    [Fact]
    public async Task ValidPayloadHasNoIssues()
    {
        var (validator, schema) = await Order();
        var result = validator.Validate(schema, Samples.Utf8("""{"id":"SO-001","lines":[{"qty":2}]}"""), "ok.json");
        Assert.Equal(ValidationStatus.Valid, result.Status);
        Assert.Empty(result.Issues);
        Assert.Equal("draft-07", schema.Version);
        Assert.Equal(PayloadFormat.Json, result.Format);
    }

    [Fact]
    public async Task ViolationsHaveCodesLinesColumnsAndJsonPointers()
    {
        var (validator, schema) = await Order();
        var payload = "{\n  \"id\": \"bad\",\n  \"lines\": [ {\"qty\": 0}, {} ]\n}";
        var result = validator.Validate(schema, Samples.Utf8(payload), "bad.json");
        Assert.Equal(ValidationStatus.Invalid, result.Status);
        Assert.All(result.Issues, i => Assert.Equal(IssueCodes.SchemaViolation, i.Code));
        var pointers = result.Issues.Select(i => i.Location!.Path).ToList();
        Assert.Equal(["/id", "/lines/0/qty", "/lines/1"], pointers);
        Assert.Equal(2, result.Issues[0].Location!.Line);
        Assert.NotNull(result.Issues[0].Location!.Column);
        Assert.Contains("pattern", result.Issues[0].Message, StringComparison.Ordinal);
        Assert.Equal("Required property 'qty' is missing.", result.Issues[2].Message);
    }

    [Fact]
    public async Task MessagesNeverContainPayloadValues()
    {
        var (validator, schema) = await Order();
        const string secret = "S3CR3T-CUSTOMER-VALUE";
        var payload = $$"""{"id":"{{secret}}","lines":[{"qty":"{{secret}}"}],"{{secret}}":1}""";
        var result = validator.Validate(schema, Samples.Utf8(payload), "secret.json");
        var everything = string.Join("\n", result.Issues.Select(i => $"{i.Message} {i.Location}"));
        Assert.DoesNotContain(secret, everything, StringComparison.Ordinal);
        Assert.Contains(result.Issues, i => i.Location!.Path == "/[redacted]");
        var report = new Reporting.ValidationReport(schema, [result]);
        Assert.DoesNotContain(secret, report.ToJson(), StringComparison.Ordinal);
        Assert.DoesNotContain(secret, report.ToText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnknownPropertyNamesCanBeShownWhenRedactionIsOff()
    {
        var (validator, schema) = await Order(new ValidationOptions { RedactValues = false });
        var result = validator.Validate(schema, Samples.Utf8("""{"id":"SO-001","lines":[{"qty":1}],"extra":1}"""), "x.json");
        Assert.Equal("Property 'extra' is not allowed here.", Assert.Single(result.Issues).Message);
    }

    [Theory]
    [InlineData("{\"id\": \"SO-001\",}", IssueCodes.MalformedPayload)]
    [InlineData("{'id': 'SO-001'}", IssueCodes.MalformedPayload)]
    [InlineData("{\"id\": NaN}", IssueCodes.MalformedPayload)]
    [InlineData("// comment\n{}", IssueCodes.MalformedPayload)]
    [InlineData("{} {}", IssueCodes.MalformedPayload)]
    [InlineData("", IssueCodes.MalformedPayload)]
    [InlineData("{\"id\":\"a\",\"id\":\"b\"}", IssueCodes.UnsupportedPayload)]
    public async Task MalformedOrAmbiguousJsonIsAnErrorNotInvalid(string payload, string code)
    {
        var (validator, schema) = await Order();
        var result = validator.Validate(schema, Samples.Utf8(payload), "broken.json");
        Assert.Equal(ValidationStatus.Error, result.Status);
        Assert.Equal(code, Assert.Single(result.Issues).Code);
        Assert.DoesNotContain("SO-001", result.Issues[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InvalidUtf8IsMalformed()
    {
        var (validator, schema) = await Order();
        var result = validator.Validate(schema, [0x7B, 0x22, 0xFF, 0x22, 0x3A, 0x31, 0x7D], "latin1.json");
        Assert.Equal(ValidationStatus.Error, result.Status);
        Assert.Equal(IssueCodes.MalformedPayload, result.Issues[0].Code);
    }

    [Fact]
    public async Task ByteOrderMarkIsAccepted()
    {
        var (validator, schema) = await Order();
        byte[] payload = [0xEF, 0xBB, 0xBF, .. Samples.Utf8("""{"id":"SO-001","lines":[{"qty":1}]}""")];
        Assert.Equal(ValidationStatus.Valid, validator.Validate(schema, payload, "bom.json").Status);
    }

    [Fact]
    public async Task DeepNestingIsRefusedBeforeValidation()
    {
        var (validator, schema) = await Order(new ValidationOptions { MaxDepth = 10 });
        var payload = Samples.Nested(11, "[", "]", "1");
        var result = validator.Validate(schema, Samples.Utf8(payload), "deep.json");
        Assert.Equal(ValidationStatus.Error, result.Status);
        Assert.Equal(IssueCodes.PayloadTooDeep, result.Issues[0].Code);
        Assert.Equal(1, result.Issues[0].Location!.Line);
        Assert.Equal(ValidationStatus.Invalid, validator.Validate(schema, Samples.Utf8(Samples.Nested(10, "[", "]", "1")), "ok-depth.json").Status);
    }

    [Fact]
    public async Task OversizedPayloadIsNotParsed()
    {
        var (validator, schema) = await Order(new ValidationOptions { MaxPayloadBytes = 64 });
        var big = Samples.Utf8("{\"id\":\"" + new string('x', 100) + "\"}");
        var fromBytes = validator.Validate(schema, big, "big.json");
        Assert.Equal(IssueCodes.PayloadTooLarge, Assert.Single(fromBytes.Issues).Code);
        using var stream = new MemoryStream(big);
        Assert.Equal(IssueCodes.PayloadTooLarge, validator.Validate(schema, stream, "big.json").Issues[0].Code);
        using var dir = new TempDir();
        var file = dir.WriteBytes("big.json", big);
        Assert.Equal(IssueCodes.PayloadTooLarge, validator.ValidateFile(schema, file).Issues[0].Code);
    }

    [Fact]
    public async Task IssueCountIsCapped()
    {
        var (validator, schema) = await Order(new ValidationOptions { MaxIssues = 3 });
        var lines = string.Join(",", Enumerable.Repeat("{\"qty\":0}", 10));
        var result = validator.Validate(schema, Samples.Utf8($$"""{"id":"SO-001","lines":[{{lines}}]}"""), "many.json");
        Assert.Equal(3, result.Issues.Count);
        Assert.True(result.IssuesTruncated);
    }

    [Fact]
    public async Task NumbersBeyondDecimalRangeAreReportedNotCrashing()
    {
        var (validator, schema) = await Order();
        var result = validator.Validate(schema, Samples.Utf8("""{"id":"SO-001","lines":[{"qty":1e400}]}"""), "huge.json");
        Assert.NotEqual(ValidationStatus.Valid, result.Status);
    }

    [Theory]
    [InlineData("https://json-schema.org/draft/2020-12/schema", "2020-12")]
    [InlineData("https://json-schema.org/draft/2019-09/schema", "2019-09")]
    [InlineData("http://json-schema.org/draft-03/schema#", "draft-03")]
    [InlineData("https://example.test/custom-meta-schema", "unrecognised")]
    public async Task UnsupportedSchemaVersionsAreRefused(string uri, string expected)
    {
        var validator = new PayloadValidator();
        var ex = await Assert.ThrowsAsync<SchemaLoadException>(() =>
            validator.LoadJsonSchemaAsync($$"""{"$schema":"{{uri}}","type":"object"}""", "s.json"));
        Assert.Equal(SchemaErrorCodes.UnsupportedSchema, ex.Code);
        Assert.Contains(expected, ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("unevaluatedProperties")]
    [InlineData("prefixItems")]
    [InlineData("dependentRequired")]
    public async Task NewerKeywordsWithoutSchemaDeclarationAreRefused(string keyword)
    {
        var validator = new PayloadValidator();
        var ex = await Assert.ThrowsAsync<SchemaLoadException>(() =>
            validator.LoadJsonSchemaAsync(NewerKeywordSchema(keyword), "s.json"));
        Assert.Equal(SchemaErrorCodes.UnsupportedSchema, ex.Code);
        Assert.Contains(keyword, ex.Message, StringComparison.Ordinal);
    }

    private static string NewerKeywordSchema(string keyword) =>
        "{\"type\":\"object\",\"properties\":{\"a\":{\"" + keyword + "\":false}}}";

    [Theory]
    [InlineData("http://json-schema.org/draft-04/schema#", "draft-04")]
    [InlineData("http://json-schema.org/draft-06/schema#", "draft-06")]
    public async Task OlderDraftsAreSupported(string uri, string version)
    {
        var validator = new PayloadValidator();
        var schema = await validator.LoadJsonSchemaAsync($$"""{"$schema":"{{uri}}","type":"object","required":["a"]}""", "s.json");
        Assert.Equal(version, schema.Version);
        Assert.Equal(ValidationStatus.Invalid, validator.Validate(schema, Samples.Utf8("{}"), "p.json").Status);
    }

    [Fact]
    public async Task MissingSchemaDeclarationIsReportedAsAssumedDraft07()
    {
        var schema = await new PayloadValidator().LoadJsonSchemaAsync("""{"type":"object"}""", "s.json");
        Assert.Equal("draft-07 (assumed, no $schema)", schema.Version);
    }

    [Theory]
    [InlineData("""{"type":"object","properties":{"a":{"$ref":"https://example.test/a.json"}}}""")]
    [InlineData("""{"type":"object","properties":{"a":{"$ref":"http://169.254.169.254/latest/meta-data"}}}""")]
    [InlineData("""{"$id":"https://example.test/root.json","type":"object"}""")]
    [InlineData("""{"type":"object","properties":{"a":{"$ref":"ftp://example.test/a.json"}}}""")]
    public async Task RemoteReferencesAreNeverFetched(string schemaText)
    {
        var validator = new PayloadValidator();
        var ex = await Assert.ThrowsAsync<SchemaLoadException>(() => validator.LoadJsonSchemaAsync(schemaText, "s.json"));
        Assert.Equal(SchemaErrorCodes.ExternalReference, ex.Code);
    }

    [Fact]
    public async Task LocalReferencesInsideTheSchemaDirectoryAreFollowed()
    {
        using var dir = new TempDir();
        dir.Write("types/money.json", """{"$schema":"http://json-schema.org/draft-07/schema#","type":"number","minimum":0}""");
        var root = dir.Write("root.json", """{"$schema":"http://json-schema.org/draft-07/schema#","type":"object","properties":{"price":{"$ref":"types/money.json"}}}""");
        var validator = new PayloadValidator();
        var schema = await validator.LoadSchemaFileAsync(root);
        Assert.Equal(ValidationStatus.Invalid, validator.Validate(schema, Samples.Utf8("""{"price":-1}"""), "p.json").Status);
        Assert.Equal(ValidationStatus.Valid, validator.Validate(schema, Samples.Utf8("""{"price":1}"""), "p.json").Status);
    }

    [Fact]
    public async Task ReferencesOutsideTheSchemaDirectoryAreRefused()
    {
        using var dir = new TempDir();
        dir.Write("outside.json", """{"type":"string"}""");
        var root = dir.Write("schemas/root.json", """{"type":"object","properties":{"a":{"$ref":"../outside.json"}}}""");
        var ex = await Assert.ThrowsAsync<SchemaLoadException>(() => new PayloadValidator().LoadSchemaFileAsync(root));
        Assert.Equal(SchemaErrorCodes.ExternalReference, ex.Code);
        Assert.Contains("outside the schema's directory", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LocalReferencesCanBeDisabled()
    {
        using var dir = new TempDir();
        dir.Write("child.json", """{"type":"string"}""");
        var root = dir.Write("root.json", """{"type":"object","properties":{"a":{"$ref":"child.json"}}}""");
        var ex = await Assert.ThrowsAsync<SchemaLoadException>(() =>
            new PayloadValidator(new ValidationOptions { AllowLocalSchemaReferences = false }).LoadSchemaFileAsync(root));
        Assert.Equal(SchemaErrorCodes.ExternalReference, ex.Code);
    }

    [Fact]
    public async Task ReferencedFilesAreCheckedLikeTheRoot()
    {
        using var dir = new TempDir();
        dir.Write("child.json", """{"$schema":"https://json-schema.org/draft/2020-12/schema","type":"string"}""");
        var root = dir.Write("root.json", """{"type":"object","properties":{"a":{"$ref":"child.json"}}}""");
        var ex = await Assert.ThrowsAsync<SchemaLoadException>(() => new PayloadValidator().LoadSchemaFileAsync(root));
        Assert.Equal(SchemaErrorCodes.UnsupportedSchema, ex.Code);
    }

    [Fact]
    public async Task TooManyReferencedFilesAreRefused()
    {
        using var dir = new TempDir();
        for (var i = 0; i < 4; i++)
        {
            dir.Write($"c{i}.json", """{"type":"object","properties":{"n":{"$ref":"c""" + (i + 1) + """.json"}}}""");
        }

        dir.Write("c4.json", """{"type":"string"}""");
        var root = dir.Write("root.json", """{"type":"object","properties":{"a":{"$ref":"c0.json"}}}""");
        var ex = await Assert.ThrowsAsync<SchemaLoadException>(() =>
            new PayloadValidator(new ValidationOptions { MaxSchemaFiles = 3 }).LoadSchemaFileAsync(root));
        Assert.Equal(SchemaErrorCodes.SchemaTooLarge, ex.Code);
    }

    [Theory]
    [InlineData("[1,2]", SchemaErrorCodes.InvalidSchema)]
    [InlineData("{\"type\": ", SchemaErrorCodes.InvalidSchema)]
    [InlineData("{\"$schema\": 5}", SchemaErrorCodes.UnsupportedSchema)]
    public async Task BrokenSchemasAreReported(string schemaText, string code)
    {
        var ex = await Assert.ThrowsAsync<SchemaLoadException>(() => new PayloadValidator().LoadJsonSchemaAsync(schemaText, "s.json"));
        Assert.Equal(code, ex.Code);
    }

    [Fact]
    public async Task OversizedSchemaIsRefused()
    {
        using var dir = new TempDir();
        var root = dir.Write("big.json", "{\"description\":\"" + new string('x', 200) + "\"}");
        var ex = await Assert.ThrowsAsync<SchemaLoadException>(() =>
            new PayloadValidator(new ValidationOptions { MaxSchemaBytes = 100 }).LoadSchemaFileAsync(root));
        Assert.Equal(SchemaErrorCodes.SchemaTooLarge, ex.Code);
    }
}
