using JspIt.PayloadValidation.Cli;

// Bound every regular expression without an explicit timeout, including JSON Schema "pattern" and
// XSD pattern facets, so a catastrophic pattern cannot hang the tool. Must run before any Regex is used.
AppDomain.CurrentDomain.SetData("REGEX_DEFAULT_MATCH_TIMEOUT", TimeSpan.FromSeconds(2));

return await CliApp.RunAsync(args, Console.Out, Console.Error).ConfigureAwait(false);
