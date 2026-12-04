# Dependencies and license review

The project is licensed under **Apache-2.0**. This review covers every package that ships with the library and the tool (runtime dependencies) and every package used only to build or test them. The license of each package was taken from its `.nuspec` license expression at the pinned version (checked on 2026-12-04). Versions are pinned centrally in `Directory.Packages.props`.

## Shipped (runtime) dependencies

| Package | Version | License | Why |
| --- | --- | --- | --- |
| NJsonSchema | 11.6.2 | MIT | JSON Schema loading and validation (draft-04, -06, -07) |
| NJsonSchema.Annotations | 11.6.2 | MIT | Transitive (NJsonSchema) |
| Namotion.Reflection | 3.5.0 | MIT | Transitive (NJsonSchema) |
| Newtonsoft.Json | 13.0.4 | MIT | JSON token model with line information, used by NJsonSchema |

Everything else is part of the .NET 10 shared framework (MIT): `System.Text.Json` (strict well-formedness, depth and duplicate checks; reports) and `System.Xml` (XML Schema 1.0 validation).

## Build and test only (not shipped)

| Package | License |
| --- | --- |
| xunit.v3 (and its xunit.v3.* and Microsoft.Testing.Platform dependencies) | Apache-2.0 / MIT |

## Alternatives considered

| Library | Decision |
| --- | --- |
| JsonSchema.Net 9.x | **Not used.** Current versions are distributed under the "Open Source Maintenance Fee" EULA, which is not an OSI-approved license and can require payment from commercial users. The last MIT-licensed major version is no longer maintained. |
| Corvus.Json (Apache-2.0) | **Not used.** It supports 2019-09 and 2020-12, but validates by generating and compiling C# code from the schema at run time (Roslyn). That is a heavy dependency, and run-time code generation is an avoidable risk for a validator of untrusted input. |
| NJsonSchema (MIT) | **Used.** Maintained (11.6.2 released 2026-11-11), small dependency graph, line information on errors, and an overridable reference resolver, so remote and out-of-tree references can be refused. Its 2019-09/2020-12 support is partial, so those versions are refused instead of being half-checked. |

## Compatibility assessment

- **MIT → Apache-2.0:** compatible. MIT code can be used in an Apache-2.0 project; redistribution requires keeping the MIT copyright and permission notice, which [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md) does. No MIT source is vendored or modified; the packages are consumed as dependencies and carry their own license files.
- **No copyleft** (GPL, LGPL, AGPL, MPL or EPL) packages appear anywhere in the graph.
- **Patents:** Apache-2.0 includes an explicit patent grant from contributors. The MIT dependencies don't include one, which is normal for the .NET ecosystem and acceptable.

## Keeping this current

CI fails on known-vulnerable packages, including transitive ones (`dotnet list package --vulnerable --include-transitive`). When a dependency is added or updated, re-check its license expression and update this file and THIRD-PARTY-NOTICES.md in the same change.
