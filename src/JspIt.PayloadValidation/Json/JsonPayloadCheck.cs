using System.Globalization;
using System.Text;
using JspIt.PayloadValidation.Internal;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NJsonSchema.Validation;

namespace JspIt.PayloadValidation.Json;

/// <summary>Validates one JSON payload. Messages are built from error kinds, never from payload values.</summary>
internal static class JsonPayloadCheck
{
    public const string Redacted = "[redacted]";

    public static (ValidationStatus Status, List<ValidationIssue> Issues, bool Truncated) Validate(
        JsonPayloadSchema schema, byte[] utf8, ValidationOptions options)
    {
        var problem = StrictJsonCheck.Check(utf8, options.MaxDepth);
        if (problem is not null)
        {
            return (ValidationStatus.Error, [problem], false);
        }

        var text = InputReader.DecodeUtf8(utf8);
        if (text is null)
        {
            return (ValidationStatus.Error, [new ValidationIssue(IssueCodes.MalformedPayload, "The payload is not valid UTF-8.", null)], false);
        }

        JToken token;
        try
        {
            using var reader = new JsonTextReader(new StringReader(text))
            {
                DateParseHandling = DateParseHandling.None,
                FloatParseHandling = FloatParseHandling.Decimal,
                MaxDepth = options.MaxDepth + 1,
            };
            token = JToken.ReadFrom(reader, new JsonLoadSettings { LineInfoHandling = LineInfoHandling.Load });
        }
        catch (JsonReaderException ex)
        {
            // Well-formed per RFC 8259 but outside what the schema library can represent (for example a
            // number beyond decimal range). Report the position only.
            return (ValidationStatus.Error,
                [new ValidationIssue(IssueCodes.UnsupportedPayload, "The payload contains a value the validator cannot represent (for example a number out of range).",
                    new SourceLocation(ex.LineNumber > 0 ? ex.LineNumber : null, ex.LinePosition > 0 ? ex.LinePosition : null, null))],
                false);
        }

        var issues = new List<ValidationIssue>();
        var truncated = false;
        foreach (var error in Flatten(schema.Schema.Validate(token)))
        {
            if (issues.Count >= options.MaxIssues)
            {
                truncated = true;
                break;
            }

            issues.Add(ToIssue(error, options));
        }

        issues.Sort(static (a, b) => Compare(a.Location, b.Location));
        return (issues.Count == 0 ? ValidationStatus.Valid : ValidationStatus.Invalid, issues, truncated);
    }

    private static IEnumerable<ValidationError> Flatten(IEnumerable<ValidationError> errors)
    {
        foreach (var error in errors)
        {
            // Containers (array items, properties) are expanded into their leaf errors. Composition errors
            // (oneOf/anyOf/not) stay as one issue: their children are alternatives, not separate faults.
            if (error is ChildSchemaValidationError child && IsContainer(error.Kind))
            {
                foreach (var leaf in Flatten(child.Errors.Values.SelectMany(e => e)))
                {
                    yield return leaf;
                }
            }
            else
            {
                yield return error;
            }
        }
    }

    private static bool IsContainer(ValidationErrorKind kind) =>
        kind is ValidationErrorKind.ArrayItemNotValid or ValidationErrorKind.AdditionalItemNotValid
            or ValidationErrorKind.AdditionalPropertiesNotValid;

    private static ValidationIssue ToIssue(ValidationError error, ValidationOptions options)
    {
        var fromPayload = error.Kind is ValidationErrorKind.NoAdditionalPropertiesAllowed or ValidationErrorKind.AdditionalPropertiesNotValid;
        var pointer = Pointer(error, redactLast: fromPayload && options.RedactValues);
        var property = error.Property;
        if (fromPayload && options.RedactValues)
        {
            property = Redacted;
        }

        var message = Describe(error.Kind, property);
        var location = new SourceLocation(
            error.HasLineInfo && error.LineNumber > 0 ? error.LineNumber : null,
            error.HasLineInfo && error.LinePosition > 0 ? error.LinePosition : null,
            pointer);
        return new ValidationIssue(IssueCodes.SchemaViolation, message, location);
    }

    /// <summary>JSON Pointer of the failing value, computed from the token's position in the document.</summary>
    private static string Pointer(ValidationError error, bool redactLast)
    {
        var segments = new List<string>();
        for (JToken? current = error.Token; current is not null; current = current.Parent)
        {
            if (current is JProperty property)
            {
                segments.Add(property.Name);
            }
            else if (current.Parent is JArray array)
            {
                segments.Add(array.IndexOf(current).ToString(CultureInfo.InvariantCulture));
            }
        }

        segments.Reverse();
        if (redactLast && segments.Count > 0 && error.Kind == ValidationErrorKind.NoAdditionalPropertiesAllowed)
        {
            segments[^1] = Redacted;
        }

        var builder = new StringBuilder();
        foreach (var segment in segments)
        {
            builder.Append('/').Append(segment.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal));
        }

        return builder.Length == 0 ? "/" : builder.ToString();
    }

    private static string Describe(ValidationErrorKind kind, string? property)
    {
        var name = string.IsNullOrEmpty(property) || property.StartsWith('[') ? null : property;
        return kind switch
        {
            ValidationErrorKind.PropertyRequired => name is null ? "A required property is missing." : $"Required property '{name}' is missing.",
            ValidationErrorKind.NoAdditionalPropertiesAllowed => name is null ? "A property is not allowed here." : $"Property '{name}' is not allowed here.",
            ValidationErrorKind.StringExpected => "A string is expected.",
            ValidationErrorKind.NumberExpected => "A number is expected.",
            ValidationErrorKind.IntegerExpected => "An integer is expected.",
            ValidationErrorKind.BooleanExpected => "A boolean is expected.",
            ValidationErrorKind.ObjectExpected => "An object is expected.",
            ValidationErrorKind.ArrayExpected => "An array is expected.",
            ValidationErrorKind.NullExpected => "Null is expected.",
            ValidationErrorKind.NotInEnumeration => "The value is not one of the allowed values.",
            ValidationErrorKind.PatternMismatch => "The string does not match the required pattern.",
            ValidationErrorKind.StringTooShort => "The string is shorter than allowed.",
            ValidationErrorKind.StringTooLong => "The string is longer than allowed.",
            ValidationErrorKind.NumberTooSmall => "The number is smaller than allowed.",
            ValidationErrorKind.NumberTooBig or ValidationErrorKind.IntegerTooBig => "The number is larger than allowed.",
            ValidationErrorKind.NumberNotMultipleOf or ValidationErrorKind.IntegerNotMultipleOf => "The number is not a multiple of the required value.",
            ValidationErrorKind.TooManyItemsInTuple => "The array has more items than the tuple allows.",
            ValidationErrorKind.NoTypeValidates => "The value matches none of the allowed types.",
            ValidationErrorKind.TooManyItems => "The array has more items than allowed.",
            ValidationErrorKind.TooFewItems => "The array has fewer items than required.",
            ValidationErrorKind.ItemsNotUnique => "The array items are not unique.",
            ValidationErrorKind.TooManyProperties => "The object has more properties than allowed.",
            ValidationErrorKind.TooFewProperties => "The object has fewer properties than required.",
            ValidationErrorKind.NotAllOf => "The value does not satisfy all of the required schemas (allOf).",
            ValidationErrorKind.NotAnyOf => "The value matches none of the allowed schemas (anyOf).",
            ValidationErrorKind.NotOneOf => "The value does not match exactly one of the schemas (oneOf).",
            ValidationErrorKind.ExcludedSchemaValidates => "The value matches a schema it must not match (not).",
            ValidationErrorKind.ArrayItemNotValid => "An array item is not valid.",
            ValidationErrorKind.AdditionalItemNotValid => "An additional array item is not valid.",
            ValidationErrorKind.AdditionalPropertiesNotValid => name is null ? "An additional property is not valid." : $"Additional property '{name}' is not valid.",
            ValidationErrorKind.DateTimeExpected or ValidationErrorKind.DateExpected or ValidationErrorKind.TimeExpected
                or ValidationErrorKind.TimeSpanExpected => "The string is not a valid date or time for its format.",
            ValidationErrorKind.UriExpected => "The string is not a valid URI.",
            ValidationErrorKind.EmailExpected => "The string is not a valid e-mail address.",
            ValidationErrorKind.GuidExpected or ValidationErrorKind.UuidExpected => "The string is not a valid UUID.",
            ValidationErrorKind.IpV4Expected or ValidationErrorKind.IpV6Expected => "The string is not a valid IP address.",
            ValidationErrorKind.HostnameExpected => "The string is not a valid host name.",
            ValidationErrorKind.Base64Expected => "The string is not valid base64.",
            _ => $"The value violates the schema ({kind}).",
        };
    }

    internal static int Compare(SourceLocation? a, SourceLocation? b)
    {
        var line = (a?.Line ?? int.MaxValue).CompareTo(b?.Line ?? int.MaxValue);
        if (line != 0)
        {
            return line;
        }

        var column = (a?.Column ?? int.MaxValue).CompareTo(b?.Column ?? int.MaxValue);
        return column != 0 ? column : string.CompareOrdinal(a?.Path, b?.Path);
    }
}
