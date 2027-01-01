<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 0029. The newest LTS and the newest STS: every package builds for net10.0 and net11.0

- **Status:** Accepted
- **Date:** 2026-12-11
- **Amends:** [0007](0007-container-free-runners.md) §7 (item 2: the libraries target `net10.0` only, whose language is
  C# 14)

## Context

The libraries targeted `net10.0` only, and `global.json` pinned the .NET 10 SDK. [Install](../start/install.md) said a
`net11.0` target would come when a .NET 11 API paid for it. .NET 11 has shipped, and PowerShell 7.7, built on it, the same
day. The project now asks for a build for the latest LTS release and one for the latest STS release, and
for the .NET 11 build to take what .NET 11 does better than .NET 10 where this SDK does that work.

That raises five questions: which releases those are and how long each is supported; how a library ships for two current
frameworks; what the modules, the samples, the probes and the tests target, since PowerShell 7.6 runs on .NET 10 and 7.7 on
.NET 11; which SDK builds it all; and what .NET 11 adds that this SDK should use.

## What the sources say

| Source | What it says | Used in |
| --- | --- | --- |
| [.NET release metadata](https://builds.dotnet.microsoft.com/dotnet/release-metadata/releases-index.json) (`releases-index.json`, `10.0/releases.json`, `11.0/releases.json`) | 11.0: STS, active, latest 11.0.1 with SDK 11.0.101. 10.0: LTS, active, latest 10.0.16 with SDK 10.0.405. Both have the same end-of-support date. 9.0 and 8.0 have reached their end of support | §1, §3 |
| [.NET support policy](https://dotnet.microsoft.com/platform/support/policy/dotnet-core) | LTS releases are supported for three years, STS releases for two ("one year after a subsequent release"). "The quality of all releases is the same. The only difference is the length of support." | §1 |
| [Cross-platform targeting](https://learn.microsoft.com/dotnet/standard/library-guidance/cross-platform-targeting) (Learn, .NET library guidance) | "DO start with including a `net11.0` (STS) or `net10.0` (LTS) target for new libraries." CONSIDER multi-targeting, even with the same source, when the project has package dependencies, since they ship per-framework assets. DO use `TargetFrameworks`. AVOID a different assembly name per framework. DO NOT target platforms no longer supported | §1 |
| [Target frameworks in SDK-style projects](https://learn.microsoft.com/dotnet/standard/frameworks) (Learn) | `net11.0` is a target framework; `NET11_0_OR_GREATER` is defined when building for it and later | §1, §5 |
| [Configure language version](https://learn.microsoft.com/dotnet/csharp/language-reference/configure-language-version) (Learn) and [What's new in C# 15](https://learn.microsoft.com/dotnet/csharp/whats-new/csharp-15) | "Using a C# language version newer than the version associated with your target TFM isn't supported." C# 15 is the default for `net11.0`, C# 14 for `net10.0` | §3 |
| [Breaking change: some Microsoft.Extensions packages included in the shared framework](https://learn.microsoft.com/dotnet/core/compatibility/extensions/11/extensions-in-shared-framework) (Learn, .NET 11) | Nine Microsoft.Extensions libraries (the abstractions of caching, configuration, dependency injection, diagnostics, file providers, hosting and logging, Options and Primitives) are part of the .NET 11 base shared framework. A project multi-targeting `net10.0;net11.0` gets no NU1510; NuGet takes the right asset per framework | §1, §5 |
| [PackageReference in project files](https://learn.microsoft.com/nuget/consume-packages/package-references-in-project-files), PrunePackageReference | A direct reference to a package the framework carries gets `PrivateAssets="all"` and `IncludeAssets="none"` for that framework, so it isn't in that framework's dependency group; the lock file check knows about pruning | §1 |
| [Central Package Management](https://learn.microsoft.com/nuget/consume-packages/central-package-management) (Learn) | Different versions for different target frameworks are `PackageVersion` items with MSBuild conditions; transitive pinning refuses a version below the one a dependency asks for (NU1109) | §2 |
| [global.json](https://learn.microsoft.com/dotnet/core/tools/global-json) (Learn) | With lock files, set `rollForward` to `disable` "so the SDK version and dependency graph stay in lockstep" | §3 |
| [PowerShell support lifecycle](https://learn.microsoft.com/powershell/scripting/install/powershell-support-lifecycle) (Learn) | 7.6 is the LTS release, on .NET 10, and its support ends with .NET 10's; 7.7 is built on .NET 11; "the end-of-support dates follow the .NET Support Policy for the version of .NET that the release of PowerShell was built upon". 7.4 and 7.5 have ended, with .NET 8 and 9 | §2 |
| [PowerShell releases](https://github.com/PowerShell/PowerShell/releases) and the PowerShell packages on nuget.org | v7.7.0 ("Update to .NET SDK 11.0.100"), then v7.7.1 and v7.6.11 on one day. `Microsoft.PowerShell.SDK` and `System.Management.Automation` 7.7.x are built for `net11.0`, 7.6.x for `net10.0` | §2 |
| [Choosing the right PowerShell NuGet package](https://learn.microsoft.com/powershell/scripting/dev-cross-plat/choosing-the-right-nuget-package) (Learn) | A host "can't multi-target PowerShell versions"; tests take `Microsoft.PowerShell.SDK` "with the version set to match the desired PowerShell version". PowerShell Editor Services targets `netcoreapp2.1` for PowerShell 6 and later, "since PowerShell 7's `netcoreapp3.1` runtime is backwards compatible" | §2 |
| Microsoft's packages on nuget.org and [dotnet/extensions](https://github.com/dotnet/extensions/blob/main/Directory.Build.props) | Microsoft.Extensions 11.0.1 (dotnet/runtime) ships `net11.0`, `net10.0`, `net462` and `netstandard2.0`. dotnet/extensions 11.1.0 ships `net11.0` to `net8.0`: its `net10.0` build asks for the runtime's Microsoft.Extensions 10.0.16, its `net11.0` build takes them from the shared framework (`eng/packages/General-net10.props`, `General-net11.props`). OpenTelemetry 1.21.0 ships `net11.0` and `net10.0`. EF Core 11.0.1 ships `net11.0` only | §1, §2 |
| [dotnet/runtime's Directory.Build.props](https://github.com/dotnet/runtime/blob/main/Directory.Build.props) | Its build tools target `NetCoreAppToolCurrent`, the runtime the building SDK brings (`BundledNETCoreAppTargetFramework`) | §2 |
| [actions/setup-dotnet](https://github.com/actions/setup-dotnet) | "In case both `dotnet-version` and `global-json-file` inputs are used, versions from both inputs will be installed." | §4 |
| What's new in [.NET 11](https://learn.microsoft.com/dotnet/core/whats-new/dotnet-11/overview), its [runtime](https://learn.microsoft.com/dotnet/core/whats-new/dotnet-11/runtime) and [libraries](https://learn.microsoft.com/dotnet/core/whats-new/dotnet-11/libraries), [ASP.NET Core 11](https://learn.microsoft.com/aspnet/core/release-notes/aspnetcore-11), [C# 15](https://learn.microsoft.com/dotnet/csharp/whats-new/csharp-15) and [PowerShell 7.7](https://learn.microsoft.com/powershell/scripting/whats-new/what-s-new-in-powershell-77) (Learn) | The additions compared in §5 | §5 |

Measured on this repository, macOS arm64, SDK 11.0.101 with runtimes 10.0.16 and 11.0.1:

- The .NET 10 SDK (10.0.403) refuses a `net11.0` target: NETSDK1045, "The current .NET SDK does not support targeting
  .NET 11.0".
- At the libraries' floors, both suites pass on both targets: `Zabbix.Tests` 4,822 passed and 279 skipped on each before this
  record's tests, 4,832 and 279 with them; the module suite 2,424 on each, hosting PowerShell 7.6.8 on `net10.0` and 7.7.0 on
  `net11.0`, with its process tests on pwsh 7.6.9 and 7.7.0.
- On `net11.0` a package's direct references to the nine libraries stay in its lock file with no assets, and its `net11.0`
  dependency group leaves them out.
- OpenTelemetry 1.21.0's `net10.0` build asks for System.Diagnostics.DiagnosticSource 11.0.0.0. PowerShell 7.6 loads the
  runtime's 10.0.0.0 before any module, so with it the modules failed every command that touches their telemetry, 15
  process tests, with "Could not load file or assembly 'System.Diagnostics.DiagnosticSource, Version=11.0.0.0'". 1.20.0's
  asks for 10.0.0.0, and no assembly in the module folders then refers to a framework assembly above 10.0.
- The first `net11.0` build of the unchanged tree reported what .NET 11's new members trip: CA1307 at the `char` overloads
  of `StartsWith`, `EndsWith`, `IndexOf` and `LastIndexOf`, which gained a `StringComparison` parameter; CA2263 at
  `JsonSerializerOptions.GetTypeInfo(Type)`, which gained a generic twin; CA1724 at `ZabbixItemKeys.Memory`, against the
  `Microsoft.Extensions.Caching.Memory` namespace the shared framework now carries; SYSLIB0066 at `IStartupValidator`, now
  obsolete; and CS0419 and CS1574 at two `cref`s a new overload made ambiguous.
- With the analyzer catalogue at 11.0 (`AnalysisLevel` `11.0-all`), the .NET 11 SDK adds two rules that fire here, both
  only in the tests: CA2026, `JsonElement.Parse` for `JsonDocument.Parse(…).RootElement` (22 sites), and CA2027, a
  `Task.WhenAny` with a `Task.Delay` that leaves its timer running (1 site). The packages, the modules, the samples and the
  tools raise nothing new.

## Decision

### 1. Every package builds for net10.0 and net11.0

The ten packages under `src/` build for `net10.0` and `net11.0` (`TargetFrameworks`), the newest LTS and the newest STS
release, whose support ends on the same day. One assembly name, one source and one public API on both: one pair of
`PublicAPI` files holds both builds, and package validation's compatible-frameworks check compares them. A .NET 11 API is
used under `#if NET11_0_OR_GREATER` only where it does the same work better (§5).

- The libraries' dependency floors don't move. On `net11.0` the nine Microsoft.Extensions libraries come from the shared
  framework whatever the floor, and NuGet leaves them out of that build's dependency group, so an application on .NET 11
  restores them from no package. Both suites pass on `net11.0` at the floors.
- The rule follows the releases: when a new release ships, its target replaces the one of its kind. .NET 12, an LTS
  release, makes the build `net11.0` and `net12.0`. A dropped target breaks an application on that runtime, so the release
  that drops one is a major version, and the record of that move names the date.
- Build-time settings name the targets once, in `Directory.Build.props`: `ZabbixLtsTargetFramework`,
  `ZabbixStsTargetFramework` and `ZabbixTargetFrameworks`. Each project names its own framework, since a `TargetFramework`
  set for every project turns a `TargetFrameworks` below it into a single-target build.
- A package with a configuration schema packs `ConfigurationSchema.json` and a `buildTransitive/<tfm>/<PackageId>.targets`
  for each target. The pack reads those files in a multi-targeted project's outer build, where only `TargetFrameworks` is
  set and there are no default items to update, so the build names them there.
- Package validation compares the two builds' attributes, as it compared a release's (`ApiCompatEnableRuleAttributesMustMatch`),
  except `AsyncStateMachineAttribute`, which names the compiler's state machine and which the `net11.0` build, compiled for
  runtime async (§5), no longer has (`ApiCompatExcludedAttributes.txt`).

### 2. What else targets what

| Project | Targets | Why |
| --- | --- | --- |
| The modules (`Zabbix.PowerShell*`) | `net10.0` | PowerShell 7.6 runs on .NET 10 and 7.7 on .NET 11, and an assembly built for the lower runtime loads in both, as Learn's PowerShell guidance relies on. A `net11.0` module wouldn't load in 7.6, the LTS, and one folder per runtime would need a loader PowerShell doesn't have. Measured: the module suite passes in process on PowerShell 7.6.8 and 7.7.0, and in fresh pwsh 7.6.9 and 7.7.0 processes |
| The modules' shipped dependencies | The newest release of the .NET 10 line for what ships with .NET; the newest release otherwise | The modules are built for .NET 10, which PowerShell 7.6 runs and whose own assemblies are that line (7.6.11 carries the runtime's 10.0.16). So: the runtime's Microsoft.Extensions, System.Threading.RateLimiting and the ASP.NET Core runtime packs 10.0.16; dotnet/extensions 11.1.0, whose `net10.0` build asks for exactly 10.0.16, as its 10.10.0 asked for 10.0.12; Polly 8.9.1, Polly.RateLimiting with it, BouncyCastle 2.7.0; OpenTelemetry 1.20.0, the newest whose `net10.0` build binds .NET 10's DiagnosticSource (measured above). `System.Management.Automation` stays at the floor the modules compile against, 7.6.8 |
| The samples | `net10.0` | An application targets one runtime. The public API is the same on both, so a sample compiles unchanged for .NET 11; the suites run the packages' `net11.0` builds. `samples/Directory.Build.props` sets `RollForward` to `Major`, so a clone, whose SDK brings the .NET 11 runtimes alone, runs a sample without installing .NET 10; no sample's project file has the setting, so a copied sample doesn't take it |
| The test projects | `net10.0` and `net11.0` | Each target's run tests that target's build of every package. The module suite hosts, on each, the PowerShell built on that runtime, as Learn asks of a test of a module: 7.6.8 on `net10.0` and 7.7.0 on `net11.0`, set per target framework in its `Directory.Packages.props` (transitive pinning would otherwise refuse 7.7, NU1109). PowerShell 7.7.0 brings WinHttpHandler 11.0.0, which GHSA-8965-ccpx-x224 covers, so that target pins 11.0.1, as `net10.0` pins 10.0.16 |
| The AOT probe | `net10.0` and `net11.0` | The two builds of a package are two assemblies, and each composes under Native AOT on its own: CI publishes and runs the probe once per target. Measured: both publish under `-warnaserror` and run (osx-arm64: 81,032,048 bytes for `net10.0`, 78,365,216 for `net11.0`) |
| The package smoke | `net10.0` and `net11.0` | A consumer of either runtime restores, builds against and runs the packed packages |
| The analyzers probe | `net10.0` | It proves each rule fires; every package's `net11.0` build runs the same analyzers |
| `Zabbix.PowerShell.HelpGen` | `net10.0` | An MSBuild task, loaded by the SDK's own MSBuild, whatever runtime that is; the module suite references it on both targets |
| `Zabbix.ConfigurationSchemaGenerator`, `Zabbix.Generator.Context` | The pinned SDK's runtime, `net11.0` (`ZabbixToolTargetFramework`) | The build starts them, so they run on the runtime the SDK brings, as dotnet/runtime's tools do: a build then needs that SDK and nothing else. The schema generator loads each target's build of a package, and a .NET 10 process can't load a `net11.0` one. Their references drop a package's inner-build `TargetFramework` (`GlobalPropertiesToRemove`), so each tool builds once, for its own framework: passed on, it built a second instance into the same `obj/`, and a Release build failed in `CreateAppHost` (measured) |
| The source generator | `netstandard2.0` | Unchanged: it runs in any compiler host |

### 3. The SDK, the language and the analyzers

- `global.json` pins the .NET 11 SDK, 11.0.101, exactly: the .NET 10 SDK can't build `net11.0` (NETSDK1045), and the lock
  files record the SDK's implicit packages (Microsoft.NET.ILLink.Tasks 10.0.16 for `net10.0` and 11.0.1 for `net11.0`).
- The language stays C# 14, the default of the lowest target. C# 15 is supported only on `net11.0`, and every line of the
  packages compiles for both.
- The analyzer catalogue moves with the SDK, as `Directory.Build.props` has it: `AnalysisLevel` `11.0-all`. The two rules
  it adds fire only in the tests, and their 23 sites are fixed here (measured above).
- CA1307 and CA2263 hold a project that builds for both targets on its `net10.0` build. On `net11.0` they ask for an
  overload the `net10.0` compile of the same source can't call: a `char` comparison is ordinal on both, and
  `GetTypeInfo<T>()` returns the same object `GetTypeInfo(typeof(T))` does, cast. Every call the rules cover on both
  targets is held by the `net10.0` build. A project with one target keeps both rules.
- `IStartupValidator` stays where it was, the builders' `Build()` and the tests: `Build()` is synchronous (ADR 0013 §1), and
  .NET 11 keeps the interface for synchronous validation, registering `ValidateOnStart`'s one validator under it and
  `IAsyncStartupValidator` alike. Its SYSLIB0066 is suppressed there, with that reason, on `net11.0` only.

### 4. CI and the Linux container

- Every job installs the SDK `global.json` pins and the newest .NET 10 SDK, for the .NET 10 and ASP.NET Core 10 runtimes
  the `net10.0` builds run on: `setup-dotnet` with both `global-json-file` and `dotnet-version: 10.0.x`. The build job's
  `dotnet test` runs each test project's two builds; its time limit rises from 30 to 45 minutes.
- The AOT job publishes and runs the probe once per target.
- The PowerShell 7.7 job runs its process tests from the module suite's `net11.0` build.
- The live matrix and the smoke run the C# live classes on both targets (`tests/lab/live.sh`, `LIVE_FRAMEWORKS`).
- `tests/lab/linux.sh` takes the SDK image of the version `global.json` pins (`mcr.microsoft.com/dotnet/sdk:11.0.101`)
  and installs the .NET 10 runtimes in it before it builds. It also keeps the packages' XML documentation, which the image
  skips (`NUGET_XMLDOC_MODE=skip`) and the configuration schema reads: without it the leg's `ConfigurationSchemaTests`
  failed on both targets, the descriptions of Polly's options missing (measured; the cause predates this record). And it
  builds `Zabbix.Sdk` alone first, one target at a time: its two targets compiling at once passed the container's 3 GiB
  cap (csc killed, exit code 137).
- The release's build job installs both, and its publish job, which only pushes, the .NET 11 SDK.

### 5. What the .NET 11 build adds

Every addition in Microsoft's pages for .NET 11, ASP.NET Core 11, C# 15 and PowerShell 7.7 that touches what this SDK
does, and what came of it. "Automatic" means an application on .NET 11 gets it from the runtime with either build.

| Addition | What it gives this SDK | Taken | Why | Source |
| --- | --- | --- | --- | --- |
| Nine Microsoft.Extensions libraries in the shared framework | An application on .NET 11 restores none of them from a package, and the runtime services them | Yes, by the target | The `net11.0` dependency groups leave them out; `tools/Test-ZbxPackages.ps1` fails a package whose `net11.0` group asks for one | Breaking change page |
| Runtime async (`runtime-async=on`, no preview flag on `net11.0`; the runtime's libraries are compiled with it) | Async methods without state machines: smaller assemblies, fewer allocations, live stack traces without the machines' frames | Yes, the packages' `net11.0` builds | Measured with the API client against the fake API, `net11.0`, Release: 14,718 bytes allocated per `host.get` call instead of 15,078; `Community.Zabbix.Sdk.dll` 9,004,544 bytes instead of 9,484,288, `Community.Zabbix.Wire.dll` 614,912 instead of 679,424. Time per call moved within its noise, so no speed is claimed. Both suites pass on it, and the AOT probe publishes it. `TargetFrameworkTests` holds each package's `net11.0` build to no state machine outside async iterators | Runtime |
| `ZLibEncoder` and `ZLibDecoder`, streamless span-based zlib | A frame compressed and inflated without a stream, its adapters or a growing scratch buffer, and a body inflated a segment at a time | Yes, `ZabbixHeader` | Measured: writing a 98,890-byte batch compressed to 5,444 bytes allocates 144 bytes instead of 16,568; inflating a 1 MiB frame whose 1,048,905-byte body a pipe holds in 4 KiB segments allocates 1,392,880 bytes instead of 2,441,992, the copy of the body gone. Quality 6 and a 32 KiB window are what `CompressionLevel.Optimal` gives `ZLibStream`: the bytes on the wire are the same (a test compares them). The decoder's statuses keep upstream's refusals (a stream cut short, a payload longer than declared) | Libraries |
| `Process.TryGetProcessById` | A process that exits between a scan for diagnostics ports and the read of its start costs no exception | Yes, `ZabbixDotNetProcesses` | A short-lived application's exit is the usual case for the .NET applications package. Tested: no first-chance exception on `net11.0`, one or more on `net10.0` | Libraries |
| `ReadOnlySequenceStream`, `ReadOnlyMemoryStream`, `WritableMemoryStream` | Streams over memory without a copy | No | The streamless decoder and encoder make the frame code need no stream at all | Libraries |
| `JsonSerializerOptions.GetTypeInfo<T>()` | The typed metadata without a cast | No | The same object as the cast; a second spelling per target for no behaviour. CA2263 stays on the `net10.0` build (§3) | Libraries |
| System.Text.Json unions, JSON Lines, closed-hierarchy polymorphism, the PascalCase policy, type-level `JsonIgnore`, `IReadOnlySet<T>` | New shapes for the serializer | No | The API model is generated from Zabbix's description and has none of these shapes; the wire's JSON is Zabbix's | Libraries |
| `StartsWith`, `EndsWith`, `IndexOf` with a `char` and a `StringComparison` | An explicit comparison | No | A `char` comparison is already ordinal, and the overloads don't exist on `net10.0`. CA1307 stays on the `net10.0` build (§3) | Libraries |
| `Utf16.IsValid`, `Utf16.IndexOfInvalidSubsequence` | One call for the lone-surrogate check | No | `ZabbixText` already scans vectorized for any surrogate and decodes only the ones it finds; the gain would be on text dense with surrogate pairs | Libraries |
| HTTP request compression (`GZipCompressedContent`, `BrotliCompressedContent`, `ZstandardCompressedContent`), Zstandard | Smaller API requests | No | Zabbix's frontend reads the request body as it comes (`CHttpRequest`, `file_get_contents('php://input')`, then `json_decode` in `CJsonRpc`, 8.0.0): a compressed body is a parse error unless the web server decompresses it. Zabbix's frames are zlib | Libraries |
| `SocketsHttpHandler.ShouldEvictConnection`, `InitialHttp2MaxConcurrentStreams` | Connection retirement by rule, a first HTTP/2 burst cap | No | An application on .NET 11 sets them through `ConfigureSocketsHttpHandler` ([0017](0017-host-entry-points.md) §2); the client's handler keeps its pooled connection lifetime | Libraries |
| HTTP/2 downgrade for Windows authentication | NTLM and Kerberos over HTTP/2 | Automatic | The API client sends a bearer token | Libraries |
| HTTP's `open_connections` and `active_requests` as observable instruments | — | Automatic | The agent's meter listener records observable instruments on every read (`ZabbixMeterListener`), so they still reach items | Libraries |
| Typed DNS records (`Dns.ResolveSrv` and the others, `DnsResolver` with its own servers) | A platform DNS client | No | The agent's `net.dns` items ask a named server for eighteen record types (`ZabbixDnsRecordType`) with the item's timeout, count and protocol; .NET 11 types six (SRV, MX, TXT, CNAME, PTR, NS) | Libraries |
| TLS handshake hardening, certificate alerts on Linux, channel binding on Unix | Sturdier certificate TLS | Automatic | The client's and the listeners' certificate TLS is `SslStream` | Libraries |
| Caller-driven TLS sessions (`TlsBufferSession`, `TlsSocketSession`, experimental, SYSLIB5007) | A TLS state machine over the caller's buffers | No | Experimental, and the page names certificates and client certificates, not a pre-shared key; .NET 11.0.1's `System.Net.Security` reference has no pre-shared-key member either (measured). PSK stays on BouncyCastle (`Zabbix.Wire`) | Libraries |
| `IAsyncStartupValidator`, `IAsyncValidateOptions<TOptions>`; `IStartupValidator` obsolete | Asynchronous options validation | No | The SDK's options validate synchronously, and `Build()` is synchronous; .NET 11 keeps the synchronous path (§3) | Libraries |
| `ConfigurationIgnoreAttribute` | The binder generator skips a property | No | The binder's source generator comes with Microsoft.Extensions.Configuration.Binder, whose floor here, 10.0.0, predates the attribute, and an attribute on one target only would make the two builds' APIs differ | Libraries |
| Rule-based `Activity` tracing (`AddTracing`, `EnableTracing`), `ActivitySourceFactory` | Declarative tracing for an application | Automatic | The application's own configuration; the SDK's sources are named (`ZabbixTelemetryNames`) | Libraries |
| `MemoryCache` metrics (`TrackStatistics`) | Cache instruments | No | Only the modules use a memory cache, and they build for `net10.0` | Libraries |
| Pipelines' lower lock contention, the `ConcurrentQueue` fix, the JIT's bounds-check and devirtualization work, Native AOT's interface dispatch, async continuations without `ExecutionContext` | Faster code with no change | Automatic | The runtime's | Runtime, libraries |
| x86-64-v2 as the minimum x64 hardware, and LSE on Windows Arm64 | — | Automatic | .NET 11 doesn't start on older processors; the `net10.0` build runs there on .NET 10 | Runtime |
| Kestrel's `ITlsHandshakeFeature.Exception`, `UseTlsClientHelloListener` | TLS facts in Kestrel's pipeline | No | The listeners use Kestrel's socket transport and run their own TLS (`ZabbixTlsAcceptor`), not Kestrel's HTTPS | ASP.NET Core 11 |
| `[ShortCircuit]`, endpoint filters after a binding failure, native server tracing | Endpoint behaviour and traces | No | `MapZabbixConnector` maps onto the application's pipeline, which the application owns ([0017](0017-host-entry-points.md) §4) | ASP.NET Core 11 |
| C# 15: unions, closed hierarchies, extension indexers, collection expression arguments, labeled `break` and `continue` | New syntax | No | One source compiles for both targets, a language newer than a target's default isn't supported (§3), and the public API is the same on both | C# 15 |
| PowerShell 7.7 on .NET 11; `New-Guid` v7, `ArgumentException` from not-null-or-empty validation, `WildcardPattern.ToRegex` | The newer PowerShell | Loads unchanged | The modules' `net10.0` build passes the whole module suite in process on 7.7.0 and in a fresh pwsh 7.7.0; `ToRegex` is 7.7's only, and the modules build against 7.6 | PowerShell 7.7 |

## Rejected

- **`net10.0` only, a `net11.0` target when an API pays for it.** The earlier rule. Learn's guidance starts a library at
  `net11.0` or `net10.0` and multi-targets one with package dependencies; .NET 11 changes those dependencies (nine of them
  are in its framework), and §5 found APIs that pay.
- **`net11.0` only.** .NET 10 is the LTS release, supported as long as .NET 11, and PowerShell 7.6 runs on it.
- **`net8.0` or `net9.0` as well.** Both are out of support; Learn's guidance is not to target platforms out of
  support.
- **`netstandard2.0`.** The libraries are built on .NET 10's APIs and C# 14; Learn's reason for it is .NET Framework, which
  the SDK doesn't support.
- **The modules for both targets.** A module folder has one assembly per name for every runtime; a second build would need
  a loader script that picks a folder, which PowerShell doesn't do for a module, and the `net10.0` build already loads in
  7.7.
- **The modules on Microsoft.Extensions 11.0.x.** The newest overall, but one major past the runtime the modules are built
  for and that PowerShell 7.6 carries. **OpenTelemetry 1.21.0:** measured above.
- **C# 15 on the `net11.0` build alone.** It could only appear in code compiled for one target, and nothing there needs it.

## Consequences

- Every package carries `lib/net10.0/` and `lib/net11.0/`, and `buildTransitive/<tfm>/` where it has a schema.
- Building the repository takes the .NET 11 SDK; running the tests also takes the .NET 10 and ASP.NET Core 10 runtimes.
- Each suite runs twice. On macOS each `net11.0` run took about as long as its `net10.0` run.
- A test file may assert each target's behaviour under `#if NET11_0_OR_GREATER`; such a test runs on both targets.
- [Install](../start/install.md), [Features](../reference/features.md#what-the-net-11-build-adds), the README, [Testing](../TESTING.md),
  CONTRIBUTING and the packages' readmes name both targets.

## Amendment: the targets follow .NET's support, and what runs at the floors

**The rule.** §1's rule, that a new release's target replaces the one of its kind, would drop `net10.0` when .NET 12 ships,
a year before .NET 10's support ends, and keep `net11.0`, whose support ends the same day; the modules, built for
`ZabbixLtsTargetFramework`, would move to `net12.0` and stop loading in PowerShell 7.6 and 7.7. The
[.NET support policy](https://dotnet.microsoft.com/platform/support/policy/dotnet-core) and the release metadata's
`eol-date` give: .NET 10 (LTS, released November 11, 2025) and .NET 11 (STS, released November 10, 2026) are both supported
until November 14, 2028, LTS releases for three years and STS releases "for one year after a subsequent release"; .NET 8 and
9 ended on November 10, 2026. The [PowerShell support lifecycle](https://learn.microsoft.com/powershell/scripting/install/powershell-support-lifecycle)
gives 7.6 (LTS, on .NET 10) until November 14, 2028, and "the end-of-support dates follow the .NET Support Policy for the
version of .NET that the release of PowerShell was built upon". So:

- Every package builds for each .NET release in support on the day a release of the packages ships. A new .NET's target
  joins in the next release: .NET 12 makes the build `net10.0`, `net11.0` and `net12.0`. A target leaves in the first
  release after its .NET's end of support, and that release is a minor version, since no application on a supported .NET
  loses its build; an application on the .NET that left keeps the release before it, which NuGet still restores. This is
  [Learn's](https://learn.microsoft.com/dotnet/standard/library-guidance/cross-platform-targeting) "DO NOT include targets for
  .NET platforms that are no longer supported", and dotnet/runtime's Microsoft.Extensions 11.0 packages build for `net11.0`
  and `net10.0`, the two in support the day they shipped.
- `ZabbixModuleTargetFramework` is the runtime of the oldest PowerShell release in support, `net10.0` for 7.6: the modules,
  the help task and the samples name it instead of `ZabbixLtsTargetFramework`. It moves when that PowerShell leaves support,
  with the manifests' `PowerShellVersion`.
- `tools/Test-ZbxReleaseVersion.ps1` holds each target's end of support and the PowerShell built on it. On every build,
  every target and the modules' target have a row and the manifests ask for that PowerShell; a tagged release builds for
  exactly the rows in support on its day, and its modules for the runtime of the oldest PowerShell in support.
  `ReleaseVersionScriptTests` holds both.

Rejected: keeping a target until the next major version after its end of support, as dotnet/extensions keeps `net8.0` and
`net9.0` in its 11.x packages. The packages would build for a .NET no supported application runs, or take a major version
every two years with no change to their API.

**What runs at the floors.** §1 said that both suites pass on `net11.0` at the floors. Neither runs them: both test hosts
take the ASP.NET Core shared framework through `Zabbix.Proxy`, and it supplies the runtime's Microsoft.Extensions
assemblies whatever a package asks for ([decisions](../design/decisions.md#dependency-floors-move-for-a-reason)). The
package smoke runs them. NuGet resolves the lowest applicable version, so a floor is what a consumer runs
([dependencies](https://learn.microsoft.com/dotnet/standard/library-guidance/dependencies)), and a package is checked from
a local feed before it is published ([publishing](https://learn.microsoft.com/dotnet/standard/library-guidance/publish-nuget-package)):
beside the probe that takes every package,
`tools/Test-ZbxPackages.ps1` builds a console application that takes `Community.Zabbix.Sdk` and `Community.Zabbix.Testing`
and a worker service that takes `Community.Zabbix.Agent` with the generic host at 10.0.0, from the packed packages. Each must
run on .NET's shared framework alone, with every package another package asks for at the version asked for, and on each
target it runs and says where each Microsoft.Extensions assembly came from: on `net10.0` every one from its package at the
floor, on `net11.0` the nine from the runtime and the rest from their packages at the floors.

**EF Core 11.** The EF Core store builds against EF Core 10.0.0 on both targets, and EF Core 11.0.1 ships `net11.0` only
(the sources above), so an application on .NET 11 that takes EF Core 11 anywhere binds the store's `net11.0` build to it.
`Zabbix.Tests` takes the providers' 11.0 releases on `net11.0` (EF Core's SQLite provider 11.0.1 and Npgsql's 11.0.0), so the
store's tests run on EF Core 11 there and on EF Core 10 on `net10.0`, as §2 asks of the test projects: each target's run
tests that target's build. EF Core 11 asks for Microsoft.Extensions' 11.0.1 implementations and SQLitePCLRaw 3.0.5, which
that target takes. `TargetFrameworkTests` holds which EF Core each run loads; the store's floor stays 10.0.0.
