# PowerScripts configuration fuzz targets

This dependency-free .NET 10 library exposes two libfuzzer-dotnet targets:

- CliActionFuzzer.FuzzAction parses an action.json input and validates it against a representative standard file-query descriptor.
- CliActionFuzzer.FuzzTemplateConfiguration parses the configured-template JSON request.

Both entry points accept ReadOnlySpan<byte>, decode the supplied bytes as UTF-8, and cap an iteration at 512 KiB. The action parser limits input to 256 KiB and the template parser to 16,384 UTF-16 code units. The targets call the production parsers and do not create packages, modify trust, read arbitrary files, or launch any process. Only expected JsonException and InvalidDataException rejection results are caught; unexpected exceptions remain visible to the fuzzing engine.

Seeds/Actions and Seeds/Templates contain valid and malformed starting inputs. PowerScripts.Core.Tests/CliActionFuzzTests.cs reuses this actual assembly for deterministic corpus, truncation, mutation, invalid UTF-8, depth, and size smoke coverage. These unit tests are a bounded regression check, not a coverage-guided fuzzing campaign.

The project targets .NET 10, matching PowerScripts.Core rather than the repository's shared .NET 11 fuzz settings. Only the Core.Tests smoke tests run automatically. Both coverage-guided campaigns are skipped in OneFuzzConfig.json until the owning pipeline verifies the runtime, artifact ingestion, and work-item configuration.

The assembly and seeds are emitted under x64/Debug/tests/PowerScripts.FuzzTests/net10.0 for an x64 Debug build. See doc/devdocs/tools/fuzzingtesting.md for the repository's instrumentation and cloud workflow. No coverage-guided local or cloud run is implied by adding these targets.
