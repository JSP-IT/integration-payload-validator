namespace JspIt.PayloadValidation.Tests;

public sealed class XmlValidationTests
{
    private static (PayloadValidator Validator, PayloadSchema Schema) Invoice(ValidationOptions? options = null)
    {
        var validator = new PayloadValidator(options);
        return (validator, validator.LoadXmlSchema(Samples.InvoiceXsd, "invoice.xsd"));
    }

    [Fact]
    public void ValidPayload()
    {
        var (validator, schema) = Invoice();
        var result = validator.Validate(schema, Samples.Utf8("""<invoice xmlns="urn:test"><number>A1</number><amount>10.50</amount></invoice>"""), "ok.xml");
        Assert.Equal(ValidationStatus.Valid, result.Status);
        Assert.Equal("xsd-1.0", schema.Version);
    }

    [Fact]
    public void ViolationsHaveLineColumnAndElementPath()
    {
        var (validator, schema) = Invoice();
        var payload = "<invoice xmlns=\"urn:test\">\n  <number>A1</number>\n  <amount>ten</amount>\n</invoice>";
        var result = validator.Validate(schema, Samples.Utf8(payload), "bad.xml");
        Assert.Equal(ValidationStatus.Invalid, result.Status);
        var issue = Assert.Single(result.Issues);
        Assert.Equal(IssueCodes.SchemaViolation, issue.Code);
        Assert.Equal(3, issue.Location!.Line);
        Assert.Equal("/invoice/amount", issue.Location.Path);
    }

    [Fact]
    public void ValuesAreRedactedButNamesAndTypesKept()
    {
        var (validator, schema) = Invoice();
        const string secret = "CUSTOMER-SECRET-4711";
        var payload = $"<invoice xmlns=\"urn:test\"><number>A1</number><amount>{secret}</amount></invoice>";
        var issue = Assert.Single(validator.Validate(schema, Samples.Utf8(payload), "secret.xml").Issues);
        Assert.DoesNotContain(secret, issue.Message, StringComparison.Ordinal);
        Assert.Contains("'[redacted]'", issue.Message, StringComparison.Ordinal);
        Assert.Contains("amount", issue.Message, StringComparison.Ordinal);
        Assert.Contains("http://www.w3.org/2001/XMLSchema:decimal", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ValuesCanBeShownWhenRedactionIsOff()
    {
        var (validator, schema) = Invoice(new ValidationOptions { RedactValues = false });
        var payload = "<invoice xmlns=\"urn:test\"><number>A1</number><amount>visible</amount></invoice>";
        Assert.Contains("visible", Assert.Single(validator.Validate(schema, Samples.Utf8(payload), "x.xml").Issues).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void UnknownElementNamesStayReadable()
    {
        var (validator, schema) = Invoice();
        var payload = "<invoice xmlns=\"urn:test\"><number>A1</number><bogus>1</bogus></invoice>";
        var issue = Assert.Single(validator.Validate(schema, Samples.Utf8(payload), "x.xml").Issues);
        Assert.Contains("bogus", issue.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""<?xml version="1.0"?><!DOCTYPE invoice [<!ENTITY xxe SYSTEM "file:///etc/passwd">]><invoice xmlns="urn:test"><number>&xxe;</number><amount>1</amount></invoice>""")]
    [InlineData("""<?xml version="1.0"?><!DOCTYPE lolz [<!ENTITY lol "lol"><!ENTITY lol2 "&lol;&lol;&lol;&lol;&lol;">]><invoice xmlns="urn:test"><number>&lol2;</number><amount>1</amount></invoice>""")]
    [InlineData("""<?xml version="1.0"?><!DOCTYPE invoice SYSTEM "http://169.254.169.254/x.dtd"><invoice xmlns="urn:test"/>""")]
    public void DtdsAndExternalEntitiesAreRefused(string payload)
    {
        var (validator, schema) = Invoice();
        var result = validator.Validate(schema, Samples.Utf8(payload), "attack.xml");
        Assert.Equal(ValidationStatus.Error, result.Status);
        Assert.Equal(IssueCodes.UnsupportedPayload, Assert.Single(result.Issues).Code);
        Assert.DoesNotContain("passwd", result.Issues[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void SchemaLocationHintsInPayloadsAreIgnored()
    {
        var (validator, schema) = Invoice();
        var payload = """
            <invoice xmlns="urn:test" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
                     xsi:schemaLocation="urn:other http://127.0.0.1:9/evil.xsd">
              <number>A1</number><amount>1</amount>
            </invoice>
            """;
        Assert.Equal(ValidationStatus.Valid, validator.Validate(schema, Samples.Utf8(payload), "hint.xml").Status);
    }

    [Theory]
    [InlineData("<invoice xmlns=\"urn:test\"><number>A1</number>")]
    [InlineData("<invoice xmlns=\"urn:test\"><number>A1</amount></invoice>")]
    [InlineData("not xml")]
    [InlineData("")]
    public void MalformedXmlIsAnError(string payload)
    {
        var (validator, schema) = Invoice();
        var result = validator.Validate(schema, Samples.Utf8(payload), "broken.xml");
        Assert.Equal(ValidationStatus.Error, result.Status);
        Assert.Equal(IssueCodes.MalformedPayload, Assert.Single(result.Issues).Code);
    }

    [Fact]
    public void DeepNestingIsRefused()
    {
        var (validator, schema) = Invoice(new ValidationOptions { MaxDepth = 8 });
        var payload = "<invoice xmlns=\"urn:test\">" + Samples.Nested(10, "<x>", "</x>", "1") + "</invoice>";
        var result = validator.Validate(schema, Samples.Utf8(payload), "deep.xml");
        Assert.Equal(ValidationStatus.Error, result.Status);
        Assert.Equal(IssueCodes.PayloadTooDeep, result.Issues[0].Code);
    }

    [Fact]
    public void OversizedPayloadIsNotParsed()
    {
        var (validator, schema) = Invoice(new ValidationOptions { MaxPayloadBytes = 50 });
        var payload = "<invoice xmlns=\"urn:test\"><number>" + new string('x', 100) + "</number></invoice>";
        Assert.Equal(IssueCodes.PayloadTooLarge, Assert.Single(validator.Validate(schema, Samples.Utf8(payload), "big.xml").Issues).Code);
    }

    [Fact]
    public async Task LocalIncludeIsFollowedInsideTheSchemaDirectory()
    {
        using var dir = new TempDir();
        dir.Write("types/common.xsd", """
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="urn:test" xmlns="urn:test">
              <xs:simpleType name="Code"><xs:restriction base="xs:string"><xs:length value="3"/></xs:restriction></xs:simpleType>
            </xs:schema>
            """);
        var root = dir.Write("main.xsd", """
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="urn:test" xmlns="urn:test" elementFormDefault="qualified">
              <xs:include schemaLocation="types/common.xsd"/>
              <xs:element name="code" type="Code"/>
            </xs:schema>
            """);
        var validator = new PayloadValidator();
        var schema = await validator.LoadSchemaFileAsync(root);
        Assert.Equal(ValidationStatus.Valid, validator.Validate(schema, Samples.Utf8("<code xmlns=\"urn:test\">ABC</code>"), "a.xml").Status);
        Assert.Equal(ValidationStatus.Invalid, validator.Validate(schema, Samples.Utf8("<code xmlns=\"urn:test\">ABCD</code>"), "b.xml").Status);
    }

    [Theory]
    [InlineData("""<xs:include schemaLocation="http://127.0.0.1:9/evil.xsd"/>""")]
    [InlineData("""<xs:import namespace="urn:other" schemaLocation="https://example.test/other.xsd"/>""")]
    [InlineData("""<xs:include schemaLocation="../outside.xsd"/>""")]
    public async Task RemoteOrEscapingIncludesAreRefused(string include)
    {
        using var dir = new TempDir();
        dir.Write("outside.xsd", """<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="urn:test"/>""");
        var root = dir.Write("schemas/main.xsd", $$"""
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="urn:test" xmlns="urn:test">
              {{include}}
              <xs:element name="a" type="xs:string"/>
            </xs:schema>
            """);
        var ex = await Assert.ThrowsAsync<SchemaLoadException>(() => new PayloadValidator().LoadSchemaFileAsync(root));
        Assert.Equal(SchemaErrorCodes.ExternalReference, ex.Code);
    }

    [Fact]
    public void Xsd11IsUnsupported()
    {
        const string xsd = """
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" xmlns:vc="http://www.w3.org/2007/XMLSchema-versioning" vc:minVersion="1.1">
              <xs:element name="a"><xs:complexType><xs:sequence/><xs:assert test="true()"/></xs:complexType></xs:element>
            </xs:schema>
            """;
        var ex = Assert.Throws<SchemaLoadException>(() => new PayloadValidator().LoadXmlSchema(xsd, "s.xsd"));
        Assert.Equal(SchemaErrorCodes.UnsupportedSchema, ex.Code);
    }

    [Fact]
    public void SchemaWithDtdIsRefused()
    {
        const string xsd = """<?xml version="1.0"?><!DOCTYPE xs:schema [<!ENTITY e "x">]><xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"/>""";
        var ex = Assert.Throws<SchemaLoadException>(() => new PayloadValidator().LoadXmlSchema(xsd, "s.xsd"));
        Assert.Equal(SchemaErrorCodes.UnsupportedSchema, ex.Code);
    }

    [Theory]
    [InlineData("<xs:schema xmlns:xs=\"http://www.w3.org/2001/XMLSchema\"><xs:element name=\"a\" type=\"missingType\"/></xs:schema>")]
    [InlineData("<not-a-schema/>")]
    [InlineData("<xs:schema xmlns:xs=\"http://www.w3.org/2001/XMLSchema\">")]
    public void BrokenSchemasAreReported(string xsd)
    {
        var ex = Assert.Throws<SchemaLoadException>(() => new PayloadValidator().LoadXmlSchema(xsd, "s.xsd"));
        Assert.Equal(SchemaErrorCodes.InvalidSchema, ex.Code);
    }

    [Fact]
    public void RedactorKeepsNamesAndSchemaTypesOnly()
    {
        var names = new HashSet<string>(StringComparer.Ordinal) { "amount", "urn:test:amount" };
        var message = "The 'urn:test:amount' element is invalid - The value 'abc' is invalid according to its datatype 'urn:test:Money' - The string 'abc' is not a valid Decimal value.";
        var redacted = Xml.XmlPayloadCheck.Redact(message, names, ["urn:test"]);
        Assert.Equal("The 'urn:test:amount' element is invalid - The value '[redacted]' is invalid according to its datatype 'urn:test:Money' - The string '[redacted]' is not a valid Decimal value.", redacted);
    }
}
