using System.Xml.Schema;

namespace JspIt.PayloadValidation;

/// <summary>A loaded, checked schema. Create one with <see cref="PayloadValidator"/>.</summary>
public abstract class PayloadSchema
{
    private protected PayloadSchema(PayloadFormat format, string label, string version)
    {
        Format = format;
        Label = label;
        Version = version;
    }

    /// <summary>The payload format this schema validates.</summary>
    public PayloadFormat Format { get; }

    /// <summary>The caller-supplied name of the schema, used in results and reports.</summary>
    public string Label { get; }

    /// <summary>The schema language version, for example <c>draft-07</c> or <c>xsd-1.0</c>.</summary>
    public string Version { get; }
}

/// <summary>A JSON Schema (draft 4, 6 or 7).</summary>
internal sealed class JsonPayloadSchema : PayloadSchema
{
    public JsonPayloadSchema(NJsonSchema.JsonSchema schema, string label, string version)
        : base(PayloadFormat.Json, label, version)
    {
        Schema = schema;
    }

    public NJsonSchema.JsonSchema Schema { get; }
}

/// <summary>A compiled XML Schema 1.0 set.</summary>
internal sealed class XmlPayloadSchema : PayloadSchema
{
    public XmlPayloadSchema(XmlSchemaSet schemas, string label)
        : base(PayloadFormat.Xml, label, "xsd-1.0")
    {
        Schemas = schemas;
    }

    public XmlSchemaSet Schemas { get; }

    /// <summary>Target namespaces of the set; used to tell schema names from payload values in messages.</summary>
    public IReadOnlyCollection<string> Namespaces =>
        [.. Schemas.Schemas().Cast<XmlSchema>().Select(s => s.TargetNamespace ?? string.Empty).Where(n => n.Length > 0).Distinct()];
}
