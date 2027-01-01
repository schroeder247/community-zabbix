<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 0028. A load context of the module's own: the OTLP export loads apart, and what the SDK's types reference stays shared

- **Status:** Accepted
- **Date:** 2026-12-11
- **Amends:** [0003](0003-powershell-module-split.md), Consequences (the OpenTelemetry SDK's conflict surface in
  `Community.Zabbix`, and a fourth module as the next step)

## Context

The modules loaded every dependency into the default load context, which PowerShell and every other module share. That
context holds one copy of each assembly name. Another module that loaded an older copy of a shared dependency first made
`Import-Module Community.Zabbix` fail, and the module's own copy, once loaded, made another module's load by path fail
([known limitations](../reference/known-limitations.md), "Shared assemblies across modules, measured"). The register's documented
divergences planned Microsoft's fix: split each module into a cmdlet assembly in the default context and an engine
assembly in a load context of the module's own, holding "the implementation-only set" (BouncyCastle, Polly,
OpenTelemetry, the caching and resilience packages).

Two questions were open: which dependencies only the implementation uses, and whether the split is sound for modules whose
commands take and write the SDK's types.

## What the sources say

| Source | What it says | Used in |
| --- | --- | --- |
| [Resolving PowerShell module assembly dependency conflicts](https://learn.microsoft.com/powershell/scripting/dev-cross-plat/resolving-dependency-conflicts) | The robust fix is a cmdlets assembly in PowerShell's context and an engine assembly loaded through a custom `AssemblyLoadContext` from a `Dependencies` folder, reached from `AssemblyLoadContext.Default.Resolving`. PowerShell 7 hides the types of assemblies in other contexts, so a type meant for PowerShell is defined in the cmdlets assembly. The first context an assembly loads into resolves its dependencies. A simpler `Resolving` handler with no engine assembly has two limitations | §1, §2, §3 |
| [Managed assembly loading algorithm](https://learn.microsoft.com/dotnet/core/dependency-loading/loading-managed) | For a static reference, the active context is the one that loaded the referring assembly. It checks its cache, its `Load` override, the default context's cache and probing, and then raises `Resolving` | §1 |
| [About AssemblyLoadContext](https://learn.microsoft.com/dotnet/core/dependency-loading/understanding-assemblyloadcontext) | A context loads one version per simple name, and a reference binds to a loaded copy only if its version is equal or higher. Shared dependencies are recommended in the default context. Two types are the same only if they come from the same `Assembly` instance | §1, §2 |
| PowerShell's [`ClrFacade`](https://github.com/PowerShell/PowerShell/blob/master/src/System.Management.Automation/utils/ClrFacade.cs) | A script's type names resolve in the default context and in the contexts `Assembly.LoadFile` creates; assemblies in any other custom context aren't visible, to avoid type identity issues | §1 |
| dotnet/runtime's [`DefaultAssemblyBinder`](https://github.com/dotnet/runtime/blob/main/src/coreclr/binder/defaultassemblybinder.cpp) and [`AssemblyBinderCommon::BindByName`](https://github.com/dotnet/runtime/blob/main/src/coreclr/binder/assemblybindercommon.cpp) | The default context raises `Resolving` when it finds no copy, or a copy of the name whose version doesn't match. A failed name is kept in a failure cache, which no document describes | §3 |
| [PowerShell-ALC-Samples](https://github.com/daxian-dbw/PowerShell-ALC-Samples/tree/main/Resolving-Event-with-ALC), the handler Learn links | "If a higher version of the dependency is already loaded in the default `AssemblyLoadContext`, that version will be used by your module, and the resolving handler will never be triggered" | §3 |
| Az.Accounts' [`AzAssemblyLoadContextInitializer`](https://github.com/Azure/azure-powershell/blob/main/src/Accounts/AuthenticationAssemblyLoadContext/AzAssemblyLoadContextInitializer.cs) and its [README](https://github.com/Azure/azure-powershell/blob/main/src/Accounts/AuthenticationAssemblyLoadContext/README.MD) | One `Default.Resolving` handler answers Az's shared assemblies from a shared context when its copy is at least the requested version. A module's own context is entered through a `{Module}.AlcWrapper.dll`, whose public APIs must not expose the isolated SDK's types | §1, §2, §3 |
| [Some Microsoft.Extensions packages included in shared framework](https://learn.microsoft.com/dotnet/core/compatibility/extensions/11/extensions-in-shared-framework) | .NET 11 ships nine Microsoft.Extensions libraries in the base shared framework: the Caching, Configuration, DependencyInjection, Diagnostics, FileProviders, Hosting and Logging abstractions, Options and Primitives | §3 |

## Decision

### 1. What a context of the module's own can hold

A reference is bound by the context that loaded the assembly that makes it. The SDK's assemblies stay in the default
context: a script names their types (`[Community.Zabbix.Requests.ZabbixHostGetParameters]@{ Limit = 5 }`), the commands'
parameters take them, and PowerShell resolves type names in the default context only. So everything the SDK's assemblies
reference is bound in the default context too, whatever the module's own assemblies do. A context of the module's own can
isolate only what the module's code references and nothing in the default context does.

The modules' dependencies fall into three groups. The grouping is measured over the built module folders: each
assembly's references, and the types reachable from every public signature of the SDK and the modules.

| Group | Assemblies | Where they load |
| --- | --- | --- |
| On the public surface: a public member of the SDK or a module takes or returns one of their types, directly or through a public member of such a type | The Microsoft.Extensions Logging, DependencyInjection, Configuration, Diagnostics, Hosting, FileProviders and Compliance abstractions, Primitives, Configuration, Configuration.FileExtensions, Diagnostics.HealthChecks and its abstractions, Http, Http.Resilience; Polly.Core, Polly.Extensions, Polly.RateLimiting and System.Threading.RateLimiting (`ZabbixPipelineOptions.Retry`, `AddResilience`, `ConfigureResilience`); ASP.NET Core's Connections.Abstractions and Features (`ZabbixListener`). the session log commands' `-Level` (`Get-ZbxActiveAgentLog`) takes `Microsoft.Extensions.Logging.LogLevel` | The default context |
| Referenced by the SDK's assemblies | BouncyCastle.Cryptography (`Zabbix.Wire`, `Zabbix.Proxy`), and the Microsoft.Extensions implementations the abstractions are composed with (DependencyInjection, Logging, Options, Caching, Telemetry, Resilience and the rest) | The default context |
| Referenced by the module's code alone | The OpenTelemetry SDK (five assemblies), and Microsoft.Extensions.Configuration.EnvironmentVariables and Logging.Configuration, which only it and the export use | The module's own context |

### 2. The OTLP export loads in the module's own context

- The module's OTLP export is an assembly of its own, `Community.Zabbix.PowerShell.Otlp` (`src/Zabbix.PowerShell.Otlp`),
  and it is the only assembly that references the OpenTelemetry SDK. Its members take and return only Microsoft.Extensions
  and BCL types, which stay shared, so they cross the boundary as one type.
- The module folder carries the export, and the assemblies only it references, in `dependencies/`. Neither the default
  context nor PowerShell looks there.
- `ZabbixModuleDependencies`, the `Resolving` handler the module already registers for its siblings, answers the export
  from `ZabbixModuleLoadContext`, a context named `Community.Zabbix`. That context binds each reference the export makes to
  the folder first, and shares everything else with the default context.
- From the default context, the handler answers only the module's own assemblies in the folder (`Community.Zabbix.*`).
  Another module's request for the OpenTelemetry SDK gets no answer, so that module loads its own copy.
- Every OpenTelemetry 1.x release is assembly version 1.0.0.0. Before this, another module's older copy loaded first made
  the import's file-version check refuse `Import-Module`. A newer copy made the first exporting command fail with a
  `TypeInitializationException` from `OpenTelemetry.Sdk` (measured on pwsh 7.6.9). Now both modules work, each on its own
  copy. The export still loads only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set.

### 3. The rest stays in the default context

- The public-surface group can't move. A script that names `[Microsoft.Extensions.Logging.LogLevel]` or a Polly option
  type would find another module's copy, or none.
- The group the SDK references can't move with an engine assembly, because the SDK binds it in the default context. The
  other way in is a `Resolving` handler that answers those names from the module's context, Learn's second solution and
  Az.Accounts' for its shared set. It helps only when the default context can't bind a name itself: another module's equal
  or higher copy is used without asking. Every BouncyCastle 2.x is assembly version 2.0.0.0, so the order the import refuses
  today, an older 2.x loaded first, would stay as it is. It would help the reverse order only, and then only for as long as
  the default context keeps a failed name failed, which no document promises.
- The import keeps refusing an older release of a default-context assembly under the same assembly version, naming both.
- On PowerShell 7.7 (.NET 11), the nine Microsoft.Extensions libraries the runtime now ships are the runtime's own. The
  default context answers every module's load of one with the runtime's copy, so the conflict measured on them under 7.6
  doesn't occur there (measured on pwsh 7.7.0).

## Rejected

- **The split as recorded: an engine assembly holding BouncyCastle, Polly, OpenTelemetry and the caching and resilience
  packages.** The SDK's assemblies reference BouncyCastle, Polly and the resilience packages from the default context, and
  Polly and the resilience packages are on the SDK's public surface. Of the five, only OpenTelemetry fits.
- **A `Resolving` handler that answers BouncyCastle from the module's context.** See §3.
- **Answering the public-surface group from the module's context when the session already holds an older copy**, the case
  where the import fails today. The import would work, but the SDK's signatures would name types a script's type names
  don't reach. And the module's Microsoft.Extensions assemblies in the default context would be bound to the module's
  private copies, which another module binding to them would meet. One refused import would become a session where either
  module can fail later.
- **A fourth module for the OTLP export**, [0003](0003-powershell-module-split.md)'s next step. A module of its own would
  still load the OpenTelemetry SDK into the default context. The load context isolates it whichever module holds it.

## Consequences

- `Community.Zabbix`'s folder has a `dependencies/` folder: the export, the OpenTelemetry SDK, and the two
  Microsoft.Extensions packages only they use. Staging leaves it out of the sibling modules, which carry the same files.
- `ModuleShapeTests` holds each module folder to the rule. Nothing outside `dependencies/` but the module assembly
  references an assembly in it, every assembly in it is referenced from inside, and no name is in both. A public signature
  of the SDK that started to name an OpenTelemetry type, or module code that called one, fails it.
- `ProcessTests` loads an older and a newer `OpenTelemetry.Api` before the module and exports, on pwsh 7.6 and 7.7.
  Another test casts to the SDK's types, and finds them and the third-party types their members take in the default
  context. The tests that measure the shared Microsoft.Extensions conflicts assert each runtime's outcome.
- The divergence row in [the register](../design/decisions.md) is closed: the modules apply Learn's pattern wherever it
  can isolate a dependency.

## Amendment: one build of the family, an older copy refused in the module's words, a resolver that lends to anyone

- **A sibling imports only beside the Community.Zabbix it was built with.** Community.Zabbix.Agent and
  Community.Zabbix.Proxy compile against Community.Zabbix's internals, and every assembly of the family is assembly
  version 1.0.0.0, so the runtime binds a sibling to whichever build is loaded and a changed member fails later. A
  release's manifest pins Community.Zabbix by name, GUID and version. A prerelease's can only name it: a module
  specification needs a version ([about_Module_Manifests](https://learn.microsoft.com/powershell/module/microsoft.powershell.core/about/about_module_manifests),
  RequiredModules), PowerShell's own version check knows no prerelease label
  ([Prerelease module versions](https://learn.microsoft.com/powershell/gallery/concepts/module-prerelease-support)), and
  a version becomes a package dependency on the release, which no prerelease satisfies. So each sibling's module
  initializer compares its file version with Community.Zabbix's before it reaches any of Community.Zabbix's internals,
  and refuses another build with a `FileLoadException` that names both and the command that installs the matching
  one. The check is compiled into each sibling, never into Community.Zabbix (`src/ZabbixModuleFamily.cs`), and uses
  only Community.Zabbix's public types, so it runs beside a build that predates it.
- **§3's refusal covers a lower assembly version too.** A closure assembly another module loaded at a lower assembly
  version can be neither bound nor loaded beside ([About AssemblyLoadContext](https://learn.microsoft.com/dotnet/core/dependency-loading/understanding-assemblyloadcontext)),
  so the import refuses it, naming both versions, rather than leaving the first command that uses it to fail in the
  runtime's words. A higher version is accepted, as the runtime binds to it. An assembly the module's exported types
  use is reached first by PowerShell's own scan of the module, before the module's initializer runs, and fails in the
  runtime's words as before (measured with Microsoft.Extensions.Logging.Abstractions 8.0.0.0 on pwsh 7.6.9).
- **The resolver lends to any requester.** `AssemblyLoadContext.Resolving` passes the context and the name, not the
  assembly that asked, so the handler can't tell a sibling's request from another module's: a module that lacks a
  dependency the folder holds works once Community.Zabbix is imported. It answers only its own closure, at a version at
  least the one requested, and stays registered for the life of the process, because the siblings and later loads
  resolve through it.
