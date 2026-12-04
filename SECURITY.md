# Security policy

## Reporting a vulnerability

Please **do not open a public issue** for security problems. Report them privately through GitHub's [private vulnerability reporting](https://github.com/JSP-IT/integration-payload-validator/security/advisories/new) for this repository. Include affected versions, a description, and reproduction steps if possible. Use synthetic payloads only; never send real customer data.

We aim to acknowledge reports within 5 business days and will coordinate a fix and disclosure timeline with you.

## Supported versions

| Version | Supported |
| --- | --- |
| 0.1.x | Yes |

## Scope

Issues of particular interest include:
- any network access or remote schema resolution;
- path traversal out of the schema directory;
- XML external entity processing or entity expansion;
- payload values appearing in results, reports or messages while redaction is on;
- unbounded memory or CPU use despite the configured limits.

The design and its stated boundaries are documented in [docs/security.md](docs/security.md).
