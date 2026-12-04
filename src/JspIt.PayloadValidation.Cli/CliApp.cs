using System.Globalization;
using System.Reflection;
using JspIt.PayloadValidation.Reporting;

namespace JspIt.PayloadValidation.Cli;

/// <summary>The command-line interface. Exit codes: 0 all valid, 1 invalid or unvalidated payloads, 2 usage or schema error.</summary>
internal static class CliApp
{
    public const int ExitValid = 0;
    public const int ExitInvalid = 1;
    public const int ExitUsage = 2;

    private const string Usage = """
        Usage:
          payload-validator validate --schema <schema.json|schema.xsd> [options] <payload>...
          payload-validator --version

        Validates JSON payloads against JSON Schema (draft-04, -06, -07) and XML payloads against
        XML Schema 1.0. Payloads are read locally and never sent anywhere; payload values are
        redacted from messages by default.

        Options:
          --schema <file>        Schema file (.json for JSON Schema, .xsd for XML Schema).
          --schema-format <f>    json or xml, when the extension does not tell.
          --format <f>           text (default) or json (versioned report).
          --output <file>        Write the report to a file instead of standard output.
          --max-bytes <n>        Largest payload in bytes (default 10485760).
          --max-depth <n>        Deepest nesting of payloads (default 64).
          --max-issues <n>       Most issues listed per payload (default 100).
          --no-local-refs        Do not follow references to other local schema files.
          --show-values          Do not redact payload values from messages (for local debugging only).

        Exit codes: 0 all payloads valid, 1 a payload is invalid or could not be validated,
        2 usage error or unusable schema.
        """;

    public static async Task<int> RunAsync(string[] args, TextWriter stdout, TextWriter stderr)
    {
        ParsedArguments parsed;
        try
        {
            parsed = ParsedArguments.Parse(args);
        }
        catch (FormatException ex)
        {
            await stderr.WriteLineAsync("error: " + ex.Message).ConfigureAwait(false);
            await stderr.WriteLineAsync("Run 'payload-validator --help' for usage.").ConfigureAwait(false);
            return ExitUsage;
        }

        if (parsed.Help)
        {
            await stdout.WriteLineAsync(Usage).ConfigureAwait(false);
            return ExitValid;
        }

        if (parsed.Version)
        {
            await stdout.WriteLineAsync(Version()).ConfigureAwait(false);
            return ExitValid;
        }

        if (parsed.Output is { } output && IsSameFile(output, [parsed.Schema!, .. parsed.Payloads]))
        {
            await stderr.WriteLineAsync("error: --output must not overwrite the schema or a payload.").ConfigureAwait(false);
            return ExitUsage;
        }

        var validator = new PayloadValidator(parsed.Options);
        PayloadSchema schema;
        try
        {
            schema = await validator.LoadSchemaFileAsync(parsed.Schema!, parsed.SchemaFormat).ConfigureAwait(false);
        }
        catch (SchemaLoadException ex)
        {
            await stderr.WriteLineAsync($"error: {ex.Code}: {ReportSafe(ex.Message)}").ConfigureAwait(false);
            return ExitUsage;
        }
        catch (FileNotFoundException)
        {
            await stderr.WriteLineAsync($"error: schema file not found: {ReportSafe(parsed.Schema!)}").ConfigureAwait(false);
            return ExitUsage;
        }

        var results = parsed.Payloads.Select(path => validator.ValidateFile(schema, path, path)).ToList();
        var report = new ValidationReport(schema, results);
        var text = parsed.Json ? report.ToJson() : report.ToText();
        if (parsed.Output is null)
        {
            await stdout.WriteAsync(text).ConfigureAwait(false);
        }
        else
        {
            try
            {
                await File.WriteAllTextAsync(parsed.Output, text).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                await stderr.WriteLineAsync("error: cannot write the report file.").ConfigureAwait(false);
                return ExitUsage;
            }
        }

        return results.All(r => r.Status == ValidationStatus.Valid) ? ExitValid : ExitInvalid;
    }

    private static string ReportSafe(string text) => ValidationReport.EscapeControlCharacters(text);

    private static bool IsSameFile(string output, IEnumerable<string> inputs)
    {
        var full = Path.GetFullPath(output);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return inputs.Any(i => string.Equals(Path.GetFullPath(i), full, comparison));
    }

    private static string Version() =>
        "payload-validator " + (typeof(CliApp).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0");

    private sealed class ParsedArguments
    {
        public bool Help { get; private set; }

        public bool Version { get; private set; }

        public string? Schema { get; private set; }

        public PayloadFormat? SchemaFormat { get; private set; }

        public bool Json { get; private set; }

        public string? Output { get; private set; }

        public List<string> Payloads { get; } = [];

        public ValidationOptions Options { get; private set; } = new();

        public static ParsedArguments Parse(string[] args)
        {
            var parsed = new ParsedArguments();
            if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
            {
                parsed.Help = true;
                return parsed;
            }

            if (args[0] is "--version")
            {
                parsed.Version = true;
                return parsed;
            }

            if (args[0] != "validate")
            {
                throw new FormatException($"unknown command '{ValidationReport.EscapeControlCharacters(args[0])}'");
            }

            var options = new ValidationOptions();
            for (var i = 1; i < args.Length; i++)
            {
                var arg = args[i];
                string Next() => i + 1 < args.Length ? args[++i] : throw new FormatException($"{arg} needs a value");
                switch (arg)
                {
                    case "--schema":
                        parsed.Schema = Next();
                        break;
                    case "--schema-format":
                        parsed.SchemaFormat = Next() switch
                        {
                            "json" => PayloadFormat.Json,
                            "xml" => PayloadFormat.Xml,
                            _ => throw new FormatException("--schema-format must be json or xml"),
                        };
                        break;
                    case "--format":
                        parsed.Json = Next() switch
                        {
                            "json" => true,
                            "text" => false,
                            _ => throw new FormatException("--format must be text or json"),
                        };
                        break;
                    case "--output":
                        parsed.Output = Next();
                        break;
                    case "--max-bytes":
                        options = options with { MaxPayloadBytes = Positive(Next(), arg) };
                        break;
                    case "--max-depth":
                        options = options with { MaxDepth = (int)Math.Min(Positive(Next(), arg), 10_000) };
                        break;
                    case "--max-issues":
                        options = options with { MaxIssues = (int)Math.Min(Positive(Next(), arg), 100_000) };
                        break;
                    case "--no-local-refs":
                        options = options with { AllowLocalSchemaReferences = false };
                        break;
                    case "--show-values":
                        options = options with { RedactValues = false };
                        break;
                    case "-h" or "--help":
                        parsed.Help = true;
                        return parsed;
                    case "--":
                        parsed.Payloads.AddRange(args[(i + 1)..]);
                        i = args.Length;
                        break;
                    default:
                        if (arg.StartsWith('-'))
                        {
                            throw new FormatException($"unknown option '{ValidationReport.EscapeControlCharacters(arg)}'");
                        }

                        parsed.Payloads.Add(arg);
                        break;
                }
            }

            if (parsed.Schema is null)
            {
                throw new FormatException("--schema is required");
            }

            if (parsed.Payloads.Count == 0)
            {
                throw new FormatException("give at least one payload file");
            }

            parsed.Options = options;
            return parsed;
        }

        private static long Positive(string value, string name) =>
            long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0
                ? number
                : throw new FormatException($"{name} must be a positive integer");
    }
}
