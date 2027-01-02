<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 0023. The modules before 1.0: owners by name, logic in the SDK, sessions by object, a watch as a job, typed grammar parameters

- **Status:** Accepted
- **Date:** 2026-12-04
- **Amended by:** [0025](0025-review-of-the-finished-shape.md), for §3, §4, §5 and the bases: sessions by value, the watch job on `Job2`, `-Key` and `-KeyName`, closed bases.
- **Amends:** [0003](0003-powershell-module-split.md) decision 1, whose table puts the configuration documents in the
  module (§2); [decisions.md](../design/decisions.md), "PowerShell: binding through PowerShell's own seams", and
  [`powershell-module.md`](../design/powershell-module.md)'s reference rule, "the owner a `New-` creates on
  (`-HostId`) … stay ids" (§1); `powershell-module.md`, "The modules on the SDK's public API" (§2);
  decisions.md, the naming entry "`Start-ZbxWatch` begins it, as `Start-Job` begins a job" (§4);
  [`powershell-binding.md`](../design/powershell-binding.md), "Text in Zabbix's grammars" (§5)

## Context

A review of the three modules against the PowerShell guidelines and Microsoft's modules found five shapes to settle
before they freeze. Each rests on an earlier decision; each reopened decision is named above and in its section.

- **An owner is an id.** `New-ZbxItem -Host web-01` binds `-HostId` by prefix and fails: "Cannot convert value
  "web-01" to type "System.UInt64"". Nine generated `New-` commands take their parent so. The hand-written
  `New-ZbxHttpTest` takes `-Host` as a name, an id or the object, as every `Get-` filter does.
- **SDK logic behind cmdlets.** The module holds code that uses nothing of PowerShell: merging and redacting
  configuration exports (`ZabbixConfigurationDocument`, `ZabbixConfigurationSecrets`), renaming an export
  (`ZabbixExportRename`), copying a host (`CopyZbxHostCommand`: export, rename, import, read back), resolving names to
  ids with ambiguity refused (`ResolveCoreAsync`), the trapper nodes from `hanode.get` (`ResolveTrapperAsync`). A C#
  program can't do these with the same calls, though `powershell-module.md` says it can. The documents' YAML is read
  and written by a reader and writer of the module's own, for the subset the frontend writes; no package is involved.
- **The export format is text.** `ZabbixConfigurationExportRequest.Format` and `ZabbixConfigurationImportRequest.Format`
  are `string`, since the model has no enum for them; the module has its own public `ZabbixConfigurationFormat`.
- **A session is its name as text.** About 35 parameters name a session with no completer, and Tab offers files.
  `Register-ZbxAgentHandler -Session $a` with the object from `-PassThru` looks for a session named after its type.
  `Get-ZbxPassiveAgentStatus` has a different noun from `Start-` and `Stop-ZbxPassiveAgent`, and takes one literal
  name. Three `Register-` commands share one registry.
- **A watch is a job in all but type.** Five commands rebuild the job family for one type, `Get-Job` doesn't see a
  watch, and `Receive-ZbxWatch` waits where `Receive-Job` returns.
- **Grammar values are `string`.** 264 generated parameters (190 `ZabbixDuration`) are `string` under a transformation,
  so `Get-Command` reports `String` where the SDK has a type. The recorded reason, that a typed parameter binds
  `-History 90d` as 90, holds for the engine's conversion and not under a transformation attribute (measured on a
  compiled cmdlet, below).

## What the sources say

| Source | What it says | Used in |
| --- | --- | --- |
| [Az design guidelines, piping](https://github.com/Azure/azure-powershell/tree/main/documentation/development-docs/design-guidelines) (`piping-best-practices.md`) | Three ways in for every noun: by name, by id, by the object; child cmdlets take the parent object | §1 |
| Zabbix frontend, `ui/include/classes/api/services/CConfiguration.php` (pinned 8.0) | `configuration.export` validates `format` as a string in `yaml`, `xml`, `json`, `raw`; `configuration.import` and `importcompare` in `yaml`, `xml`, `json`. `schema/zabbix-api.json` has no enum for either field | §2 |
| [Strongly encouraged development guidelines](https://learn.microsoft.com/powershell/scripting/developer/cmdlet/strongly-encouraged-development-guidelines) (SD01–SD03) | Use standard names and one name per concept; strongly typed parameters; an enum or `ValidateSet` for a closed set | §2, §3, §5 |
| [Strongly encouraged development guidelines](https://learn.microsoft.com/powershell/scripting/developer/cmdlet/strongly-encouraged-development-guidelines) (SD03, SC01, SC02) | A parameter used by several cmdlets has the same type on each; a cmdlet accepts an array where users act on several arguments; a parameter that takes a string to identify one object from a set supports wildcards; an output object's members map to the parameters of the cmdlets that use it, and each parameter set has a parameter that takes pipeline input | §3 |
| [Az parameter best practices](https://github.com/Azure/azure-powershell/blob/main/documentation/development-docs/design-guidelines/parameter-best-practices.md), "Argument Completers" | Any parameter that takes a resource group, a resource name or a location should carry the matching completer; a generic completer suggests values where the user isn't limited to them | §3 |
| [Background jobs](https://learn.microsoft.com/powershell/scripting/developer/cmdlet/background-jobs) | A long-running command returns a class derived from `System.Management.Automation.Job`, and `PSCmdlet.JobRepository` holds it | §4 |
| [`Register-ObjectEvent`](https://learn.microsoft.com/powershell/module/microsoft.powershell.utility/register-objectevent) | With `-Action` it returns a `PSEventJob` that represents the action, managed with the job cmdlets. `Unregister-Event` cancels the subscription, and closing the session cancels it | §4 |
| [about_Type_Conversion](https://learn.microsoft.com/powershell/module/microsoft.powershell.core/about/about_type_conversion) | A string converts to a type with a static `Parse()` method, and a value through a public single-parameter constructor; other conversions come from a `TypeConverterAttribute`, a `TypeConverter` or a `PSTypeConverter`. Binary cmdlets convert culture-sensitively during parameter binding, and an `ArgumentTransformationAttribute` adds a parameter's own conversion | §5 |

Measured with `pwsh` 7.7.0 on a compiled cmdlet:

| Declaration | `-History 90d` | `-History 1y` | row `'ninety days'` |
| --- | --- | --- | --- |
| `ZabbixDuration? History` | 90 | 1 | unbound, no error |
| `[ZabbixValue<ZabbixDuration>] ZabbixDuration? History` | `90d` | `1y` | `ParameterArgumentTransformationError`, the SDK's message |

A transformation attribute receives the argument before conversion, a number wrapped with the text it was typed as,
which `ZabbixTextAttribute<T>` already relies on.

## Decision

### 1. A `New-`'s owner by name, id or object

Every generated `New-` whose request carries the id of an owner that a name identifies on the whole server takes a
reference, with the id's name kept as the alias a piped record binds, as `New-ZbxHttpTest` already declared it before this record:

```csharp
[Parameter(Mandatory = true, ValueFromPipelineByPropertyName = true, ParameterSetName = ZabbixParameterSets.Fields)]
[Alias("Host", "HostId")] [ZabbixReference<ZabbixHost>] [ZabbixCompleter<ZabbixHost>]
public ZabbixReference<ZabbixHost>? HostReference { get; set; }

[Alias("TemplateId")] [ZabbixReference<ZabbixTemplate>] [ZabbixCompleter<ZabbixTemplate>]
public ZabbixReference<ZabbixTemplate>? Template { get; set; }
```

- `-Host` and `-Template` are one choice, checked as a required field is. The command resolves the name with one
  `host.get` or `template.get`, then creates.
- This covers `New-ZbxItem`, `New-ZbxDiscoveryRule`, `New-ZbxItemPrototype`, `New-ZbxDiscoveryRulePrototype`,
  `New-ZbxHostInterface`, `New-ZbxUserMacro`, `New-ZbxValueMap` and `New-ZbxTemplateDashboard`.
- `New-ZbxHostPrototype -RuleId` stays an id: a rule's name repeats across hosts, the register's own rule.
- `Get-ZbxHost web-01 | New-ZbxItem …` binds as it did before.

### 2. What a script can do, a C# program can do with the same calls

The module's logic that names no PowerShell type moves into `Zabbix.Sdk`, public, and the commands call it. The SDK
takes no YAML package and carries no YAML reader: what it moves works on the typed model or on JSON.

```csharp
public enum ZabbixConfigurationFormat { Json, Xml, Yaml }   // Zabbix.Api, from schema/zabbix-api.json; replaces the module's

public sealed partial record ZabbixConfigurationExportRequest { public ZabbixConfigurationFormat Format { get; set; } }   // was string
public sealed partial record ZabbixConfigurationImportRequest { public ZabbixConfigurationFormat Format { get; set; } }   // was string

public sealed class ZabbixConfigurationDocument                                          // a configuration export in JSON
{
    public static ZabbixConfigurationDocument Parse(string json);
    public static ZabbixConfigurationDocument Merge(IEnumerable<ZabbixConfigurationDocument> documents);
    public ZabbixConfigurationDocument Redact();                                          // the export's secrets, as ZabbixConfigurationSecrets finds them
    public ZabbixConfigurationDocument RenameHost(string from, string to);
    public override string ToString();                                                    // the JSON text
}

public partial class ZabbixConfigurationClient
{
    public virtual Task<ZabbixConfigurationDocument> ExportDocumentAsync(ZabbixConfigurationExportOptionRequest options,
        CancellationToken cancellationToken = default);                                   // the SDK's batch size
    public virtual Task<ZabbixConfigurationDocument> ExportDocumentAsync(ZabbixConfigurationExportOptionRequest options,
        int batchSize, CancellationToken cancellationToken = default);
    public virtual Task<ZabbixConfigurationImportResult> ImportDocumentAsync(ZabbixConfigurationDocument document,
        CancellationToken cancellationToken = default);                                   // the SDK's import rules
    public virtual Task<ZabbixConfigurationImportResult> ImportDocumentAsync(ZabbixConfigurationDocument document,
        Action<ZabbixConfigurationImportRuleRequest> rules, CancellationToken cancellationToken = default);
}

public class ZabbixHostResource
{
    public virtual Task<ZabbixHost> CopyAsync(string newName, CancellationToken cancellationToken = default);
    public virtual Task<ZabbixHost> CopyAsync(string newName, Action<ZabbixConfigurationImportRuleRequest> rules,
        CancellationToken cancellationToken = default);
}

public partial class ZabbixClient
{
    public virtual Task<IReadOnlyList<DnsEndPoint>> GetTrapperNodesAsync(CancellationToken cancellationToken = default);
}
```

- `configuration.export` has no format enum in the model, so `ZabbixConfigurationFormat` is new, in the model, with
  the three formats both methods accept. `raw`, which the export also accepts, is the frontend's internal form; the
  import refuses it, and it has no member.
- `ExportDocumentAsync` exports in JSON, `batchSize` objects a call, and merges the replies; the overload without
  `batchSize` uses the SDK's own, the number `Export-ZbxConfiguration -BatchSize` defaults to. `ImportDocumentAsync`
  imports in JSON.
- No new signature takes a default argument but its `CancellationToken`: where a parameter can be left out, the
  shorter form is an overload, as the repository's overload rule asks of every public method of `Zabbix.Sdk`.
- The module reads and writes YAML and XML at its edge, with its own reader and writer, and hands the SDK JSON:
  `Export-ZbxConfiguration -Format Yaml` exports a document, then writes it as YAML; `Import-ZbxConfiguration` of a
  YAML file reads it, then imports it as JSON or sends the text as it was, as before.
- `CopyAsync` is on the resource, so it reads `zabbix.Hosts.ByName("web-01").CopyAsync("web-02")`, as `UpdateAsync` and
  `DeleteAsync` are on it. It exports, renames and imports in JSON, then reads the copy back.
- Resolve one name with `FindByNameAsync` ([0018](0018-typed-values.md) §5). For many names use one `ListAsync` filtered by names.
  The module's `ResolveCoreAsync` stays in the module: its output is `ErrorRecord`s, which are PowerShell's.
- `ChangeEach` (one batch, then one call per object when the server refuses the batch) stayed in the module at first.
  It moved to the SDK in December 2026: the SDK's batch runner and its `FailurePolicy` (`Bisect` splits a refused batch
  down to the bad objects) do it for both, and the module only turns the `ZabbixBatchException<T>` into `ErrorRecord`s.
- A conformance rule: a module type that names no `System.Management.Automation` type and no cmdlet is not declared
  in a module assembly, or is on a short reviewed list with its reason. The YAML and XML reader and writer are on it.

0003's table changes accordingly: the `Community.Zabbix` module holds the configuration commands and the YAML and XML
forms, not the documents' logic.

### 3. Sessions by name, wildcard or object, with a completer

```powershell
# was                                              # is
Get-ZbxPassiveAgentStatus [[-Name] <string>]       Get-ZbxPassiveAgent [[-Name] <string[]>]   # wildcards; the same for ActiveAgent, ActiveProxy, PassiveProxy
Register-ZbxAgentHandler -Session <string>         Register-ZbxAgentHandler -Session <ZabbixAgentSession>   # the object, or its name
Register-ZbxActiveAgentHandler, …PassiveAgent…     removed: Register-ZbxAgentHandler serves both kinds
New-ZbxProxyData -Session <string>                 New-ZbxProxyData -SessionToken <string>    # the protocol's token, not a module session
```

- Two internal attributes do the work: `ZabbixSessionAttribute<TSession> : ArgumentTransformationAttribute` (the
  object, or its name looked up) and `ZabbixSessionCompleterAttribute<TSession> : ArgumentCompleterFactoryAttribute`
  (running sessions' names, no call). Every `-Session` and every session command's `-Name` carries both.
- `ZabbixAgentSession`, `ZabbixActiveProxySession` and `ZabbixPassiveProxySession` override `ToString()` to return
  their name.
- `Get-` writes the session object, which `Stop-` and `Register-` take by value.
- Agents and proxies stay sessions: they answer requests and write no output, so a job's output streams would stay
  empty.

*Amended by [0025](0025-review-of-the-finished-shape.md) §7:* Every `-Session` takes the session by value, never by property name; `Test-ZbxAgentItem`'s optional `-Session` is the exception, its pipeline carrying keys.

### 4. A watch is a `Job`

```csharp
public sealed class ZabbixWatchJob : Job
{
    public ZabbixWatchPlan Plan { get; }
    public IReadOnlyCollection<ZabbixValue> Current { get; }   // the latest value of each item
    // Location: the connection's name. Output: each ZabbixValue, bounded as the module's watch reader was (oldest dropped,
    // DroppedCount). A failed poll is an Error record. StopJob() stops the watch.
}
```

```powershell
$w = Start-ZbxWatch cpu -Host web-01 -Key system.cpu.load    # writes the job, as Start-Job does
Receive-Job $w                                                # what arrived; -Wait follows, -Keep keeps
Wait-Job $w -Timeout 30; Stop-Job $w; Remove-Job $w
Show-ZbxWatch cpu -Live                                       # stays: a live view has no job cmdlet
```

- `Start-ZbxWatch` adds the job to `JobRepository`. `Get-ZbxWatch`, `Receive-ZbxWatch` and `Stop-ZbxWatch` go: the
  engine's `Get-Job`, `Receive-Job` and `Stop-Job` replace them.
- A watch whose connection closes ends `Stopped`. `Remove-Module Community.Zabbix` stops and removes the watch jobs.

*Amended by [0025](0025-review-of-the-finished-shape.md) §3:* `ZabbixWatchJob` derives from `Job2`, because only `Job2` may set a state with its reason: a watch whose reader fails ends `Failed` with the exception as `JobStateInfo.Reason`; a failed read is an error record carrying the read's own exception and category.

### 5. Grammar parameters take the SDK's type

```csharp
[ZabbixValue<ZabbixDuration>] public ZabbixDuration? History { get; set; }

internal sealed class ZabbixValueAttribute<T> : ArgumentTransformationAttribute where T : struct, IParsable<T>
// A T, a TimeSpan, an int, an IPAddress or an IPNetwork as given (the type's implicit operators); anything else is
// T.Parse(LanguagePrimitives.ConvertTo<string>(inputData), null), a FormatException becoming
// ArgumentTransformationMetadataException with the SDK's message.
```

- The generator declares each grammar parameter as its request member's type, `T?`, with `[ZabbixValue<T>]`, in place
  of `string?` with `[ZabbixText<T>]` and `[ValidateZabbixText<T>]`. The hand-written commands follow.
- What a user types is unchanged. `Get-Command` reports `ZabbixDuration`, and each value is parsed once.
- `-Key` has one type, `ZabbixItemKey`, on every command, and leaves the reviewed list of names with two types.
- The one list grammar, `-TrapperHosts`, takes the type its request member has.

*Amended by [0025](0025-review-of-the-finished-shape.md) §7:* `-Key` has one type, `ZabbixItemKey`, on every command but `New-ZbxNetworkDiscoveryCheck`'s OID; a handler's key name is `-KeyName`. `Port`, `InterfacePort` and `Timeout` stay on the reviewed list: the API's macro-taking `ZabbixPort` and `ZabbixDuration` beside a listener's port number and a command's wait.

## Rejected

- **`-Host` without `-Template`.** The id parameter already takes a template's id through its `TemplateId` alias, so
  a name form that takes only hosts would take less than the id form.
- **A YAML package in Zabbix.Sdk**, so the document reads every format. Every C# application would carry a parser for
  a format only the module's users write by hand; JSON is the format the API and the SDK already read.
- **The format as a `string` in the SDK's methods**, as the generated requests had it. Three values are a closed set.
- **Moving `ResolveCoreAsync` and `ChangeEach` as they are.** Their output is PowerShell's error records; the SDK's
  form of each is a typed call that already exists or that 0018 §5 adds.
- **Keeping the kind-specific `Register-` commands.** No record gives a reason, and the registry already finds either
  kind by name.
- **Agents and proxies as jobs too**, so all sessions share one model. A job that never writes output reads as one
  that is stuck, and `Receive-Job` on it says nothing.
- **Keeping `Receive-ZbxWatch` and the others as thin wrappers over the job.** Two ways to do one thing, and
  `Receive-ZbxWatch`'s wait would differ from `Receive-Job`'s.
- **`-AsJob` on `Start-ZbxWatch`.** A watch has no result to wait for: it is the job.
- **Typed parameters through the engine's conversion alone.** Measured above: `90d` becomes 90 with no error.

## Consequences

- Breaking for scripts: four `Get-…Status` commands renamed, `Register-ZbxActiveAgentHandler`,
  `Register-ZbxPassiveAgentHandler`, `Get-ZbxWatch`, `Receive-ZbxWatch` and `Stop-ZbxWatch` removed,
  `New-ZbxProxyData -Session` renamed, and every grammar parameter's declared type. Nothing has shipped.
- Breaking for C#: the two requests' `Format` becomes `ZabbixConfigurationFormat`; the module's
  `Community.Zabbix.PowerShell.Commands.ZabbixConfigurationFormat` goes for the model's.
- A C# program can export, merge, redact and copy as a script does, in JSON.
- The modules' reference pages, examples and `about_Community.Zabbix*` topics follow; each changed example runs against
  the lab before it is committed.
- The parameter-name table in `A_parameter_name_has_one_type_across_the_modules` loses `Key`, `Port`, `InterfacePort` and
  `Timeout` once their types agree.

*Amended by [0025](0025-review-of-the-finished-shape.md) §7:* The cmdlet base classes are public with `private protected` constructors and machinery; only their parameters are API.

*Amended by [0039](0039-powershell-helpers-and-sessions.md):* One set of session commands serves agents, proxies and watches, and one `Register-ZbxProxyDataProvider` and `Register-ZbxProxyTaskHandler` both kinds of proxy.
