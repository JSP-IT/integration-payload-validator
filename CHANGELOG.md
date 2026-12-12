# Changelog

All notable changes to this project are documented here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the project uses [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Added

- Dependabot configuration: weekly NuGet package updates and monthly GitHub Actions updates.

## [0.1.0] - 2026-12-04

Initial MVP.

### Added

- `JspIt.PayloadValidation` library: `PayloadValidator` with JSON Schema (draft-04, -06, -07) and XML Schema 1.0 validation, unified `ValidationResult` / `ValidationIssue` / `SourceLocation` results, and stable issue and schema error codes.
- Source locations: line, column and JSON Pointer for JSON; line, column and element path for XML.
- Configurable limits: payload and schema size, nesting depth, issue count and number of schema files.
- Restricted schema resolution: no remote references; local references only inside the schema's directory tree, and they can be disabled.
- XML hardening: DTDs prohibited, no external entities, `xsi:schemaLocation` ignored.
- Strict JSON pre-check: RFC 8259 well-formedness, duplicate property names, depth.
- Value redaction in messages, on by default.
- `validation-timeout` results when a schema pattern exceeds the regex timeout; the command-line tool sets a 2-second default.
- Terminal report and versioned JSON report (`reportVersion` 1.0).
- `payload-validator` command-line tool (`JspIt.PayloadValidator.Tool`), with exit codes 0, 1 and 2.
- Synthetic JSON and XML integration examples, a runnable library sample, unit and integration tests, and CI on Linux, Windows and macOS.

[Unreleased]: https://github.com/JSP-IT/integration-payload-validator/compare/v0.1.0...HEAD
[0.1.0]: https://github.com/JSP-IT/integration-payload-validator/releases/tag/v0.1.0
