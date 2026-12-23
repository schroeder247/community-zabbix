<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Troubleshooting

Find what you see, and do what it says. If nothing here fits, [turn on logging](#turn-on-logging) and check
[Known limitations](known-limitations.md).

## Turn on logging

Without a logger factory, the SDK logs nothing. Pass one to any class. `AddConsole` comes from the
`Microsoft.Extensions.Logging.Console` package.

```csharp
using Microsoft.Extensions.Logging;
using Community.Zabbix;

using ILoggerFactory loggers = LoggerFactory.Create(logging => logging.AddConsole().SetMinimumLevel(LogLevel.Debug));

await using ZabbixWireClient wire = ZabbixWireClient.CreateBuilder().WithServer("zbx-server-01").UseLogging(loggers).Build();
```

- `ZabbixClient` and the agents and proxies take it the same way, in their longest constructor. In a host, they use the host's logging.
- Each event has a fixed id. [Telemetry](../sdk/15-telemetry.md) lists the blocks of ids, the ones worth an alert, and how secrets and
  item keys stay out of the logs.
- A server's, proxy's, or agent's own explanation is a classified value, because Zabbix echoes the request into it. A plain logger
  drops it, so an event such as 3201 or 7002 ends in `(null)`, and with the SDK's redactors it ends in `[redacted]`. An agent's or a
  proxy's `Status.LastRefusal` holds the text. To log it on a console you trust, pass that class through
  ([Redact logs](../sdk/15-telemetry.md#redact-logs)). `EnableRedaction` comes from the `Microsoft.Extensions.Telemetry` package,
  and `AddRedaction` and `NullRedactor` from `Microsoft.Extensions.Compliance.Redaction`:

  ```csharp
  using Microsoft.Extensions.Compliance.Redaction;
  using Microsoft.Extensions.DependencyInjection;
  using Microsoft.Extensions.Logging;
  using Community.Zabbix;

  using ILoggerFactory loggers = LoggerFactory.Create(logging =>
  {
      logging.AddConsole();
      logging.EnableRedaction();
      logging.Services.AddRedaction(redaction => redaction
          .SetZabbixRedactors()
          .SetRedactor<NullRedactor>(ZabbixDataClassifications.PeerText));   // trusted sinks only
  });
  ```

  The event then ends in the server's words and the parameter's name, `host [web-01] not found:Reason`.

## Installing, building, and running

| What you see | What it means | What to do |
| --- | --- | --- |
| `There are no stable versions available` from `dotnet add package` | Every published version is a prerelease. | Add `--prerelease`. See [Install](../start/install.md). |
| `CS0246` or `CS1061` naming an SDK type or verb in a sample you copied | The file lacks `using Community.Zabbix;`, or the usings a worker or web project adds on its own (`Microsoft.Extensions.DependencyInjection`, `Microsoft.Extensions.Hosting`, `Microsoft.Extensions.Logging`). | Add the `using` lines. |
| `You must install or update .NET to run this application` | The machine lacks the runtime the application targets: the .NET runtime of that version, and for an application that uses `Community.Zabbix.Proxy` the ASP.NET Core runtime too. The .NET 11 SDK brings the .NET 11 runtimes alone. | Install the runtimes the message names, or set `DOTNET_ROLL_FORWARD=Major` to try the application once on the newer runtime you have. The samples of this repository roll forward on their own. See [The runtimes an application needs](../start/install.md#the-runtimes-an-application-needs). |
| `export: not a valid identifier` in bash or zsh | A shell variable's name can't hold `-`, and a row's name such as `web-01` does. | Pass the key to the process instead: `env 'ConnectionStrings__web-01=…' dotnet run`, or as an argument, `dotnet run -- --ConnectionStrings:web-01=…`. See [Keep secrets out of the document](../sdk/13-configuration.md#keep-secrets-out-of-the-document). |

## The API

| What you see | What it means | What to do |
| --- | --- | --- |
| `InvalidDataException` naming the endpoint | The reply wasn't JSON-RPC. The address points at another page of the frontend. | Pass the frontend's address. The client calls its `api_jsonrpc.php`. |
| `HttpRequestException` | The request couldn't be sent, the reply was an HTTP error status, the circuit is open, or the concurrency limit was reached. | Check the address and the network. Its message says which. |
| `HttpRequestException` with `StatusCode` 500 and "no body" | The frontend's PHP stopped before it answered, most often on its `memory_limit` or `max_execution_time`. | Ask for less: a narrower `Output`, a `Limit`, a filter. Or raise the limit in the frontend's PHP settings. |
| `TimeoutException` | The call passed its deadline. After a write, the server may still have carried it out. | Raise the timeout, or ask for less. Read the object back before you send a write again. See [Retries](../sdk/02-api-client.md). |
| `HttpRequestException` with `StatusCode` 301 or 302 that names "a redirect to" an address | The frontend answers at another address: `https` in place of `http`, or another folder. The client doesn't follow redirects. | Set the endpoint to the address the message names (also in `Data["Location"]`). |
| `ZabbixApiException` with `Kind` `NotAuthorized`, `SessionTerminated`, `TokenExpired`, or `LoginFailed` | The credential isn't accepted. | Check the token or the user name and password. |
| `ZabbixMfaRequiredException` | The user's group requires multi-factor authentication, which the API can't complete. | Use an API token for this user. |
| `ZabbixApiException` with `Kind` `AuthorizationHeaderRefused` | The call sent a token to a method that must be called without one. | Call that method on a client built with `ZabbixCredential.Anonymous`. |
| `ZabbixApiException` with `Kind` `Permission` or `PermissionOrNotFound` | The user may not do this, or the object doesn't exist. Zabbix doesn't say which, though for a super admin it means the object doesn't exist. | Check the id, and the user's role and permissions. |
| `ZabbixApiException` with `Kind` `Validation` | The server refused the request's values. | Read `Message`, which holds the server's reason. |
| `ZabbixVersionException` | The server's version doesn't have this method or field. Nothing was sent. | Use what that version has. See [The API client](../sdk/02-api-client.md). |
| `ZabbixNotFoundException` | A read through the tree named a host, a group, or an item that doesn't exist. | Check the name, or call `ExistsAsync` first. |
| A credential isn't sent over `http` | The SDK sends a credential over plain `http` only to a loopback host. | Use `https`, or set `ZabbixClientOptions.AllowUnencryptedCredentials`. |

Filter on `Kind` rather than parsing the message. In PowerShell, a failed API call is a non-terminating error whose
`FullyQualifiedErrorId` starts with `ZabbixApi.<Kind>`.

## Sending values

A send can succeed and still report failed values. Check `Failed` on the response.

| What you see | What it means | What to do |
| --- | --- | --- |
| `Failed` above 0 | The server refused those values. | Check that the host and the key exist, the value has the item's type, and your address is in the item's allowed hosts. |
| `Failed` above 0 right after you created the item | The server hasn't loaded it. | Wait for its next `CacheUpdateFrequency` refresh, then send again. |
| `Failed` above 0 on 8.0, from another machine | An item created through the API accepts only localhost by default. | Set the item's `TrapperHosts`. |
| `ZabbixTrapperRefusedException` with `IsPaused` | The server paused data collection, and took nothing. | Keep the values and send them later. A send loop does this for you. |
| `ZabbixTrapperRefusedException` otherwise | The reply wasn't a counted success. | Read `Response` and `Info`. |
| `SocketException` | No node could be reached, on any try. | Check the address, port 10051, and any firewall. |
| A send takes up to 30 seconds to fail | The client tried again, up to three times, a request no node received. | To fail sooner, lower `Resilience.Request.TotalTimeout` or `MaxRetryAttempts` with `ConfigureResilience`. See [Retry a call](../sdk/05-wire-client.md#retry-a-call). The modules' commands try once unless you pass `-MaximumRetryCount`. |
| `IOException` | The connection was lost after the request was written, which a standby HA node does, or a redirect couldn't be followed. | Name all the HA nodes, joined with `;`. See [HA nodes and redirects](../sdk/05-wire-client.md#ha-nodes-and-redirects). |
| `ZabbixSenderIncompleteException` or `ZabbixSenderCanceledException` | Some frames were taken and others weren't. | Send `Unconfirmed` again. Nothing the server confirmed goes twice. |
| `Failed` above 0 for a host that accepts only encrypted connections | The server takes an unencrypted connection and counts its values as failed. | Connect with the host's key or certificate. See [TLS and PSK](../sdk/14-tls-and-psk.md). |
| `InvalidDataException`: "The peer closed the connection without answering." | The peer refused the connection without a reason. An SDK listener, such as a relay's or a proxy's trapper, does so when your address isn't an allowed peer or the connection's encryption isn't one it accepts. It isn't an `IOException`, and the call isn't tried again. | Add your address to the listener's `AllowedPeers`, and match its `TlsAccept`. The listener logs event 6003 with the reason. |
| `InvalidDataException` otherwise | The reply wasn't a frame or JSON, or was larger than `MaxPayloadBytes`. | Check that the port is the trapper's, and raise `MaxPayloadBytes` if the reply really is that large. |

## Reading an item from an agent

| What you see | What it means | What to do |
| --- | --- | --- |
| An answer with `Error` set | The agent doesn't support the key, or its rules don't allow it. | Check the key and its parameters, and the agent's `AllowKey` and `DenyKey` rules. |
| `ZabbixAgentRefusedException` | The agent refused the request as a whole. | Read `Error`, the agent's reason. |
| `InvalidDataException`: "The peer closed the connection without answering." | The agent closed the connection, usually because it doesn't allow your address, or because you connected with an encryption it doesn't accept. It isn't an `IOException`. | Add your address to the agent's `Server` setting, or a passive SDK agent's `AllowedPeers`, and match its `TLSAccept`. An SDK agent logs event 6003 with the reason. |
| `IOException` | The connection was lost while the request was written or the reply read. | Check the network between the two, and ask again. |
| `SocketException` | The agent couldn't be reached. | Check the address, port 10050, and any firewall. |

## Asking a server for its status

| What you see | What it means | What to do |
| --- | --- | --- |
| `ZabbixServerRefusedException` with `Permission denied.` | Your address isn't one `StatsAllowedIP` admits. | Add it to the server's `StatsAllowedIP`, for `GetStatisticsAsync`, `GetQueueSizeAsync`, and the `wire.Queue` queries that count. In a container, set `ZBX_STATSALLOWEDIP`. |
| `item.test` answers `Value was not provided for the preprocessing test.` | The test item has no key. | Set the request's `Key`: the server needs one for any item type. |
| `ZabbixServerRefusedException` about the session | The session isn't valid, or isn't a super admin's. | Pass a super admin's API token. For anyone else, `GetStatusAsync` answers a `ZabbixServerStatus` whose counts are `null`. |
| `InvalidOperationException` that says none is set | The request goes to a server, and the client has none. | Pass it to the constructor, or set it with the builder's `WithServer`. |

## Agents and proxies

| What you see | What it means | What to do |
| --- | --- | --- |
| `InvalidOperationException` from `StartAsync` | An option is missing or can't be used. Nothing has started. | Its message says what to set, and `InnerException` lists each failure. Fix it and call `StartAsync` again. |
| An active agent's checks never run | The server has no active checks for the host. | The host must exist under the name you passed, with items of type "Zabbix agent (active)". Look for event 3201, a refused request. |
| A passive agent or listener refuses the server | The server's address isn't an allowed peer. | Add it to the allowed peers. Look for event 6003, a refused connection. |
| `AddressInUseException` ("Address already in use") at start | Another process holds a listener's port: 10051 for a trapper or a proxy and 10050 for a passive agent by default. A Zabbix server on the same machine, the lab's included, holds 10051. | Give the listener another port: the row's `Port` (`Trapper:Port` for a push agent or a proxy), or a `Listen…` verb. |
| A proxy logs event 7002, "the server … refused configuration to proxy version …", once at start, then 7003 | The server runs another version than the proxy announced. The proxy adopts the server's and asks again. | Nothing. To avoid the first refusal, set the proxy's `Version` to the server's. |
| A proxy logs event 7002 again and again | The server doesn't know a proxy of that name and mode, or doesn't allow its address or encryption. | Create the proxy on the server under the same name, and wait one `CacheUpdateFrequency`. See [Proxies](../sdk/11-proxies.md#create-the-proxy-on-the-server). |
| A connector endpoint receives nothing | The server runs no connector workers: `StartConnectors` is 0 by default. | Set `StartConnectors` to 1 or more on the server and restart it. See [Receive a connector's stream](../sdk/12-listeners.md#receive-a-connectors-stream). |
| Values pile up | The server isn't taking them. | Read `agent.Status`: its `DeliveredCount`, `RejectedCount`, `Stored`, `Held`, `LastDelivered`, and `Fault`. See [Agents](../sdk/07-agents.md). |
| A plugin won't load | It's missing, names no entry, or was built against a later major version. On Linux and macOS, other accounts can write to its files or a folder above them, or an account other than root and the agent's own owns them. | `InvalidOperationException` says which. See [Plugins](../sdk/08-custom-items.md#load-keys-from-plugins). |

## TLS and PSK

| What you see | What it means | What to do |
| --- | --- | --- |
| `AuthenticationException` | The handshake was refused. A wire client's call, and a module's command, isn't tried again: the same identity, key, or certificate would be refused again. An agent or a proxy asks again at its next retry. | Check that both ends have the same identity and key, or that the CA signs the peer's certificate and any pinned issuer and subject match. See [TLS and PSK](../sdk/14-tls-and-psk.md). |
| `AuthenticationException` right after you changed a host's or a proxy's encryption | The server hasn't loaded the change, and still holds the old identity and key. | Wait for its next `CacheUpdateFrequency` refresh, then connect again. See [Connect with a pre-shared key](../sdk/14-tls-and-psk.md#connect-with-a-pre-shared-key). |
| `InvalidOperationException` from `Build()`, at the first request, or at `StartAsync` | The TLS options don't validate, or a certificate file can't be read. A key must be an even number of hex digits, 32 to 512. | Its message says what's wrong, and the cause is inside. |
| A listener logs events 6002 or 6003 | A handshake failed, or a peer was refused. Each is logged once an hour per peer. | Check the peer's TLS settings, and `TlsAccept`. |

## The PowerShell modules

The modules share PowerShell's default load context with every other module, for the SDK's types and what they
reference. A session holds one copy of each assembly there. [Known limitations](known-limitations.md#powershell) lists
the measured cases.

| What you see | What it means | What to do |
| --- | --- | --- |
| `FileLoadException` from `Import-Module Community.Zabbix` that names an assembly at version 10.0.0.0 and says the manifest definition doesn't match | Another module loaded an older copy of an assembly the SDK uses first, and the session can't load a second copy. | Start a new session and import `Community.Zabbix` first, or run the other module's commands in their own process (`pwsh -c`, `Start-Job`). On PowerShell 7.7 the nine Microsoft.Extensions libraries .NET 11 ships come with the runtime and don't conflict. |
| `FileLoadException` that says the module needs a version or a release "or newer, but the session already loaded" an older one | Another module loaded an older copy of an assembly the module ships: a lower assembly version, which the module can't use, or an older release under the same assembly version, such as BouncyCastle, which it would bind to and fail later on a member it lacks. So the import stops. | The same: a new session with `Community.Zabbix` imported first, or a process of its own. |
| `FileLoadException` from `Import-Module Community.Zabbix.Agent` or `Community.Zabbix.Proxy` that says it needs the `Community.Zabbix` it was built with | The sibling and `Community.Zabbix` are two builds, as when one of them was updated alone. The sibling uses `Community.Zabbix`'s internals, which change between builds. | Install the modules at one version, with the command the message gives, then start a new session. |
| Another module's import fails with "Assembly with same name is already loaded" after `Community.Zabbix` | That module loads its own copy, by path, of an assembly `Community.Zabbix` has already loaded. | Import that module first. If it loads an older copy, keep the two in separate sessions. |

## Report a problem

If you've found a bug, [open an issue](https://github.com/schroeder247/community-zabbix/issues) with the SDK and Zabbix versions, a small
program that shows it, and the log. Take tokens and keys out of anything you post. To report a vulnerability, follow
[SECURITY.md](../../SECURITY.md) and don't open a public issue.

## Agent and proxy sessions in PowerShell

The tables above name the SDK's exceptions and events. A session of the `Community.Zabbix.Agent` or `Community.Zabbix.Proxy`
module shows the same problems as a command's error, a warning, a line of its log, or a property of the session. Read the log
with `Get-ZbxActiveAgentLog`, `Get-ZbxPassiveAgentLog`, `Get-ZbxActiveProxyLog` or `Get-ZbxPassiveProxyLog`, for example
`Get-ZbxActiveAgentLog -Name web -Level Warning | Format-List Timestamp, Level, Message`. A log entry has a time, a level, a
category and a message, and no event id.

| What you see | What it means | What to do |
| --- | --- | --- |
| The agent or proxy is gone when the script ends | A session lives in the PowerShell process that started it. `pwsh -File` exits after the script's last line, and the session stops with it. | Keep the process alive with a loop, and stop the session in `finally`. See [Keep a session running](../powershell/08-automation.md#keep-a-session-running). |
| A scheduled script hangs, or fails with `Cannot process command because of one or more missing mandatory parameters` | A command prompted for a parameter or a confirmation. With `-NonInteractive` the prompt is this error, and without it the script waits. | Start scripts with `pwsh -NoProfile -NonInteractive -File`, give every mandatory parameter, such as a log command's `-Name`, and give `-Confirm:$false` to commands that delete. |
| `Address already in use` from `Start-ZbxPassiveAgent` or `Start-ZbxPassiveProxy` | Another program listens on the port: Zabbix's own agent on 10050, or a Zabbix server on 10051, which is the passive proxy's default. | Give a free port with `-Port`, and the same port in the host's interface or in the proxy object. |
| A warning that the server's first answer was a refusal, such as `host [web-01] not found`, or that the server `closed the connection without answering` | The server doesn't know the host or the proxy under that name, or you created it a moment ago and the server hasn't refreshed its configuration yet. | Check the name with `Get-ZbxHost` or `Get-ZbxProxy`. For a new object, wait for the server's next configuration refresh (`CacheUpdateFrequency`, 10 seconds by default): the session keeps asking, and the warnings stop by themselves. |
| A session's log says the server refused something: `[redacted]` | The log masks a server's own words, because a server repeats parts of the request in them. | Read `(Get-ZbxActiveAgent -Name web).AgentStatus.LastRefusal`, or `(Get-ZbxActiveProxy -Name uplink).Status.LastRefusal`, or the warning that the `Start-` command wrote. |
| An active agent's values never arrive | The server gave the agent no active checks, or refused the values. | Read `(Get-ZbxActiveAgent -Name web).AgentStatus \| Format-List *`: `LastRefusal` has the server's reason, and `DeliveredCount` and `RejectedCount` count the values. The host needs items of type `ZabbixActive`, and its name must be the session's `-HostName`. |
| A passive agent's or a passive proxy's log says `Connection from <address> refused: peer_not_allowed` | The address isn't one the session admits. A server in a container connects from the container network's address. | Add the address or its network to `-AllowedPeer`, or to `-AllowedServer` for a proxy. |
| A passive proxy listens, but never gets a configuration, and its log shows nothing wrong | The session announces another version than the server's, and a server configures only a proxy of its own major and minor version. Or the server can't reach the address and port of the proxy object. | Compare `Get-ZbxProxy -Name <proxy> \| Format-List Name, Version, Compatibility, State` with `Get-ZbxApiVersion`: `Compatibility` must be `Current`. Start the session with `-Version (Get-ZbxApiVersion)`. |
| `Write-ZbxPassiveProxyHistory` or `Write-ZbxActiveProxyHistory` fails with `has no enabled item ... so its store refuses the value` | The session hasn't received a configuration that has the item yet, or the host isn't monitored by this proxy. A session started while the server is away has no configuration until the server is back. | Wait until `(Get-ZbxPassiveProxy -Name <session>).Configuration.HostsByName` has the host, and check the host's `-MonitoredBy Proxy -Proxy`. |
| `Send-ZbxProxyData` answers `failed`, with `current proxy version is not supported by server` | The command announces version 7.4 unless you say otherwise, and the server is older. | Pass `-Version (Get-ZbxApiVersion)`. |
| `'ZabbixWireClient' cannot start as it is set: PskIdentity: Pre-shared-key mode needs a PskIdentity`, or the same about `Psk`, or `Tls.PskIdentity and Tls.Psk are set together or not at all` | A command got `-Psk` without `-PskIdentity`, or the other way round. The message names the SDK's options, which have the parameters' names. | Give both parameters. Neither has a default. |
| `The pre-shared-key handshake was refused: handshake_failure(40)` | The server doesn't know the identity. The host has no key under it, or got it a moment ago and the server hasn't refreshed its configuration yet. | Check the host's `TlsPskIdentity` and `TlsAccept`, and for a new key wait for the server's next configuration refresh (`CacheUpdateFrequency`, 10 seconds by default). |
| `The pre-shared-key handshake was refused: decrypt_error(51)` | The identity is known, and the key differs. | Give the key the host has. |
| `The peer closed the connection without answering` from `Get-ZbxAgentItem` | The agent doesn't admit your address, or accepts only encrypted connections. | For a session of the modules, its log says which: `peer_not_allowed` or `unencrypted_not_allowed`. |
| A plugin fails the start with `... does not exist: a plugin is its project's dotnet publish output, in a folder named after it` | `-PluginPath` has no folder named after the plugin that holds the plugin's library. | Publish the plugin into `<PluginPath>/<Name>/`, so that `<Name>.dll` is in it. See [Load plugins](../powershell/06-agents.md#load-plugins). |
