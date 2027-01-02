<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# The PowerShell modules: the contributor contract

This page is for contributors: the contracts the generated and hand-written cmdlets follow. The base classes are public,
since a public cmdlet needs an accessible base, but they are not a contract for other code: their constructors and the
members a command overrides or calls are `private protected`, so only the three modules derive from them (the agent and
proxy modules through `InternalsVisibleTo`), and only their parameters are public. To use the module, start with
[the PowerShell walk-through](../powershell/01-quickstart.md) and `Get-Help about_Community.Zabbix`.

The PowerShell surface is three modules ([ADR 0003](../adr/0003-powershell-module-split.md)), each a project whose build
output is its module folder:

| Module | Project | Cmdlets | What |
| --- | --- | --- | --- |
| `Community.Zabbix` | `src/Zabbix.PowerShell` (`Community.Zabbix.PowerShell.dll`) | 325 | the API (generated CRUD), the helpers that build an object's parts, connections, the commands every session shares, `Send-ZbxData` and `Get-ZbxAgentItem`, the server's diagnostics, history, watches, configuration documents, frontend page links (`Show-ZbxPage`); the shared infrastructure below |
| `Community.Zabbix.Agent` | `src/Zabbix.PowerShell.Agent` (`Community.Zabbix.PowerShell.Agent.dll`) | 9 | active and passive agent sessions, item handlers, agent-host provisioning |
| `Community.Zabbix.Proxy` | `src/Zabbix.PowerShell.Proxy` (`Community.Zabbix.PowerShell.Proxy.dll`) | 21 | active and passive proxy sessions, proxy protocol builders, the connector stream |

`Import-Module src/Zabbix.PowerShell/bin/Debug/net10.0/Community.Zabbix.psd1` (pwsh 7.6+, the first PowerShell on .NET 10); the siblings declare
`RequiredModules = Community.Zabbix`, pinned to its GUID and the same version in a release build and checked against the build at import in a prerelease (`ZabbixModuleFamily`); no command is hidden behind an experimental feature. Together the three export 355 cmdlets, each documented in its module's built MAML and in one reference page (built under each project's `obj/`, published by docfx).
`tools/Stage-ZbxModules.ps1` lays the three out as installed module folders (what the release publishes).
`src/Zabbix.PowerShell.Otlp` builds the module's OTLP export, which `Community.Zabbix`'s folder carries in `dependencies/`
and loads in a load context of the module's own ([Assembly isolation](#assembly-isolation)).

```powershell
Connect-ZbxServer https://zabbix.example/ -ApiToken (Read-Host -AsSecureString)
Get-ZbxHost 'web*' -First 10                                                        # a pattern (ignores case); a name is exact
Get-ZbxHost -Filter @{ limit = 5 }                                                  # binds to ZabbixHostGetParameters
Get-ZbxContext                                                                      # this runspace's connections
Set-ZbxContext dr                                                                   # make another connection the current one
```

## The contract a generated cmdlet fills in

Every command derives `ZabbixCmdlet` (the bridge) or `ZabbixServerCmdlet` (the bridge plus `-Connection` and the
runspace's current server). A command that speaks a framed protocol takes the TLS words from a wire base, so every one
has the same parameters: `ZabbixTlsCmdlet` (`-PskIdentity`, `-Psk`, `-Certificate`, `-CertificateKey`,
`-CertificateAuthority`, `-CertificateRevocationList`, `-ServerIssuer`, `-ServerSubject`; a listener adds `-TlsAccept`),
`ZabbixWireCmdlet` (those and `-Tls`, for a command with no connection), and `ZabbixServerWireCmdlet` (the same on a
`ZabbixServerCmdlet`, falling back to `Connect-ZbxServer`'s TLS words). The CRUD bases (`ZabbixGetCmdlet`, `ZabbixNewCmdlet`, `ZabbixSetCmdlet`,
`ZabbixRemoveCmdlet`, one file each) hold the behaviour; the generator emits only what depends on the entity —
the attributes (an attribute cannot take a type parameter), the SDK calls, and the entity's own reference filters.

**Get** — `ZabbixGetCmdlet<TEntity, TParameters>` uses `All` as the default set. The typed `-Id` parameter
binds there by property name so a piped record selects itself. The other sets include `ByName` (`-Name` sends exact names in one
`filter` as Zabbix stores them — where the get's filter refuses the name field, as `mfa.get`'s and
`userdirectory.get`'s do, in one `search` the module narrows to the exact names; a pattern in one `search` with
`searchWildcardsEnabled`, which ignores case; `*` and `?` are wildcards, brackets are literal, `[SupportsWildcards]`;
`ZabbixNamePattern`; a name with no wildcard that matches nothing is a non-terminating `ObjectNotFound`,
`ZabbixNameNotFound`, as `Get-Service` writes, while a pattern that matches nothing writes nothing — not under `-First`)
/ `ByFilter` (`-Filter TParameters`, the typed `*GetParameters`), and
`-SortField`/`-SortOrder`, a search parameter per field the get searches, and `-Include` (one `[ValidateSet]` of the get's
select options without `select`, each sent as `extend`; a field list goes through `-Filter`). A search parameter
(`Get-ZbxHost -Description '*prod*'`, `-IP 10.0.0.*`, `Get-ZbxItem -Key 'system.cpu.*'`) is a `string[]` of patterns with
`[SupportsWildcards]`, matched as `-like` matches text: the whole value, ignoring case. The server narrows first (a
field given one pattern goes into `search` with `searchWildcardsEnabled`; Zabbix ANDs a field's patterns, so a field
given several is matched here alone), and `ZabbixGetCmdlet` matches every object it returns (`ZabbixSearchTerm`). A
field of a list the object holds (a host's interfaces) selects that list. There is no hashtable `-Search` and no
`-SearchByAny`/`-StartSearch`/`-ExcludeSearch`/`-SearchWildcardsEnabled`: those are the wire's flags, and `-Filter`
still takes the whole `.get` selection. Paging is the engine's
`SupportsPaging`: `-First` is the most the command writes over the whole pipeline (no query is sent once it is reached),
`-Skip` passes over that many, and the server's `limit` is what the two still need; there is no `-Limit`. The
hand-written reads (`Get-ZbxTrend`, `Get-ZbxGraphItem`, `Get-ZbxTask`, `Get-ZbxHANode`,
`Get-ZbxQueue`) page the same way through `ZabbixServerCmdlet.Paging`. A parameter that only means something beside another one is
dynamic (`IDynamicParameters`, the cmdlet guidelines' pattern): `Set-ZbxHost`/`Set-ZbxTemplate -UnlinkTemplate` adds
`-Clear`, every batched command's `-BatchSize` adds `-ThrottleLimit`, and a session's `-BufferMode` adds `-BufferPath` (mandatory), `-MemoryBufferSize` and `-MemoryBufferAge` (`ZabbixCmdlet.AddDynamicParameters`,
one `RuntimeDefinedParameterDictionary` so a command's own and its base's compose). `-Clear` is described by `cmdlets.objects.<object>.templateUnlink` in the overlay. A dynamic
parameter has no syntax line of its own, so its help is in the description of the parameter that adds it. A `.get` that takes a time window gets
`-From`/`-Till` (`DateTimeOffset`: a date, Unix seconds or `clock.ns` text), and one that takes history's value type gets
`-ValueType` (a piped item's `ValueType` binds), so `Get-ZbxItem | Get-ZbxHistory` reads each item's
own table (`Get-ZbxHistory`, `-Trend`, `-Event`, `-Problem`, `-Alert`, `-AuditLog`). A count is the engine's
`-IncludeTotalCount` (`-First 0` writes the count alone), which calls the client's `LongCountAsync` with the same
parameters; where the command still matches names or search patterns itself, the server's count is an upper bound and is
written as an estimate. There is no `-CountOutput`: one parameter set writes one type (`OutputType`). The generated class
(simplified: the real one also emits the search parameters and the entity's reference filters):

```csharp
[Cmdlet(VerbsCommon.Get, "ZbxHostGroup", DefaultParameterSetName = ZabbixParameterSets.All)]
[OutputType(typeof(ZabbixHostGroup))]
public sealed class GetZbxHostGroupCommand
    : ZabbixGetCmdlet<ZabbixHostGroup, ZabbixHostGroupGetParameters>
{
    /// <summary>
    /// The objects' names, each exact; <c>*</c> and <c>?</c> are wildcards, brackets are literal.
    /// </summary>
    [Parameter(Mandatory = true, Position = 0, ParameterSetName = ZabbixParameterSets.ByName)]
    [SupportsWildcards]
    [ZabbixCompleter<ZabbixHostGroup>]
    public override string[]? Name { get; set; }

    /// <inheritdoc/>
    protected override void Query(ZabbixClient client, ZabbixHostGroupGetParameters parameters)
        => WriteAll(
            cancellationToken => client.HostGroups.ListAsync(parameters, cancellationToken),
            parameters);
}
```

`WriteAll` takes the call as a function of the stop token (never a started `Task`: the call must start after the lease is taken and with the command's pipeline current, so its log records and its error answer are this command's), whether it answers a `Task<IReadOnlyList<T>>` or an `IAsyncEnumerable<T>`, so the line above compiles
against either shape of the entity client.

**Set / Remove: which objects** — both derive `ZabbixTargetCmdlet<TEntity>` (`ZabbixTargetCmdlet.cs`), and so do the
hand-written commands that act on the objects they are given (`Enable-`/`Disable-ZbxHost`, `Copy-ZbxHost`,
`Copy-ZbxTemplate`, `Clear-ZbxHistory`, `Confirm-ZbxProblem`, `Invoke-ZbxCheckNow`, the two propagations,
`Invoke-ZbxUserProvision`, `Reset-ZbxUserTotp`, `Unblock-ZbxUser`, `Sync-ZbxProxyConfig`, `Set-`/`Remove-ZbxHttpTest`).
`Set-`, `Remove-`, `Enable-`/`Disable-ZbxHost`, `Unblock-ZbxUser`, `Reset-ZbxUserTotp`, `Invoke-ZbxUserProvision`,
`Clear-ZbxHistory`, `Invoke-ZbxCheckNow` and `Confirm-ZbxProblem` derive `ZabbixBatchedTargetCmdlet<TEntity>`, so each takes
`-BatchSize`, `-ThrottleLimit` and `-FailurePolicy` and changes its objects through `ChangeInBatches` (the SDK's batch
runner): `Gather` in `ProcessRecord` holds the objects and sends a full round as it arrives, `Release` in `EndProcessing`
sends the rest, and `ConfirmAndChange` resolves, confirms and sends one round. `New-` and the relationship commands
(`Add-`/`Remove-ZbxHostGroupMember`, `Add-`/`Remove-ZbxHostTemplate`, `Add-`/`Remove-ZbxTag`), which are not told
their objects this way, take the same three parameters from `ZabbixBatchedCmdlet` and send through the clients' batched
calls (`CreateAsync`, `MassAddAsync`/`MassRemoveAsync`, `UpdateAsync` with options). The base says which objects in `Get-`'s shape: three parameter sets, `-Name` (`ByName`, position 0: exact, as Zabbix stores it, one object per
name, a name two objects share is `ZabbixReferenceAmbiguous`; patterns go through `Get- … |`), `-Id` (`ById`, `ulong[]`,
the type `Get-`'s `-Id` has) and the pipeline (`Pipeline`, the default), where a hidden `-InputObject <PSObject[]>`, the
only by-value parameter in every set, routes each piped object as `ZabbixReference<T>.TryFrom` reads it: the object, a
decimal id or an integer, any other text a name, a record carrying the object's id by its own name, else its `Name`.
A piped object that names none is the binder's own `InputObjectNotBound`, and a piped Zabbix record keeps only what is
its own of what it bound by property name (`ZabbixPipedRecord.DropForeign`). Only one of the three may say it: a
pipeline beside `-Name` or `-Id` is one terminating `ZabbixTargetConflict` (on a `Set-`, pointing at `-NewName`), and a
command given none is one terminating `ZabbixTargetMissing`. `-Name` refuses a number or an object at binding
(`ZabbixNameAttribute`, on `Get-`'s `-Name` too): `Remove-ZbxHost 10084` points at `-Id`. An object no name identifies
(a host interface, a frontend module, a problem) has no `ByName` set, and its `-Id` is positional (`Confirm-ZbxProblem
501`; a piped event is its problem, `ZabbixTargetCmdlet.Equivalent`). A web scenario's name is unique on its host only,
so a name two hosts' scenarios share is `ZabbixReferenceAmbiguous`. A relationship command, whose noun is not the object
passed, names that object for what it is: `Add-`/`Remove-ZbxHostGroupMember -Member`, `Add-`/`Remove-ZbxHostTemplate
-Host` and `Add-`/`Remove-ZbxTag -Host` (the property `HostReference`) take a by-value `ZabbixReference<ZabbixHost>[]` at
position 0 (the tag commands: named), as `Add-LocalGroupMember -Member` takes its members, and take nothing by property
name.

**Remove** — `ZabbixRemoveCmdlet<TEntity>` gathers the references, resolves every name in one `.get`,
confirms per object with `ShouldProcess` alone (`ConfirmImpact.High`, so it asks at the default `$ConfirmPreference`;
[docs/design/decisions.md](decisions.md)), and deletes in one call. That call is one transaction, so when the server
refuses it for one of its objects (an id it doesn't know, a validation or database refusal), one call per object deletes
the rest and the refused one is its own error (`ChangeEach`, which **Set** shares). `-Force` skips that prompt, so a
script or a host that cannot prompt can delete, but never overrides `-WhatIf` or an explicit `-Confirm`
(`ShouldProcessUnlessForced`):

```csharp
[Cmdlet(
    VerbsCommon.Remove,
    "ZbxHost",
    DefaultParameterSetName = ZabbixParameterSets.Pipeline,
    SupportsShouldProcess = true,
    ConfirmImpact = ConfirmImpact.High)]
public sealed class RemoveHostCommand : ZabbixRemoveCmdlet<ZabbixHost>
{
    /// <summary>
    /// The hosts to delete, by name: exact, as Zabbix stores it, with no wildcards.
    /// </summary>
    [Parameter(Mandatory = true, Position = 0, ParameterSetName = ZabbixParameterSets.ByName)]
    [ZabbixName]
    [ValidateNotNullOrWhiteSpace]
    [ZabbixCompleter<ZabbixHost>]
    public override string[]? Name { get; set; }

    /// <summary>The hosts to delete, by id.</summary>
    [Parameter(Mandatory = true, ParameterSetName = ZabbixParameterSets.ById)]
    [ZabbixId]
    [ValidateRange(ValidateRangeKind.Positive)]
    public override ulong[]? Id { get; set; }

    /// <inheritdoc/>
    protected override Task DeleteAsync(
        ZabbixClient client,
        IReadOnlyList<ulong> ids,
        CancellationToken cancellationToken)
        => client.Hosts.DeleteAsync(ids, cancellationToken);
}
```

**New / Set** — derive `ZabbixNewCmdlet<TEntity>` / `ZabbixSetCmdlet<TEntity, TRequest>`
(`ZabbixNewCmdlet.cs`, `ZabbixSetCmdlet.cs`); one `[Parameter]` per request-record property (the generator reads the
`*CreateRequest`/`*UpdateRequest` record: a field the API requires unconditionally is `Mandatory` in a `New-`'s default
set, `Fields`, and optional in its `AdditionalProperty` set, where `-AdditionalProperty` is mandatory and may carry it,
checked once it is merged (`ZabbixRequiredFieldMissing`). `New-ZbxUserMacro` selects a set by scope alone.
Both `Fields` and `Global` accept `-AdditionalProperty` and validate the merged fields per row.
A `Set-` changes only what it is given, so none of its fields is mandatory. A reference to other objects → `ZabbixReference<T>[]` with `[ZabbixReference<T>]` + `[ZabbixCompleter<T>]`;
an id field of an object a name identifies on the whole server (`cmdlets.globalNames`: a proxy, a role, a user group) →
one `ZabbixReference<T>` named for the object, its id's name kept as the alias the pipeline binds (`-Proxy`, alias
`ProxyId`), and the owner a `New-` creates on is `-Host` (alias `HostId`, the property `HostReference`, as `-Host` would
hide `PSCmdlet.Host`) with `-Template` (alias `TemplateId`) beside it where a template can own the object, one of the two
required; the interface an item, a discovery rule or a prototype of either is polled through is `-Interface` (alias
`InterfaceId`), an id or the interface and never a name, which an interface lacks, and a `New-` on a host without it
takes the host's main interface of the type the item's type needs (`ZabbixMainInterface`); an object whose names repeat
across hosts (`-ValueMapId`, `-MasterItemId`), a builder's id, and a field whose reference name another of its request's
fields takes stay ids, unless the description names the reference (`cmdlets.objects.<object>.referenceNames`: a dashboard's, a map's
and a report's owner is `-Owner`, the frontend's label, beside the `-User` they are shared with); a secret — a name
ending in `password`, `passwd`, `passphrase`, `secret`, `apikey`, `psk`, `token`, `private_key` or `community` (an
SNMP community), so not a PSK identity, a token URL or an SSH check's key file name (`privatekey`) — → `SecureString`; and a user name and password
pair (`cmdlets.objects.<object>.credentials`) is also one `PSCredential` with `[Credential]` (`-Credential`,
`-IpmiCredential`, `-BindCredential`), given instead of the pair, never beside either half (`ZabbixCredentialConflict`),
the pair staying for a change of one of the two.
On a `Set-` the object's own name field is `-NewName`, named only (`Rename-Item`'s word; `-Name` says which objects to
change, as on `Get-`). The generated class supplies `CreateAsync` (New) or `BuildRequest` and `UpdateAsync` (Set), resolving each reference
field all or nothing (`ResolveFieldAsync`: a name that does not resolve stops that record with a
`ZabbixParameterException` and sends nothing, because a request's list REPLACES the object's). Both
bases confirm with `ShouldProcessUnlessForced` (`ConfirmImpact.Medium`; `-Force` skips a prompt a lowered
`$ConfirmPreference` would raise) and run the call with `TryRun`. **New** builds each piped record's request from
that record's own bound values and holds it; the held requests go to the client's batched `CreateAsync` as **Set**'s
and **Remove**'s do (`ZabbixBatchedCmdlet`: one `.create` when the input ends, or a round of `-BatchSize` as it arrives,
a refused call bisected unless `-ErrorAction Stop`, a refused record's error named as its confirmation was), and the
created objects are read back in one `.get` and written in the order of the records, so it has no `-PassThru`; when a
call after `.create` answered fails, the error names the created ids (its target and its message), because those
objects exist. **Set** is a
sink: it builds each piped record's request from that record's own bound values, updates in one call (one call per
object when the server refuses that batch for one of them, as **Remove** deletes), and writes nothing unless
`-PassThru`, which reads the changed objects back in one `.get` and writes them (Microsoft Learn, "Support the PassThru
Parameter").

**Names** — a generated parameter is named after its record property, and both after the wire field's words
(`schema/words.json`, `src/Zabbix.Generator/ZabbixNames.cs`: `sortorder` → `-SortOrder`, `opmessage_grp` →
`-OperationMessageGroup`); the mechanical spelling is not kept as an alias. An alias
is kept only where it binds what a name cannot: `-Id` on a hand-written command's own object parameter where it has no
`-Id` of its own (`Show-ZbxPage -InputObject`, `Invoke-ZbxScript -Script`; a command that acts on the objects it is
given takes a real `-Id`, as `Get-` does); the piped object's own id property on a filter, an owner or a reference to
one object (`-HostId` on `Get-ZbxItem -Host`, `-TemplateId` on a `New-` that creates on a host or template, `-ProxyId`
on `-Proxy`), so `Get-ZbxHost | Get-ZbxItem` binds by property name; and PowerShell's own path aliases (`-PSPath`,
`-LP`). A field
that would be named `-Host` (hiding `PSCmdlet.Host`) takes a name of its own — `-Name` for the technical name on host,
host prototype and template create requests (the visible name is `-DisplayName`), `-LdapHost` on user directories,
`-HostReference` on `Get-` filters — and keeps `-Host` as its alias; a `Set-`'s `-NewName` takes none, since `-Host`
would read as the host to change.

**Entity shape** — each entity is registered once in `ZabbixEntities` (`ZabbixEntityShape.Create`: API name, id and name fields,
and its selections). A selection is the SDK's typed query over the entity's own client, as an application writes it
([ADR 0032](../adr/0032-typed-linq-query.md), section 8): by id `where.HostId.In(ids)`, by name `where.HostName.In(names)`, by
pattern `where.HostName.Like(pattern)`. An entity whose get's filter refuses the name (`mfa.get`, `userdirectory.get`) has no
condition by name: its name is searched and compared exactly in the module. The shape turns a name into an id, and completion
and every generated `Get-` select through it, so the typed client's version gate refuses a method the server does not have before
anything is sent. The generator emits the table. A hand-written command reads with a query of its own; `QueryUseTests` refuses a
get's parameters written by hand.

Rules every command follows (the bases enforce them; `ModuleShapeTests` checks the rest by reflection):
- all I/O goes through `TryRun`/`WriteAll` with `StopToken`; nothing calls `WriteObject` off the pipeline thread;
- a secret parameter is `SecureString` or `PSCredential`, never positional (`A_secret_is_never_a_positional_string`);
- a change confirms through `ShouldProcessUnlessForced` (`-Force` skips the prompt, never `-WhatIf` or an explicit
  `-Confirm`), once per resolved object and named by it (`host 'web-01' (10084)`: resolve with `ResolveTargetsAsync`,
  confirm with `Confirmed`, or both at once with `TryConfirm`, then one call; the action names the kind of change,
  `Remove host`, never a bare `Remove` — `SourceConformanceTests`), so `ConfirmImpact` alone decides whether it prompts by
  default; only a genuinely dangerous extra step takes the second question, `ShouldChange` (`Clear-ZbxHistory`, an
  import whose rules delete what the document does not name); nothing touches
  `$ConfirmPreference` (`ModuleShapeTests.Every_state_changing_verb_supports_ShouldProcess`,
  `Every_high_impact_cmdlet_has_Force`);
- the verb is a `Verbs*` constant, the noun starts with `Zbx`;
- the manifest lists exactly the compiled cmdlets and aliases (`The_manifest_exports_exactly_the_compiled_cmdlets`);
- no command or parameter carries PowerShell's `[Experimental]`
  (`ModuleShapeTests.No_command_or_parameter_is_an_experimental_feature`, ADR 0003);
- a sibling module (`Community.Zabbix.Agent`, `Community.Zabbix.Proxy`) uses this assembly's infrastructure through `InternalsVisibleTo`;
  what is not a cmdlet, a type a cmdlet takes or writes, or a type a `.ps1xml` names is `internal`.

**Manifest** — `CmdletsToExport`/`AliasesToExport` are never hand-edited. The three module projects share one build,
`../Zabbix.PowerShell.Module.targets` (each sets `ZabbixModuleName`; this one also `ZabbixModuleGeneratedCmdlets` and
`ZabbixModuleTypesFromSchema`). Its `ZabbixGenerateManifest` target (after `CoreCompile`) runs HelpGen's
`ZabbixWriteManifestExportsTask`, which reads every `[Cmdlet]` class and its own `[Alias]` attributes from the source's
Roslyn syntax tree (`CommandSourceParser`, the reader the help is built from) — from `Commands/*.cs` and the
generator's own output (`EmitCompilerGeneratedFiles` writes it to `obj/generated/**/*.g.cs`, the same "generator
output is a build artifact" move `Zabbix.Sdk.csproj`'s `ZabbixApiJsonContext` target makes) — rather than a reflection
load of the assembly the same `Build` is producing (which would lock the file). The checked-in `Community.Zabbix.psd1` beside
this file is the template (both arrays empty); the target writes the completed manifest to
`obj/<configuration>/net10.0/module/Community.Zabbix.psd1`, which joins the project's `None` items before the output copy, so the
module folder and every referencing project's output (the transitive copy is how `Zabbix.PowerShell.Tests` gets its
own) carry it. Nothing generated is committed (`docs/adr/0004-conventions.md`).

**Help** — `en-US/Community.Zabbix.PowerShell.dll-Help.xml` (MAML) is built the same way the manifest is: never
hand-edited, and generated at every build from the same XML doc comments already on every cmdlet class and property
(`<para type="synopsis"/"description">` on the class, `<summary>` on each parameter — the same convention the
generator's own emitted cmdlets follow) rather than a second, hand-maintained Markdown/help tree. The
`ZabbixBuildHelp` target (`../Zabbix.PowerShell.Module.targets`, after `CoreCompile`; one
`en-US/<assembly>.dll-Help.xml` and one `reference/` per module) hands `Commands/*.cs`,
the generator's `obj/generated/**/*.g.cs`, and the cmdlet base classes (`ZabbixServerCmdlet.cs`,
`ZabbixGetCmdlet.cs`/`ZabbixNewCmdlet.cs`/`ZabbixSetCmdlet.cs`/`ZabbixRemoveCmdlet.cs`, `ZabbixSingletonGetCmdlet.cs`/`ZabbixSingletonSetCmdlet.cs` — inherited parameters like `-Connection`, `-Id`/`-Filter`,
`-Force` that a derived `[Cmdlet]` class never redeclares) to `Zabbix.PowerShell.HelpGen`'s `ZabbixBuildHelpTask`
(`tools/Zabbix.PowerShell.HelpGen/`), an MSBuild task that reads that source through the same Roslyn syntax tree
the manifest task does (never a reflection load of the assembly the same `Build` is
producing, which would lock the file; see the comment on `Zabbix.PowerShell.HelpGen.csproj`). PlatyPS is not the MAML
generator here because its Markdown comes from `Get-Help` against the *live* module, so it never sees a C# XML doc
comment on a cmdlet with no help yet ([docs/design/decisions.md](decisions.md)). The words a user
reads come from two seams, never a template:

- **A hand-written command** takes its synopsis and description from its class's doc comment, and its help script,
  `Examples/<Verb-Noun>.ps1`, can replace them with PowerShell's own comment-based help block (`<# .SYNOPSIS ...
  .DESCRIPTION ... #>`, read by HelpGen's `HelpScriptParser`; any other keyword fails the build), so the user text is
  written and reviewed apart from the command's C#. The script's `#region` blocks are the examples: the leading `#` lines
  are the remarks (a wrapped comment is one paragraph, a bare `#` starts the next) and the rest is the code. The
  statements outside the regions are part of the help too: what stands before the first region is the setup the page
  prints under "Before you run the examples", what stands between two regions is the next example's own setup ("Before
  this example, run:"), and what stands after the last region is the page's "Clean up". `tools/Test-ZbxHelpExamples.ps1`
  runs the file whole against a live server, so the help shows exactly what the run needed. Every hand-written command
  has one: 234 help scripts across the three modules.
- **A generated command** gets its synopsis, description and examples from `Zabbix.Generator`
  (`ZabbixCmdletEmitter.Help.cs`), written as the class's doc comment (`<para type="synopsis">`,
  `<para type="description">`, `<example title="..."><code>...</code><para>...</para></example>`). They are composed from
  the API object's help words in `schema/overlay.json` (`objects.<object>.help`, carried into `schema/zabbix-api.json`):
  `noun` and `plural`, a `role` clause, a realistic `sample` name, and the `create`/`createSetup` and `change` arguments
  of its examples, with `find`/`found` for an object without a name. The rules: Get gets *the {plural} {role}*, New
  creates *{a noun}*, Set changes *{a noun}*, Remove removes *{plural}*, a builder builds *{a noun}* for the owner
  parameters that take it; a description opens with the object's own sentence (`objects.<object>.summary`) and then
  says which API method runs, how the command selects or what it requires, what it writes and what it needs. An example
  names only the command's own parameters and values from the object's domain (web-01, Linux servers, 10.0.0.5,
  system.cpu.util): Get by name, by its owner (`-Host 'web-01'`) and with `-Filter`; New with every field the server
  requires (an enumeration's first member or a referenced object's sample name fills one the data leaves out, and a
  command whose required fields the data cannot fill gets no example), piped from `Get-ZbxHost` when the object lives
  on a host; Set changing a meaningful field (never an id, a uuid or a name the data did not choose) and again with
  `-PassThru`; Remove piped from a Get with `-Confirm:$false`, and a preview with `-WhatIf`. A help script replaces
  the generated examples for the major commands. The same task writes every generated example, shown or replaced, to
  `obj/<configuration>/net10.0/examples/generated-examples.json` (`GeneratedExamples`), and
  `tools/Test-ZbxHelpExamples.ps1` runs each shown one against a live server, from its fixtures (`tools/Test-ZbxHelpExamples.Fixtures.ps1`), after the example
  that creates the object it works on; an example the server cannot run is marked with its reason in the overlay
  (`objects.<object>.help.notRun`).

Beside the sources and the help scripts, the task takes three inputs that a contributor edits
(`ZabbixBuildHelp` in `../Zabbix.PowerShell.Module.targets` names them):

- **`CommandGroups.json`, in each module's project folder**, says under which task the reference index
  (`docs/reference/<module>/README.md`, "Commands by task") lists a command: a list of groups, each a `title`, a one-sentence
  `summary`, the `nouns` whose every verb is in the group, and single `commands` that belong elsewhere than their noun. A new
  command whose noun is in a group needs nothing. A new noun goes into the group a reader would look for it in. A command in no
  group, a group entry that names no command, and a command or noun in two groups each fail the build (`CommandGroups`).
- **`tools/Test-ZbxHelpExamples.Fixtures.ps1`, the example objects**: the few hosts, groups and items any example may name
  without creating them. Its first region creates them and its second removes them. The live run executes the first before
  each help script, the index prints both under "Example objects", and `about_Community.Zabbix_Examples` carries the same text
  (`HelpTests` holds the two together). Each command page names the example objects its examples use (`ExampleObjects`). Add an
  object here only when many commands' examples need it; anything else is setup in the command's own help script.
- **`schema/zabbix-api.json`, for the module with generated commands**: an object's `help.sample` is the name its generated
  examples use, so a page can say which other command's example creates the object its examples work on, and `help.liveSetup`
  (from `objects.<object>.help` in `schema/overlay.json`) holds the statements a generated command's examples need first.

So a new command needs, in this order: its noun or name in the module's `CommandGroups.json`; a help script whose examples run
from top to bottom on a server that holds only the example objects, with whatever else they need written as statements ahead of
the region that needs them, and whatever they leave behind removed after the last region; and nothing else. A build shows the
result in the command's page, and `tests/lab/live.sh examples` runs it.

A dynamic parameter (`IDynamicParameters`) is documented from the source as a static one is. `CommandSourceParser` finds every
`dynamic.Add(name, DynamicParameter(name, typeof(T), ...))` of a command's class chain (`mandatory: true` makes it a required one), describes the parameter by the `<summary>`
of the member of that name in the same class, and reads from the `if` conditions around the call which parameters add it. The
help then says "This is a dynamic parameter: the command has it only when -BatchSize is given", the syntax shows it straight
after the parameter that adds it, and the page's table has a `Dynamic` row. A dynamic parameter with no such member, or whose
condition names nothing the reader can give, fails the build (`CmdletDoc.DynamicParameterProblems`).

A command left with no example from either seam fails the build. The help is written like the manifest: to
`obj/<configuration>/net10.0/module/en-US/`, copied into the module folder, and only when its content changed, so a
build that changes no command leaves the help's timestamps alone. The HelpGen tasks run through
`TaskFactory="TaskHostFactory"`: in a task host process that exits with the task, so a reused MSBuild node never holds
`Zabbix.PowerShell.HelpGen.dll` locked against its next build.
`HelpGenTests` pins the reader, the help-script parser and the MAML writer on a checked-in sample (`HelpGenSample/`, a
golden MAML file). `tests/Zabbix.PowerShell.Tests/HelpTests.cs` is the gate: every exported cmdlet has a real synopsis,
a description, every non-common parameter documented but a hidden one, which no help shows, and at least one example,
checked against the built MAML directly and through `Get-Help` in a real runspace. `HelpQualityTests` holds the text to Microsoft's cmdlet-help voice: no
synopsis is a template ("Gets action objects.") and each is one sentence starting with a verb in the third person; every
description differs from its synopsis and has two to five sentences; no example carries a placeholder (`'<name>'`,
`value1`) or a wrong article ("a action"); every command has an example whose remark is a sentence; and every
hand-written command has a help script, counted above.

The task also reads each property's `[Parameter]` uses per set (position, mandatory, pipeline by
value and by property name, `DontShow`), `[SupportsWildcards]`, `[OutputType]` and the `[Cmdlet]`'s default set and
`SupportsShouldProcess`: the MAML has **one syntax line per parameter set** (the default first, `-WhatIf`/`-Confirm`
where supported) with typed values, positions, pipeline input and globbing, INPUTS and OUTPUTS, and an "Online
Version" link. A parameter whose every `[Parameter]` says `DontShow` (the `-InputObject` a `Get-`, `New-`, `Set-` or
`Remove-` takes piped objects through) is hidden from the user, so no syntax line, parameter entry or input type
names it. The same run writes **one Markdown reference page per command** (PlatyPS's section order) into
`docs/reference/<module>/` (325, 9 and 21 pages, each folder with its `README.md` index), committed so it reads on GitHub;
docfx publishes it as `reference/<module>/`, the page `Get-Help <cmdlet> -Online` opens.
Seven `about_` topics ship in `en-US/`: `about_Community.Zabbix` (the module in one page), `about_Community.Zabbix_Sessions`,
`about_Community.Zabbix_Properties`, `about_Community.Zabbix_Pipeline`, `about_Community.Zabbix_Filters`,
`about_Community.Zabbix_ErrorHandling`, and `about_Community.Zabbix_Examples` (how to run the examples: the connection, the
example objects, a page's own setup and clean-up); the modules Community.Zabbix.Agent and Community.Zabbix.Proxy each ship their
own, `about_Community.Zabbix.Agent` and `about_Community.Zabbix.Proxy`, in their `en-US/`, and their commands' help links to it
(`ZabbixHelpConceptTopic`). A parameter's help is its `<summary>` only and a command's its synopsis/description
paragraphs; maintainers' notes go in `<remarks>`. `HelpTests` pins the syntax to the engine's own
`CommandInfo`, binds every example with `StaticParameterBinder`, and finds every `about_` topic and the online page.

**Views** — Every view is for a person, and the object keeps everything else ([ADR 0031](../adr/0031-human-centred-views.md)).
`Community.Zabbix.format.ps1xml` is generated beside `Community.Zabbix.types.ps1xml` by the same target
(`ZabbixTypesEmitter.GenerateFormat`): a table, list and wide view per read record, its name first, then up to five
fields an administrator reads, chosen record by record in the reviewed `view` of `schema/overlay.json` (the description
where that matters more than the rest, and what the frontend's list shows), else by the rule over its fields; `clock` as
local time and an item's last value with its units. A record that belongs to another object names it: the read selects the
object's id and names (`ZabbixEntityShape.ForView`), and where the `.get` has no such select, `ZabbixRowNames` looks the names
up, one call for each page, and adds `Hosts`, `ItemName` or `UserName` to the row.
A one-document record such as `Get-ZbxSetting` gets a list view alone. No view shows an id, a list of
ids, a uuid, a hash, a secret or raw JSON (`ZabbixTypesEmitter.IsMachineData`); `$host.HostId`, `Select-Object HostId`
and `Format-List *` still read them. A nested record with no name prints, inside its parent's list, as the first fields
its table shows (`{192.0.2.10 10050}`), not its id. `Zabbix.PowerShell.format.ps1xml` is hand-written for the module's
own output types (connections, the context, sessions, watches, the server protocol's answers), and each sibling module
ships its own. Where the server keys a row by id, the command puts the name beside it: `Get-ZbxQueue`'s `Proxy`,
`Item` and `Host`, `Get-ZbxServerStatus`'s `Proxy`. The manifests load them (`FormatsToProcess`).
`ZabbixFormatPs1XmlTests` checks the regeneration, that every type a command writes has a view, and that no view, generated or
hand-written, shows machine data.

## Terminating or not

A failure is one `ErrorRecord` (`ZabbixErrors`: the id names the kind, the category is read from it). Whether it ends
the command is decided by what failed, never by the command's mood; `SourceConformanceTests` finds every
`ThrowTerminatingError` and checks its type is in this table, and that no pipeline method throws past it.

| What failed | Record | Ends the command |
| --- | --- | --- |
| No connection in the runspace (`ZabbixServerCmdlet.BeginProcessing`) | `ZabbixNotConnected` | yes |
| A binding: a parameter set, a validation, a transformation (`ZabbixReferenceAttribute`, `ulong`) | the engine's (`AmbiguousParameterSet`, `MissingMandatoryParameter`, `ParameterArgumentTransformationError`, …) | yes |
| A usage the command checks after binding: `Confirm-ZbxProblem` changes Zabbix refuses in one update (`-Suppress` with `-Unsuppress`, `-Close` with a suppression) or no change at all | `ZabbixParameterInvalid` | yes |
| A reference filter written with `$null`, an empty name or `0`, which names nothing and read as not given would read every object (`ZabbixGetCmdlet.BeginProcessing`, `GetZbxTrendCommand`, `GetZbxHttpTestCommand`); a piped row whose id names nothing is the engine's `InputObjectNotBound`, the row's alone | `ZabbixReferenceEmpty` | yes |
| A command that acts on the objects it is given (a `Set-`, a `Remove-`, `Disable-ZbxHost`) told which objects twice (a pipeline beside `-Name` or `-Id`) or not at all (`ZabbixTargetCmdlet.BeginProcessing`, before the connection is needed) | `ZabbixTargetConflict`, `ZabbixTargetMissing` | yes |
| Objects a `-FailurePolicy Stop` run did not send, because an earlier batch was refused (`ZabbixServerCmdlet.ChangeInBatches`; in this round or a later one) | `ZabbixBatchNotSent` (`OperationStopped`, target the ids) | no: nothing more is sent |
| A piped object that names no object of such a command's kind (`ZabbixTargetCmdlet`: an item piped to `Remove-ZbxHost`, a hashtable, `0`, `$null`), or nothing `Export-ZbxConfiguration` exports | the engine's `InputObjectNotBound` | no: the next piped object goes on |
| A credential given beside either half of the user name and password it stands for (`-Credential` with `-UserName`), or a secret of a list's elements given with no element to take it (`-SnmpCommunity` with no SNMPv1 or SNMPv2c check, `-Snmpv3AuthenticationPassphrase` with no SNMPv3 check in `-Check`) | `ZabbixCredentialConflict`, `ZabbixSecretUnused` | no: that record's change is not sent |
| `Connect-ZbxServer` cannot connect (`ConnectZbxServerCommand`), or cannot use its TLS words (a certificate file it cannot read) | the failure's kind | yes |
| `Connect-ZbxServer` given a credential for plain `http` to another host, without `-AllowUnencryptedCredential` (`ConnectZbxServerCommand`) | `ZabbixCredentialInClear` | yes |
| The server refuses `Connect-ZbxServer`'s token or password: an operation's failure a command ends on (`ZabbixCmdlet.Terminating`) | `ZabbixApi.SessionTerminated`, `ZabbixApi.NotAuthorized`, `ZabbixApi.TokenExpired`, `ZabbixApi.LoginFailed` (`AuthenticationError`) | yes: nothing is added |
| TLS words without a mode to choose: a key and a certificate without `-Tls` (`ZabbixWireCmdlet`, `ZabbixServerWireCmdlet`) | `ZabbixTlsModeAmbiguous` | yes |
| A second confirmation a host cannot prompt for (`ZabbixCmdlet.ShouldChange`) | `ZabbixConfirmationUnavailable` | yes |
| `Enable-ZbxTelemetry` given an endpoint that isn't an absolute `http` or `https` URI, or another endpoint while connections or sessions still export (`EnableZbxTelemetryCommand`) | `ZabbixTelemetryInvalid`, `ZabbixTelemetryInUse` | yes: the setting is unchanged |
| `Test-ZbxAgentItem -Session` names no running session (`ZabbixSessionAttribute`; a `Test-` otherwise writes its finding, never an error) | the engine's (`ParameterArgumentTransformationError`) | yes |
| An argument a session start cannot use, said before it asks for confirmation: a pre-shared key identity without its key or `-Tls Psk` without one, `-Plugin` without `-PluginPath`, `-HostMetadata` with `-HostMetadataItem` (`ZabbixAgentSessionCommand`, `StartZbxPassiveProxyCommand`, `ZabbixWireCmdlet`); `New-ZbxProxyTaskResult -Failed` without `-Info` (`NewZbxProxyTaskResultCommand`) | `ZabbixPskMissing`, `ZabbixPskIdentityMissing`, `ZabbixPluginPathMissing`, `ZabbixHostMetadataAmbiguous`, `ZabbixHostMetadataItemNeedsNoWait`, `ZabbixProxyTaskResultInfoMissing` | yes |
| `New-ZbxImportRule` given a kind of object an import has no such rule for (`NewZbxImportRuleCommand`) | `ZabbixImportRuleNotSupported` | yes |
| A session start that fails as an operation: the name is in use, the SDK's options refuse a value (said in the command's parameters), the server is not reached, or `Start-ZbxActiveAgent`/`Start-ZbxActiveProxy` waited `-Timeout` with no first answer and stopped what they started | `ZabbixAgentNameInUse`, `ZabbixParameterInvalid`, the failure's kind, `ZabbixAgentStartTimeout`, `ZabbixActiveProxyStartTimeout` (`OperationTimeout`) | no: no session is kept |
| A session name no session has, on a command that takes names (`Stop-`, `Set-`, `Wait-`, the log commands), or a registration to take back that was never made (`Unregister-`) | `ZabbixSessionNotFound`, `ZabbixActiveProxyNotFound` (`Set-ZbxActiveProxy`), `ZabbixAgentHandlerNotFound`, `ZabbixProxyHandlerNotFound` (`ObjectNotFound`) | no: the other names go on |
| The API refuses a call, a request fails, a connection closed under the call | `ZabbixApi.<Kind>`, the exception's `error.type` | no: the next object goes on |
| A reference or a `-Name` that matches nothing, or several | `ZabbixReferenceNotFound`, `ZabbixNameNotFound`, `ZabbixReferenceAmbiguous` | no |
| A document file that cannot be read or written (`ZabbixDocumentFile`) | `ZabbixFileNotFound`, `ZabbixFileAmbiguous`, `ZabbixFileExists`, `ZabbixFileReadFailed`, `ZabbixFileWriteFailed` | no (`Test-ZbxConfiguration` reports it as its finding) |
| An export whose secrets cannot be found (`ZabbixDocumentSecrets`: a document it cannot read, or YAML that holds a secret inside a flow collection), unless `-Unredacted` takes it as the server wrote it | `ZabbixConfigurationUnredactable` | no: nothing is written |
| A document to import that holds a redacted secret (`***REDACTED***`, `ZabbixDocumentSecrets.Redacted`), unless `-AllowRedacted` imports it as it is | `ZabbixConfigurationRedacted` | no: that document is not sent, and the next goes on |
| A stop: Ctrl+C, `Select-Object -First` | `PipelineStoppedException`, not an error | — |

`-ErrorAction Stop` makes any of them terminating, as everywhere in PowerShell.

## The modules on the SDK's public API

The modules use the SDK as an application does, so whatever a script does, a C# program does with the same calls:

- **A connection** is `AddZabbixClient(name).WithEndpoint(…).WithCredential(…)` in the connection's own container, with
  `-SkipCertificateCheck`, `-TimeoutSec` and `-Proxy` applied through `ConfigureHttpClientBuilder` and `WithTimeout`.
  The `sid` of `ZabbixWireClient` logs in through the keyed `IZabbixTransport` that `AddZabbixClient` registers under the name,
  the seam the register records for it (decisions.md, "One raw door"); nothing registers the transport unkeyed.
- **A configuration document** is the SDK's `ZabbixConfigurationDocument` in JSON: `Export-ZbxConfiguration` merges a
  batched JSON export and redacts it with it, `Copy-ZbxHost` and `Copy-ZbxTemplate` call the SDK's
  copy, `ZabbixHostResource.CopyAsync` and `ZabbixTemplateClient.CopyAsync`, with `CopyRules` or, under `-Force`,
  `OverwriteCopyRules`, and refuse a second source for one `-NewName` (`ZabbixCopyNeedsOneSource`), and the trapper a sender finds is `ZabbixClient.GetTrapperNodesAsync`. `-Format` is the model's
  `ZabbixConfigurationFormat`. YAML and XML stay at the module's edge, carried as the server wrote them, since the SDK
  reads neither (ADR 0023, section 2).
- **A method no generated client names** goes through `ZabbixClient.SendAsync` with the SDK's JSON contract
  (`ZabbixJson.Options`, which `ZabbixContracts` looks up). A name, a completion and a read-back by id after `New-` and
  `Set-` go through the entity's typed client (`ListAsync`, the entity shape's), the version gate included, as
  `architecture.md` promises the run-time refusal. `Invoke-ZbxApi` tells a read from a write by the SDK's method table
  (`ZabbixApiMethods.IsRead`), a method it does not know being a write.
- **The wire commands** open a `ZabbixWireLink` and build a `ZabbixWireClient`
  or the proxy uplink over its exchange; `Receive-ZbxProxyConfig` accepts large replies, in upstream's 600 seconds once connected, as
  `ZabbixActiveProxy` does.
- **An agent session** builds `ZabbixActiveAgent` or `ZabbixPassiveAgent` with its builder (`CreateBuilder(name)`,
  `Configure` with the parameters, `UseLogging`, `UseTimeProvider` and `UseMeterFactory` with the module's logging, clock and
  meters, `ZabbixSessionHost`): its scriptblocks go into the agent's `Items`, and `Unregister-ZbxAgentHandler` gives a key
  back the answer its first scriptblock replaced; its plugins load through the builder's `AddPlugins`, and
  `Test-ZbxAgentItem` is `ZabbixItemDictionary.AnswerAsync`. A passive proxy session builds
  `ZabbixPassiveProxy` the same way, with `OnConfiguration`, `OnStatistics`, `OnQueue` and one `AddProvider` that answer from what the
  `Register-ZbxProxy*` and `Register-ZbxPassiveProxy*` commands register while it runs; an active proxy session builds `ZabbixActiveProxy` the same
  way, without a trapper (`UseTrapper` off), with one `AddProvider` and an `OnTask` that answer from what the
  `Register-ZbxProxy*` commands register. A proxy session's `Register-*` command hands its scriptblock
  `-ArgumentList` after the session's own arguments, through one base, `ZabbixRegisterProxyScriptCommand<TSession>`.
  Every command that receives a handler's scriptblock takes it on its own pipeline thread as a `ZabbixHandlerScript`
  (`ZabbixCmdlet.CaptureScript`): its text, the values of its own `$using:` expressions, read in the caller's scope as
  `ForEach-Object -Parallel` reads them and handed to the session's runspace as PowerShell's own `--%` map, and the
  caller's language mode, which the runspace takes for each call, so a constrained session's handler runs constrained.

No library but `Zabbix.Abstractions` grants the modules its internals, and that one only for the telemetry and
error-type plumbing in `Community.Zabbix.Diagnostics`, since the modules are a layer of the same telemetry
(`ZabbixLayerTelemetry`, `ZabbixErrorType`). Everything else they use is the public API. `ModulePublicApiTests` reads
each module's compiled metadata, generated code included, and holds it to that.

## Progress on the pipeline thread

Every module uses the sealed `ProcessRecord` and `EndProcessing` methods of `ZabbixCmdlet`.
Implement `ProcessInput` for a bound record and `FinishInput` for the last flush. Use
`WriteResult` after filtering, and reserve `WriteObject` for paging headers. Use `Visit` for
a foreground loop that can consume several items without returning an object for each.
Keep the stream lazy. Never enumerate it again or issue a count request for progress.

`ZabbixCommandProgress` owns an invocation's clock, activity ID and counters. The drain wakes
while multi-item work is pending so even a blocked request can report. An SDK batch worker
updates only atomic counts for settled parts. A configuration export publishes its latest
batch snapshot. Only the pipeline thread calls `WriteProgress`, with a fresh record each time.
Keep data, names, addresses, arguments and exception text out of progress records. The engine
handles `-ProgressAction` and `$ProgressPreference`. Normal completion follows the last readback.
Never write from cleanup, cancellation callbacks or long-running sessions. See
the progress tests in `tests/Zabbix.PowerShell.Tests/ProgressTests.cs`.

## What the hand-written commands share

- **The SDK root is `ZabbixClient`** (a `ZabbixServerCmdlet` property named after its type, as `ZabbixContext` is), so a
  command keeps a `-Server` parameter (the trapper's nodes) without hiding it.
- **`-Server` is one shape everywhere**: `DnsEndPoint[]`, the nodes of one HA cluster tried in order, each read
  from text by `ZabbixEndPoint.Parse` (`host`, `host:port`, an IPv6 address, `[ipv6]:port`; port 10051 when none
  is named). `Connect-ZbxServer -Trapper` takes the same list. `Start-ZbxActiveAgent -Server` is the one exception:
  text in Zabbix's `ServerActive` grammar (`'a;b'` fails over, `'a,b'` is two independent
  destinations, each sent every value); a list given there is one HA cluster too. `Get-ZbxAgentItem -Agent` is an
  agent, a `DnsEndPoint` whose port is 10050 when the text names none.
- **Objects the operation needs** (not the pipeline): `await ZabbixClient.X.ListAsync(p, ct)`, the list a read answers in
  one reply ([decisions.md](decisions.md), "A list read is one reply"); `EnumerateAsync` reads it page by page (ADR 0033).
- **References** resolve with `ResolveAsync` inside the operation: one `.get` for all names; a name that matches nothing
  is `ZabbixReferenceNotFound`, a name that matches several (item names repeat across hosts) `ZabbixReferenceAmbiguous`
  — a name never picks one of several objects to change. Shapes for the entities the commands refer to are in
  `ZabbixEntities` (the generator emits the whole table).
- **The server's own protocol** (`Get-ZbxQueue`, `Test-ZbxItem`, `Send-ZbxData`…) finds the trapper with
  `ResolveTrapperAsync(-Server)`: the command's `-Server`, else `Connect-ZbxServer -Trapper`, else the active HA node
  from `hanode.get` — the frontend's own rule (`ZBase.php`), never the API host with a guessed port. The wire runs
  over every node of that list in order, through a `ZabbixWireClient` built from its options (the nodes, the
  `Connection`, the token and the `Resilience` of the retry words) that composes its own connection, and that the command
  disposes when the call ends (`ZabbixServerWireCmdlet.CallWireAsync`), so certificate mode's key is released then; an
  active proxy session holds its own link (`ZabbixWireLinks.Open`, a `ZabbixWireLink`) until it stops. `Send-ZbxData -Server` needs no
  connection: the sender protocol carries no credentials.
  The token it sends as `sid` is the connection's own (`ZabbixConnection.GetTokenAsync`: API token or login session;
  `trapper_auth.c` takes both). `Send-ZbxData` sends the pipeline's values in one call, which the wire client frames
  (250 a frame, `zabbix_sender`'s) and stops at a failed frame. When a later frame fails, the command writes the answer
  for the frames taken (`ZabbixSenderIncompleteException.Delivered`), then that exception as its error, which names the
  values the server did not confirm and carries them (`Unconfirmed`), so a script sends only those again.
  `Send-ZbxHistory` writes the typed `ZabbixHistoryPushResult`; `Send-ZbxProxyData -Version` is the protocol version the
  uplink announces (`ZabbixProxyUplink.DefaultVersion`, 7.4.0, when omitted).
- **A value given no clock is stamped once per runspace.** `Send-ZbxData`, `New-ZbxProxyHistoryItem` and
  `Write-ZbxProxyHistory` take now from `ZabbixContext.Stamp`: to the 100 ns tick, and always after the last
  instant the runspace stamped, across pipelines, calls and commands. History keys a value on `(itemid, clock, ns)`, and
  the server skips a second value of an item at an instant it has while its reply still counts it processed (7.0.31,
  "skipped 1 duplicates"), so a stamp at the whole second, or one guarded per pipeline only, loses values.
- **A large export** is batched: `Export-ZbxConfiguration` exports hosts and templates `-BatchSize` (20) at a time
  and merges the answers into one document (a single export of a stock server's templates exhausts the frontend's PHP
  memory limit). A JSON export merges and redacts as the SDK's `ZabbixConfigurationDocument`; XML and YAML, which the SDK
  doesn't read, merge in the module's `ZabbixConfigurationText` (`Commands/ZabbixConfigurationText.cs`) and redact in
  `ZabbixDocumentSecrets`, each document carried as the server wrote it.
- **A reply is its record.** A command writes the SDK's model of what it asked (`Get-ZbxServerStatus` a
  `ZabbixServerStatus`, `Invoke-ZbxScript` a `ZabbixScriptExecuteResult`, `Get-ZbxSli` a `ZabbixSliReport`,
  `Test-ZbxItem` a `ZabbixItemTestResult`), and the format file gives the records with more than a handful of
  members a view. `Test-ZbxItem -Data` binds through the wire's own JSON contract (`ZabbixWireJson.Options`), so a
  hashtable shaped as the frontend sends `item.test` works as it is, by wire or member names, and a field the request
  doesn't model is sent by its wire name.
- **Untyped JSON** (`Invoke-ZbxApi`, and the fields the API leaves free-form) crosses the edge through
  `ZabbixJsonShape`, which produces the shapes `ConvertFrom-Json` users know (`[pscustomobject]`, `object[]`,
  `long`/`double`) but walks System.Text.Json in both directions; PowerShell's `JsonObject` (Newtonsoft underneath) is
  rejected there (`ZabbixJsonShape.cs:22-30`), and a string the server sent stays a string.
- **Typed input binds through PowerShell's own binder.** `ZabbixRecordConverter` (a `PSTypeConverter`) is the
  `<TypeConverter>` of every request, parameters and nested record in `Community.Zabbix.types.ps1xml`, generated at build by
  `ZabbixGenerateTypesPs1Xml` from the schema and loaded by the manifest's `TypesToProcess`. A command declares the
  record type and does nothing else: `-Filter`, nested record lists and `[Zabbix.<Record>]@{…}` casts reach
  `ZabbixJsonBinder`, which remaps keys to wire names and deserializes once through the SDK's JSON contract
  (`ZabbixJson.Options`, looked up by `ZabbixContracts`). Never call
  the binder from a command; `-AdditionalProperty` (`ZabbixPropertyOverrides`, a merge onto a built request), the flat
  name-to-value pre-shape of every `{tag|name, value}` list (`ZabbixNameValueListAttribute<T>`: `-Tag`, `-Header`,
  `-Variable`, webhook `-Parameter`) and `Publish-ZbxDashboard`'s widget shorthands (`graph`/`item` resolved to
  widget fields) are the sanctioned exceptions.
- **Unmodelled fields read as properties.** `ZabbixAdditionalFieldsAdapter` (a `PSPropertyAdapter`) is the
  `<TypeAdapter>` of every read record, so `$h.<field>` reads the record's unmodelled fields, which the adapter reaches
  through `IZabbixAdditionalFields` (the bag is not a public property of the record, so `ConvertTo-Json` does not write
  it). The manifest's
  `RequiredAssemblies = @('Community.Zabbix.Api.dll')` is what lets the adapter register: `<TypeAdapter>` resolves its type
  when the types file is processed. `GetProperties` returns the record's own public properties first, then the bag's
  keys, so `Get-Member` and `Format-List` see both (`ZabbixAdditionalFieldsAdapter.cs:46-57`).
- **Anything that keeps running between commands** (a watcher, an agent, a proxy) is an `IZabbixSession` in the
  runspace's `ZabbixContext.Sessions`, found by kind and name, stopped by its `Stop-` command, by `Remove-Module` or by
  the runspace closing — no process-wide registry. A watch is also a `Job` in the session's job repository
  (`ZabbixWatchJob`, ADR 0023): `Stop-Job` stops it, and `Remove-Module` stops it and takes it out of the repository.
- **Log events** are the one `ZabbixPowerShellLog` class (`Diagnostics/ZabbixPowerShellLog.cs`), ids in the
  module's 14xxx block: 140xx connections, 141xx completion, 142xx sessions and watches, 143xx script-handler
  invocations; 144xx and above are unassigned.

## Design decisions (each with its test)

The module's decisions in full are in [docs/design/decisions.md](decisions.md).

| Decision | Why | Locked by |
| --- | --- | --- |
| Per-runspace `ZabbixContext` in a `ConditionalWeakTable<Runspace, …>` | Measured on pwsh 7.6.6: a binary module's `SessionState` exists only when imported through its manifest (`null` when imported by dll path), `PSCmdlet.SessionState` is the caller's scope, and completers/transformations cannot reach the module's state; `Runspace.DefaultRunspace` keys all of them. Closed on runspace close and on `Remove-Module` | `Two_runspaces_have_their_own_contexts`, `Removing_the_module_closes_the_runspaces_connections` |
| A connection is leased per call | Disconnect/reconnect in any runspace never disposes a container under an in-flight call; the last lease out disposes it | `Disconnecting_does_not_dispose_a_connection_under_another_runspaces_call` |
| `StopToken` = `Cmdlet.PipelineStopToken` (7.6) linked with the command's own cancellation | Ctrl+C reaches the socket; `Select-Object -First` cancels the read | `Ctrl_c_reaches_the_socket`, `A_downstream_command_that_has_enough_cancels_the_read` |
| A command `Select-Object -First` stops waits for its cancelled call to return the lease, for `AbandonDeadline` (5 s) at most | The next command, `Disconnect-ZbxServer` included, finds no call of it in flight, so a login session is logged out before `Disconnect-ZbxServer` returns. Ctrl+C no longer reaches a command a downstream command stopped (PowerShell stops a pipeline once), so the wait has a bound | `A_command_a_downstream_command_stops_returns_once_its_read_has_returned_the_lease`, `A_read_that_does_not_end_when_cancelled_holds_the_stopped_command_no_longer_than_the_bound` |
| The pipeline thread drains a `BlockingCollection` | The cmdlet contract is synchronous; a channel reader would need sync-over-async (RS0030) | every command test |
| One `ILoggerProvider`: Trace→Verbose, Debug→Debug, Information→Information (tagged), Warning→Warning, Error→`ErrorRecord` `ZabbixLog.<event name>`; the resilience pipeline's `Polly` category→Verbose at every level | Every SDK log line reaches the PowerShell stream a user already watches; routed by an `AsyncLocal` to the command that caused the line, in its runspace; a retried call's tries narrate its one result or error record, so they never print as warnings | `Each_log_level_reaches_its_own_stream`, `Sdk_logs_of_two_runspaces_reach_their_own_commands`, `An_unreachable_server_is_one_error_and_its_tries_are_verbose_not_warnings` |
| Errors: id = `ZabbixApi.<Kind>` or the telemetry's `error.type`; category from the kind | One word names a failure in `$Error`, a span and a metric; never from prose | `An_api_error_is_one_error_record_named_by_its_kind` |
| OTLP export only when `Enable-ZbxTelemetry` asks for it, or `OTEL_EXPORTER_OTLP_ENDPOINT` is set at import; the OpenTelemetry SDK is never loaded otherwise, and when it is, it loads with the export in the module's own load context | Telemetry costs nothing until asked for; an unloaded dependency cannot conflict, and a loaded one is the module's own | `Otlp_export_follows_the_endpoint_set_at_import`, `The_module_imports_in_a_fresh_pwsh_process`, `The_OTLP_export_runs_on_the_modules_own_OpenTelemetry_when_another_module_loaded_its_copy_first` |
| Input binding is a `PSTypeConverter` per record over the SDK's JSON contract, registered by a generated `Community.Zabbix.types.ps1xml` | `LanguagePrimitives` fails on `IReadOnlyList<T>` properties and on `PSCustomObject` → `Hashtable`; PowerShell's JSON writes C# names; a converter needs no call site | `ZabbixRecordConverterTests`, `ZabbixTypesPs1XmlTests` |
| `-AdditionalProperty` wins over a named parameter; a required field is `Mandatory` in the default set of an unscoped `New-` and checked after the merge in its `AdditionalProperty` set | Scoped macro creation checks both sets after binding so the hashtable can supply required fields | `New_ZbxHostGroup_Properties_wins_over_the_named_parameter`, `A_generated_New_makes_a_required_field_Mandatory_unless_AdditionalProperty_is_given` |
| `-Id` and the New/Set read-back select by the entity's `*ids` option | `template.get` answers `[]` to `filter.templateid` | `Every_generated_entitys_id_selection_uses_its_own_ids_option_when_its_GetParameters_carries_one` |
| `System.Management.Automation` 7.6 as a reference (`ExcludeAssets=runtime`) | Microsoft Learn, "Choosing the right PowerShell NuGet package": version-specific APIs (`PipelineStopToken`, `ArgumentCompleterFactoryAttribute`) need the version's reference, never shipped | build |

## Assembly isolation

**ASP.NET Core in pwsh.** pwsh ships no ASP.NET Core shared framework. `Zabbix.Proxy` (the
listeners: passive agent, proxy, trapper) compiles against it, so the module projects reference it with
`DisableTransitiveFrameworkReferences` — with the framework reference flowing, the .NET SDK resolves `Microsoft.Extensions.*`
to the framework, stops copying them into the module folder and `Import-Module` fails on
`Microsoft.Extensions.Logging.Abstractions`. The two modules that start a listener (`Community.Zabbix.Agent`, `Community.Zabbix.Proxy`)
therefore carry the four assemblies the listeners need — `Microsoft.AspNetCore.Connections.Abstractions`,
`Microsoft.Extensions.Features`, Kestrel's socket transport and `Microsoft.AspNetCore.Hosting.Abstractions` — copied
from the ASP.NET Core runtime packs (NuGet packages) at a pinned version
(`../Zabbix.PowerShell.AspNetCoreTransport.targets`), so `Start-ZbxPassiveAgent` and `Start-ZbxPassiveProxy` run
inside pwsh. The module `Community.Zabbix` carries none of them (ADR 0003).

**One copy per platform.** A runtime pack's assemblies are ReadyToRun images compiled for one operating system and
processor, and the runtime refuses an image built for another (`BadImageFormatException`: linux-x64's copies do not load
on osx-arm64 or win-x64). Each listener module therefore carries the four for every platform pwsh 7.6 is released for
(`win-x64`, `win-x86`, `win-arm64`, `linux-x64`, `linux-arm64`, `linux-arm`, `osx-x64`, `osx-arm64`; Alpine's pwsh runs
`linux-x64`'s), at `runtimes/<platform>/lib/net10.0/`, about 2 MB in all, and none beside its assembly. The module's
import (`ZabbixAgentModule`, `ZabbixProxyModule`) registers `ZabbixModulePlatformAssemblies`, an
`AssemblyLoadContext.Resolving` handler that answers a reference from the running platform's folder, only for an
assembly that folder holds and only at a version at least the requested one (`ZabbixModulePlatformAssembliesTests`,
which also check each folder's images name its platform's machine).

**The siblings' shared assemblies.** An installed `Community.Zabbix.Agent`/`Community.Zabbix.Proxy` folder holds only what
`Community.Zabbix`'s does not; `ZabbixModuleDependencies` (registered at `Community.Zabbix`'s import) answers a sibling's reference to a
shared assembly from `Community.Zabbix`'s folder through `AssemblyLoadContext.Resolving`. The handler is process-wide, so it
answers only for an assembly of `Community.Zabbix`'s own closure (its `Community.Zabbix.PowerShell.deps.json`, read by
`AssemblyDependencyResolver`) and only when the file's assembly version is at least the requested one; a stray file in
the folder, or a reference to a newer version than `Community.Zabbix` ships, gets no answer (`ZabbixModuleDependenciesTests`).
Both sibling folders carry the agent library
(`Community.Zabbix.Agent.dll`), which the proxy library references. An active proxy session never loads it, yet a data
provider's scriptblock keeps an item's schedule with its `ZabbixIntervalExtensions`, so `Community.Zabbix.Proxy` lists
it in `RequiredAssemblies` and PowerShell loads it at the import; when `Community.Zabbix.Agent` has loaded its own copy
first, the runtime answers that load by path with the copy it holds, as the two are the same build's file
(`A_proxy_sessions_data_provider_uses_the_agent_library_without_Add_Type`,
`Both_sibling_modules_import_into_one_session_and_each_runs_its_commands`).

**The module's own load context** ([ADR 0028](../adr/0028-module-load-context.md)). The OTLP export is an assembly of
its own, `Community.Zabbix.PowerShell.Otlp` (`src/Zabbix.PowerShell.Otlp`, the `ZabbixOtlpExporters` that
`ZabbixModuleTelemetry` leases), and the only one that references the OpenTelemetry SDK. The build copies it, and the
packages only it references (`ZabbixModuleContextPackages` in `../Zabbix.PowerShell.Module.targets`), to `dependencies/`
beside the module assembly, where neither the default load context nor PowerShell looks. `ZabbixModuleDependencies`
answers the export, the one `Community.Zabbix.*` name there, from `ZabbixModuleLoadContext`, a context named
`Community.Zabbix` that binds what the export references to the folder first and shares the rest with the default context.
The export's members take and return Microsoft.Extensions and BCL types only, so they cross as one type; its namespace,
`Community.Zabbix.Otlp`, is not under `Community.Zabbix.PowerShell`, since a namespace the module shares with an assembly
whose internals it sees stops the module's namespace-wide suppressions from applying. Another module's request for the
OpenTelemetry SDK gets no answer from the handler, so that module loads its own copy. `ModuleShapeTests` holds each module
folder to the rule: nothing outside `dependencies/` but the module assembly references an assembly in it, every assembly
in it is referenced from inside, and no name is in both.

Nothing else can move there. A script's type names resolve in the default context only (PowerShell's `ClrFacade`), the
SDK's types are what scripts name and the commands take, and a reference is bound by the context of the assembly that
makes it, so what the SDK's assemblies reference is bound in the default context with them: the Microsoft.Extensions
abstractions on the SDK's surface (`ZabbixClient.Loggers`, `AddZabbixClient`, and the `-Level` of
`Get-ZbxSessionLog`), Polly and the resilience packages (`ZabbixPipelineOptions.Retry`,
`ConfigureResilience`), and BouncyCastle, which `Zabbix.Wire` references.

Measured on pwsh 7.6.9 (.NET 10) and 7.7.0 (.NET 11):
- pwsh 7.6 ships no `Microsoft.Extensions.*` beyond `ObjectPool` 10.0.0.0 (the same assembly version this module
  carries), so the module imports cleanly in a fresh process (`The_module_imports_in_a_fresh_pwsh_process`). .NET 11
  ships nine Microsoft.Extensions libraries in its shared framework (Learn, "Some Microsoft.Extensions packages included
  in shared framework"), so on 7.7 the default context binds every module's reference to one of them to the runtime's
  11.0.0.0.
- **The dependency conflict reproduces on 7.6** when another module loads an older copy first: after
  `Add-Type -Path Microsoft.Extensions.Logging.Abstractions 8.0.0`, `Import-Module Community.Zabbix` fails with
  `FileLoadException … 10.0.0.0 … does not match`, in PowerShell's scan of the module's exported types, before the
  import's own check of older copies runs. The reverse order works only for a reference: an assembly compiled
  against 8.0 binds to the loaded 10.0, but loading the 8.0 file by path (`Add-Type -Path`, a module's
  `RequiredAssemblies`) fails with `Assembly with same name is already loaded`. On 7.7 both loads are answered with the
  runtime's copy. The scenarios, siblings and `Remove-Module` included, are tests in `ProcessTests` and a table in
  `docs/reference/known-limitations.md`.
- The OpenTelemetry SDK loads inside pwsh and exports all three signals over OTLP/HTTP; it is loaded only when the
  endpoint is set (the JIT loads the export with the first method that uses it, and those calls are guarded). Another
  module's `OpenTelemetry.Api` loaded first, 1.17.0 or 1.21.0, stays that module's and the export runs on the module's own
  1.20.0; before the export had a context of its own, the older copy made the import refuse and the newer one made the
  first exporting command fail.

Provided "as is", without warranty of any kind: use at your own risk.

This project is not affiliated with, endorsed by or sponsored by Zabbix LLC. Zabbix is a registered trademark of Zabbix LLC.
