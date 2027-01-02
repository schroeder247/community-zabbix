<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 0026. A Zabbix agent's configuration file as a configuration source

- **Status:** Accepted
- **Date:** 2026-12-04
- **Amends:** [0006](0006-protocol-split.md) §1 (the `Zabbix.Agent` row: it takes the file configuration provider)

## Context

A host that runs Zabbix's agent keeps its settings in `zabbix_agentd.conf` or `zabbix_agent2.conf`: the servers, the
host name, timeouts, the buffer, key rules and TLS. The SDK's agent options already carry upstream's names
(`ServerActive`, `HostName`, `HostMetadata`, `KeyRules` as `AllowKey=` and `DenyKey=` lines, `ZabbixTlsOptions.PskIdentity`,
`CaFile`, and so on), but nothing read the file. Moving an agent's settings to the SDK meant copying them by hand into
`appsettings.json`.

## What the sources say

| Source | What it says | Used in |
| --- | --- | --- |
| [Configuration providers](https://learn.microsoft.com/dotnet/core/extensions/configuration-providers) | `FileConfigurationProvider` is the base class for loading configuration from the file system. Overloads say whether the file is optional and whether it's reloaded when it changes. "All of the file configuration providers throw the FormatException when duplicate keys are found in a single provider." A provider added later overrides the keys of those before it | §1, §4 |
| [Implement a custom configuration provider](https://learn.microsoft.com/dotnet/core/extensions/custom-configuration-provider) | A source implements `IConfigurationSource`; its provider derives from `ConfigurationProvider` and fills `Data` with case-insensitive keys; an extension method adds the source to the builder | §1 |
| [`IniConfigurationExtensions`](https://learn.microsoft.com/dotnet/api/microsoft.extensions.configuration.iniconfigurationextensions) and its [source](https://github.com/dotnet/runtime/blob/main/src/libraries/Microsoft.Extensions.Configuration.Ini/src/IniConfigurationExtensions.cs) | `AddIniFile(path)`, `(path, optional)`, `(path, optional, reloadOnChange)`, `(IFileProvider? provider, path, optional, reloadOnChange)`, `(Action<IniConfigurationSource>?)` and `AddIniStream(stream)`, with no default arguments. The full overload sets the source and calls `ResolveFileProvider()`; `IniConfigurationSource.Build` calls `EnsureDefaults`; the stream form is a `StreamConfigurationSource`, and a stream provider loads once | §1 |
| [`FileConfigurationProvider`](https://github.com/dotnet/runtime/blob/main/src/libraries/Microsoft.Extensions.Configuration.FileExtensions/src/FileConfigurationProvider.cs) (dotnet/runtime) | A missing file that isn't optional throws `FileNotFoundException`; an exception from `Load(Stream)` is wrapped in an `InvalidDataException` ("Failed to load configuration from file"); with `reloadOnChange` it watches `Source.Path` through the file provider | §1, §6 |
| Zabbix manual, [Zabbix agent](https://www.zabbix.com/documentation/7.0/en/manual/appendix/config/zabbix_agentd) and [Zabbix agent 2](https://www.zabbix.com/documentation/7.0/en/manual/appendix/config/zabbix_agent2) (7.0, 7.4 and [8.0](https://www.zabbix.com/documentation/8.0/en/manual/appendix/config/zabbix_agentd)) | Every parameter with its range and default. Comments starting with `#` only at the beginning of a line; UTF-8 without BOM. `Alias`, `AllowKey`, `DenyKey`, `UserParameter` and `LoadModule` repeat; `AllowKey` and `DenyKey` are processed in the order they appear. `Hostname` is a list of comma-delimited, unique, case-sensitive names. `Include` takes a file, a folder or a `*` pattern; "the path can be relative to the `zabbix_agentd.conf` file location"; a folder's files come in no promised order. Without `ServerActive` active checks are disabled; `StartAgents=0` (agentd) or no `Server` (agent 2) disables passive checks. 8.0 adds `AllowKeyRegexp` and `DenyKeyRegexp`, and its values support environment variables | §1 to §4 |
| Zabbix manual, [environment variables](https://www.zabbix.com/documentation/7.4/en/manual/appendix/config/environment_variables) (7.4 and later) | A value written `${NAME}` (letters, digits and underscores, not starting with a digit) is the variable; a variable combined with other text is a regular value; a variable that isn't set leaves the parameter's default | §1 |
| Zabbix source, [`src/libs/zbxcfg/cfg.c`](https://github.com/zabbix/zabbix/blob/release/7.4/src/libs/zbxcfg/cfg.c) (release/7.0, release/7.4, master) | Lines are trimmed of blanks and names compared with `strcmp`. A line without `=` is an "invalid entry ... (not following "parameter=value" notation)"; an unknown name is an "unknown parameter"; a value out of range is a "wrong value of" the parameter. A single parameter given again is overwritten, not refused. `Include` expands a relative path from the main file's folder, takes `*` only in the last component ("glob pattern should be the last component of the path"), and stops at ten levels ("Recursion detected!"). Integers take `K`, `M`, `G` and `T` | §1, §4 |
| Agent 2's configuration package, [`golang.zabbix.com/sdk/conf`](https://pkg.go.dev/golang.zabbix.com/sdk/conf) | The same trimming and `Include` rules; a name nothing declares fails as an "unknown parameter"; a value given twice keeps the last; durations take `s`, `m`, `h`, `d` and `w` | §1, §4 |

## Decision

### 1. A file source shaped as `AddIniFile`'s

`Community.Zabbix.Agent` gets a file source in the root namespace, with the rows' name after the path:

```csharp
public static IConfigurationBuilder AddZabbixAgentFile(
    this IConfigurationBuilder builder,
    string path,
    string name);
public static IConfigurationBuilder AddZabbixAgentFile(
    this IConfigurationBuilder builder,
    string path,
    string name,
    bool optional);
public static IConfigurationBuilder AddZabbixAgentFile(
    this IConfigurationBuilder builder,
    string path,
    string name,
    bool optional,
    bool reloadOnChange);
public static IConfigurationBuilder AddZabbixAgentFile(
    this IConfigurationBuilder builder,
    IFileProvider? provider,
    string path,
    string name,
    bool optional,
    bool reloadOnChange);
public static IConfigurationBuilder AddZabbixAgentFile(
    this IConfigurationBuilder builder,
    Action<ZabbixAgentFileConfigurationSource>? configureSource);
public static IConfigurationBuilder AddZabbixAgentStream(
    this IConfigurationBuilder builder,
    Stream stream,
    string name);

public sealed class ZabbixAgentFileConfigurationSource : FileConfigurationSource
{
    public string? Name { get; set; }
}
public sealed class ZabbixAgentFileConfigurationProvider : FileConfigurationProvider { }
public sealed class ZabbixAgentStreamConfigurationSource : StreamConfigurationSource
{
    public string? Name { get; set; }
}
public sealed class ZabbixAgentStreamConfigurationProvider : StreamConfigurationProvider { }
```

The file is read as Zabbix's agents read it: blanks trimmed, comment and blank lines skipped, names compared as
written, `${NAME}` values from the environment, `Include` followed in place. What they refuse is refused with their
message after one sentence of the SDK's, as a `FormatException`, which `FileConfigurationProvider` wraps in an
`InvalidDataException`.

### 2. The rows it writes

It writes `Zabbix:ActiveAgents:{name}` when `ServerActive` is set, and `Zabbix:PassiveAgents:{name}` when `Server` is
set and `StartAgents` isn't 0. The existing doors and roots bind them; nothing new binds.

### 3. What it maps and what it refuses

A parameter with an equivalent in the options is mapped. One without is not read, and the agents guide lists it with
why. A rule the SDK can't hold without changing what the agent answers (`AllowKeyRegexp`, `DenyKeyRegexp`) is refused,
and so is a list of host names: an SDK agent answers for one host.

### 4. Repeated and unknown parameters

A single parameter given twice keeps its last value, as Zabbix's own agents keep it. A folder's files are read in
ordinal order, so the result is the same on every run. A parameter name neither agent knows is refused, as they refuse
it; a name one agent knows and the other doesn't is accepted, so either agent's file reads.

### 5. No door on the host builder

A configuration source is added on `builder.Configuration`, as `AddJsonFile` is. None of the SDK's doors adds a
configuration source on `IHostApplicationBuilder`, and Microsoft's file sources have none either.

### 6. Reload

With `reloadOnChange`, the main file is watched, as `FileConfigurationProvider` watches its own path. A change to an
included file alone is read at the next change to the main file.

## Rejected

- **Default arguments** (`path, name, bool optional = false, bool reloadOnChange = false`). The repository and
  Microsoft's file sources use overloads.
- **Passing unknown parameters over with a log line.** Both agents refuse them, and a provider has no logger. A
  misspelt `ServerActiv` would leave the agent without a server and say nothing.
- **Refusing a parameter given twice**, as Microsoft's providers refuse a duplicate key. Zabbix's agents accept it, and a
  file they start with must load here.
- **Writing a push agent's row too.** `AddZabbixAgents` registers every push and every active row, so one file would
  start two agents. A push agent binds the active row instead.
- **The rows' name from `Hostname`.** It can be unset, when the agent computes it from `HostnameItem`, or a list.
- **Watching included files for reload.** `FileConfigurationProvider` watches its own path; following includes would
  need a provider of the SDK's own beside the base class, for little gain.
- **A sub-namespace for the source and provider**, as Microsoft's `Microsoft.Extensions.Configuration.Ini`. The
  repository's rule puts every type a caller names in the root ([0021](0021-namespaces.md)), and the `Action<TSource>`
  overload names the source.

## Consequences

- `Community.Zabbix.Agent` depends on `Microsoft.Extensions.Configuration.FileExtensions`, and through it on the
  physical file provider and file-system globbing.
- A host moves from Zabbix's agent to the SDK's with the file it has; later sources (the environment, code) override it.
- The list of parameter names is the union of 7.0 to 8.0. A parameter a later Zabbix adds is refused until the list
  grows, as an older agent refuses it.
- The live suite proves that an active agent configured by the file alone registers and delivers on 7.0, 7.4 and 8.0.

## Amendment: the host name and the metadata an item gives

§3 passed over `HostnameItem` and `HostMetadataItem`, and an unset `Hostname` left the rows' name as the host. Zabbix's
agents do otherwise. They compute an unset `Hostname` once, at their start, from `HostnameItem`, `system.hostname` by
default, and they ask `HostMetadataItem` before each `active checks` request when `HostMetadata` is unset: `set_defaults`
in `src/zabbix_agent/zabbix_agentd.c` and `process_config_item` in `src/zabbix_agent/active_checks/active_checks.c`;
`updateHostname` in agent 2's `src/go/cmd/zabbix_agent2/config.go` and `processConfigItem` in its
`src/go/internal/agent/serverconnector/serverconnector.go`; the same at the 7.0.32, 7.4.16 and 8.0.0 tags; and the
[manual](https://www.zabbix.com/documentation/7.0/en/manual/appendix/config/zabbix_agentd)'s `Hostname` ("Set by
HostnameItem"). A host that moved to the SDK with the file it had, one without `Hostname` as hosts provisioned from one image
have, asked the server for another host's checks, and the autoregistration actions that match on its metadata stopped
matching, which the Consequences' "with the file it has" didn't allow.

- With `Hostname` unset, both rows' `HostName` is what `HostnameItem` answers. The source answers `system.hostname` and its
  parameters as the bundled item does, when the configuration loads, and cuts the name at 128 characters as both agents cut
  it. Any other item is refused, as §3 refuses a rule the SDK can't hold: only the agent's own items could answer it, and
  they don't exist while the file is read.
- With `HostMetadata` unset, `HostMetadataItem` goes to the active row's `HostMetadataItem`, a new option of the active agent
  with a `WithHostMetadataItem(ZabbixItemKey)` verb. The agent asks the item of its own items before each request, which its
  key rules don't screen, as upstream's `ZBX_PROCESS_LOCAL_COMMAND` passes over the access rules, and `agent.hostmetadata`
  answers it. While the item gives no value the agent doesn't ask for its checks, as agent 2's refresh fails without it,
  rather than register the host by other metadata; its refresh loop's fault names the item.
