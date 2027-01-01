<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->

# Agent file mapping

`AddZabbixAgentFile` reads a `zabbix_agentd.conf` or a `zabbix_agent2.conf` into two rows of the configuration document,
`Zabbix:ActiveAgents:{name}` and `Zabbix:PassiveAgents:{name}`. This page has the rules it reads by, and what becomes of each
parameter. [Start from Zabbix's agent configuration file](../sdk/07-agents.md#start-from-zabbixs-agent-configuration-file) shows
how to use it, and [Configuration keys](configuration-keys.md#active-agents) describes the keys.

## How the file is read

The file is read as Zabbix's agents read it:

- A line is trimmed of blanks; a blank line and a line that starts with `#` are skipped. A parameter's name is case-sensitive.
- A value that is exactly `${NAME}` is that environment variable's value, as in Zabbix 7.4 and later. When the variable is unset,
  or a value is empty, the line is as if it weren't there.
- `Include` is followed where it stands: a file, every file of a folder, or the files of a folder that a `*` in the last component
  matches. A relative path starts from the main file's folder. Ten levels deep at most. A folder's files are read in ordinal order,
  where Zabbix reads them in the file system's order.
  On Windows a backslash separates a path's parts as a forward slash does, so `zabbix_agentd.d\*.conf`,
  `C:\zabbix\conf.d\*.conf` and `\\server\share\*.conf` are read; on Linux and macOS only a forward slash does, and a
  backslash is part of a file name.
- A parameter that can be given once and is given twice keeps the last value, as both agents do.
- What Zabbix's agent refuses is refused, with its message: a line without `=`, an unknown parameter, a number out of its range, a
  `TLSConnect` or `TLSAccept` word it doesn't know, a missing include. Loading the configuration then throws an
  `InvalidDataException` whose inner `FormatException` carries the message.

## Parameters

"Active" is the row `Zabbix:ActiveAgents:{name}`, and "Passive" is the row `Zabbix:PassiveAgents:{name}`.

| Parameter | Row and key | Note |
| --- | --- | --- |
| `ServerActive` | Active `ServerActive` | Writes the active row. Blanks around `,` and `;` are removed. |
| `Server` | Passive `AllowedPeers` | Writes the passive row. |
| `StartAgents` | None | `0` writes no passive row. Other values aren't read. |
| `Hostname` | Both rows' `HostName` | One name. A comma-delimited list is refused: an agent of the SDK answers for one host. |
| `HostnameItem` | Both rows' `HostName`, when `Hostname` is unset | `system.hostname` when unset too. The file source answers `system.hostname` and its parameters as the bundled item does, when the configuration loads, and cuts the name at 128 characters, as Zabbix's agents do. Any other item is refused, because only an agent's own items answer it and the host would change: set `Hostname`. |
| `HostMetadata` | Active `HostMetadata` | |
| `HostMetadataItem` | Active `HostMetadataItem`, when `HostMetadata` is unset | The agent asks the item of its own items before each request, as Zabbix's agent does. |
| `ListenIP` | Passive `Address`, and its first address as active `ListenAddress` | The active agent sends its part with each `active checks` request, for autoregistration. |
| `ListenPort` | Passive `Port`, and active `ListenPort` | 1024 to 32767. The active agent sends its part likewise. |
| `RefreshActiveChecks` | Active `RefreshInterval` | Seconds. |
| `HeartbeatFrequency` | Active `HeartbeatInterval` | Seconds; `0` turns heartbeats off. |
| `Timeout` | Active `CheckTimeout` and `Connection:Timeout`, passive `CheckTimeout` | Seconds. |
| `BufferSend` | Active `Send:FlushInterval` | Seconds. |
| `BufferSize` | Active `Send:BatchSize` | |
| `AllowKey`, `DenyKey`, `EnableRemoteCommands` | Both rows' `KeyRules` | In file order, includes in place. `EnableRemoteCommands` is `AllowKey=system.run[*]` (1) or `DenyKey=system.run[*]` (0), as Zabbix reads it. |
| `TLSConnect` | Active `Connection:Tls:Mode` | `unencrypted`, `psk`, `cert`. |
| `TLSAccept` | Passive `TlsAccept` | |
| `TLSPSKIdentity`, `TLSPSKFile` | `PskIdentity` and `Psk` of the active row's `Connection:Tls` when `TLSConnect=psk`, and of the passive row's `Tls` when `TLSAccept` has `psk` | `Psk` is the key file's content, read when the configuration loads. |
| `TLSCAFile`, `TLSCertFile`, `TLSKeyFile`, `TLSCRLFile`, `TLSServerCertIssuer`, `TLSServerCertSubject` | `CaFile`, `CertificateFile`, `KeyFile`, `CrlFile`, `PeerCertificateIssuer`, `PeerCertificateSubject`, in the same places when the mode is `cert` | |
| `Include` | None | Followed. |
| `AllowKeyRegexp`, `DenyKeyRegexp` | None | Refused: the SDK's key rules are wildcard patterns, and leaving a rule out would change which keys the agent answers. |
| `UserParameter`, `UserParameterDir`, `UnsafeUserParameters`, `Alias`, `LoadModule`, `LoadModulePath`, `Plugins.*`, `PluginSocket`, `PluginTimeout`, `PerfCounter`, `PerfCounterEn` | None | Not read. An agent's items are code: `AddItem`, and [Plugins](../sdk/08-custom-items.md#load-keys-from-plugins). |
| `HostInterface`, `HostInterfaceItem` | None | Not read. The SDK's agents send no host interface for autoregistration. |
| `TLSCipherAll`, `TLSCipherAll13`, `TLSCipherCert`, `TLSCipherCert13`, `TLSCipherPSK`, `TLSCipherPSK13` | None | Not read. .NET's TLS chooses the cipher suites. |
| `EnablePersistentBuffer`, `PersistentBufferFile`, `PersistentBufferPeriod` | None | Not read. A durable buffer is code, `UseFileStore` or `UseHybridStore` on the active agent's builder: [Stores](../sdk/09-stores.md). |
| `SourceIP`, `ListenBacklog`, `ForceActiveChecksOnStart`, `StatusPort`, `ControlSocket` | None | Not read. The SDK's agents have no equivalent. |
| `LogFile`, `LogFileSize`, `LogType`, `DebugLevel`, `LogRemoteCommands`, `MaxLinesPerSecond`, `PidFile`, `User`, `AllowRoot`, `EnableProfiler`, `ProfilerDir`, `ProfilerInterval`, `ProfilerMaxFilesPerProfile` | None | Not read. Logging, the process and its account are the host's. |
