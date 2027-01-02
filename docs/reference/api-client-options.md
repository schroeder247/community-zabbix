<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->

# Options of the API client

Look up a builder's verb, how a value is written in a request, an exception, or a default.
[The API client](../sdk/02-api-client.md) teaches the client, and [Configuration keys](configuration-keys.md#api-clients) lists the
same options as keys of a configuration file.

## Builder verbs

`ZabbixClient.CreateBuilder()` and `AddZabbixClient` give a builder with these verbs. They apply in the order you call them:

| Verb | What it sets |
| --- | --- |
| `WithEndpoint` | The frontend's address or the JSON-RPC endpoint, as a `Uri` or as text. |
| `WithToken`, `WithLogin`, `WithCredential` | The credential: an API token, a user's name and password, or a `ZabbixCredential`. A later one replaces an earlier one. See [Authenticate](../sdk/02-api-client.md#authenticate). |
| `AllowUnencryptedCredentials` | Lets the credential go over plain `http` to another host. |
| `WithFrontend` | Where the web frontend is, when it isn't at the endpoint's folder. |
| `WithMaxConnectionsPerServer`, `WithMaxResponseContentBytes` | The most connections to the server, and the largest reply the client reads: 16 MiB by default and at most 64 MiB. All clients in the process share a 128 MiB response-buffer budget. |
| `WithProxy`, `WithClientCertificate`, `ConfigureSocketsHttpHandler` | A proxy, a client certificate for mutual TLS, or any other setting of the client's `SocketsHttpHandler`. See [Use a proxy or a client certificate](../sdk/02-api-client.md#use-a-proxy-or-a-client-certificate). |
| `WithTimeout` | How long a call may take, retries included, or how long one method's calls may take. See [Change retries and timeouts](../sdk/02-api-client.md#change-retries-and-timeouts). |
| `ConfigureResilience`, `AddResilience`, `ConfigureHttpClientBuilder` | The standard resilience handler's options, a strategy that runs inside it, and the builder of the client's `HttpClient`. See [Change retries and timeouts](../sdk/02-api-client.md#change-retries-and-timeouts). |
| `Configure` | Any option, through a delegate. [Configuration](../sdk/13-configuration.md) lists the options. |
| `Bind`, `BindConfiguration` | The options in a configuration section, keyed by their names: a section you hold, or the path of one in the host's configuration. |
| `UseLogging`, `UseTimeProvider`, `UseMeterFactory` | Where the client logs, the clock it reads, and the meters it counts on. Only the builder from `CreateBuilder()` has these: in a host, the client uses the host's. |

## Constructors

Without a builder, a constructor takes what it needs, and throws `ArgumentException` when the options don't validate:

| Constructor | What it takes |
| --- | --- |
| `new ZabbixClient(endpoint, token)` | The address, and an API token, a `NetworkCredential` or a `ZabbixCredential`. |
| `new ZabbixClient(options)` | A `ZabbixClientOptions`, with the address and the credential in it. |
| `new ZabbixClient(endpoint, credential, options)` | The address and a `ZabbixCredential`, and options for the rest. The address replaces the options' own, and options that carry a credential too are refused. |
| `new ZabbixClient(options, loggers, time, meters)` | The options, and the application's logging, clock and meters, each of which may be `null`. |

The client copies the options, so a later change to them doesn't reach it.

## Values in a request

A value nested in a request needs no `new`:

| Value | How you write it |
| --- | --- |
| A group, a template, or another object named by its id | The id: `Groups = [web]` |
| A tag | A pair: `Tags = [("env", "prod")]` |
| A user macro | A pair, the name bare: `Macros = [("SNMP_COMMUNITY", "public")]` sends `{$SNMP_COMMUNITY}`. A context goes after a colon: `"LOW_SPACE_LIMIT:/tmp"`. A regular expression context needs the name as a `ZabbixMacroName`, which a pair doesn't take: `new() { Macro = ZabbixMacroName.Parse("PASS").WithRegexContext("^db"), Value = "x" }` sends `{$PASS:regex:"^db"}` |
| A low-level discovery macro | Its bare name, which converts to a `ZabbixLldMacroName`: `Macro = "FSNAME"` sends `{#FSNAME}` |
| A color: a graph item's, or a map's shape, line or link | A `ZabbixColor`: `Color = ZabbixColor.Parse("1A7C11")`, or `ZabbixColor.FromRgb(0x1A, 0x7C, 0x11)` |
| A time period: when a user's media is active, or the working time in the settings | A `ZabbixTimePeriod`: `Period = ZabbixTimePeriod.Parse("1-5,09:00-18:00")`, or `ZabbixTimePeriod.Create(ZabbixTimePeriodRange.Create(DayOfWeek.Monday, DayOfWeek.Friday, TimeSpan.FromHours(9), TimeSpan.FromHours(18)))` |
| A switch the API writes as 0 or 1 | A `bool`: `true` or `false` |
| A choice the API writes as a number | The field's enum: `Status = ZabbixHostStatus.Disabled`, `Type = ZabbixInterfaceType.Snmp` |
| A host's interface | `ZabbixInterface.Agent`, `Snmp`, `Ipmi`, or `Jmx`, at an `IPAddress` or a DNS name, on the port Zabbix uses for the kind unless you pass one |
| An item's update interval | A `TimeSpan`: `Delay = TimeSpan.FromMinutes(5)` sends `5m`. For a macro or a flexible interval, `ZabbixInterval.Parse("1m;10s/1-5,09:00-18:00")` |
| A length of time: how long an item's history and trends are kept, a timeout, a discovery rule's lifetime, an action's escalation period, and every other time unit the API takes | A `TimeSpan`: `History = TimeSpan.FromDays(90)` sends `90d`. For a macro, `ZabbixDuration.Parse("{$HISTORY}")` |
| A port: an interface's, a proxy's, a script's, a user directory's, or a media type's SMTP port | A number: `Port = 10050`. For a macro, `ZabbixPort.Parse("{$AGENT_PORT}")`, which a factory's interface takes with `with { Port = … }` |
| An item's key | A `ZabbixItemKey`: `Key = ZabbixItemKey.Create("vfs.fs.size", "/", "pfree")`, or a typed key's `Key` |
| The hosts that may send to a trapper item | Addresses and blocks: `TrapperHosts = [IPNetwork.Parse("10.0.0.0/8"), IPAddress.IPv6Loopback]`. For a DNS name or a macro, `ZabbixPeer.Parse("monitor.example")`, and for Zabbix's list, `ZabbixPeer.ParseList("10.0.0.0/8, ::1")` |
| The days or months a maintenance period or a report runs on | A set: `DayOfWeek = ZabbixWeekdays.Monday \| ZabbixWeekdays.Friday`, `Month = ZabbixMonths.December` |

[Create and update objects](../sdk/02-api-client.md#create-and-update-objects) shows them in whole requests.

## Exceptions

| Failure | Exception |
| --- | --- |
| The server answered with an error object | `ZabbixApiException`: `Kind`, `Code`, `ServerMessage`, `Detail`, `ParameterPath`, `Reason`, `Error`, `Method`, `IsTransient` |
| The server's version lacks the method or field | `ZabbixVersionException`, before the request |
| The request couldn't be sent, the reply is an HTTP error status, the circuit is open, or the concurrency limit is reached | `HttpRequestException` |
| The call passed its deadline | `TimeoutException` |
| A session credential's user must complete multi-factor authentication, which the API can't | `ZabbixMfaRequiredException`, an `AuthenticationException` |
| The reply isn't JSON-RPC (the frontend's HTML page, when the endpoint lacks `api_jsonrpc.php`), has the wrong shape, is larger than `MaxResponseContentBytes`, or exceeds the shared response-buffer budget | `InvalidDataException`. For a reply that isn't JSON-RPC, the message names the endpoint and the `api_jsonrpc.php` to use. |
| The reply opens as JSON and then isn't, or its `result` doesn't fit the record | `JsonException` |

[Handle errors](../sdk/02-api-client.md#handle-errors) shows how to catch one, and
[Troubleshooting](troubleshooting.md#the-api) says what to do about it.

## Default deadlines

| Call | Default deadline | Change it with |
| --- | --- | --- |
| A read | 10 seconds an attempt, 30 seconds in all, retries included | `ConfigureResilience`, or `Resilience` in configuration |
| A write, such as `host.create` | 100 seconds, tried once | `WriteTimeout` |
| `history.get`, `trend.get` | 100 seconds, retries included | `WithTimeout(method, timeout)`, or `Timeouts:history.get` |
| `configuration.import`, `configuration.importcompare`, `configuration.export`, `history.clear`, and the `massadd`, `massupdate`, `massremove` and `propagate` methods | 300 seconds; a read among them may retry within it | `WithTimeout(method, timeout)`, or `Timeouts:<method>` |

[Change retries and timeouts](../sdk/02-api-client.md#change-retries-and-timeouts) says why a write gets longer than a read.

## Resilience defaults

For a read, the client keeps the defaults of .NET's standard resilience handler:

| Setting | Default |
| --- | --- |
| `AttemptTimeout` | 10 seconds |
| `TotalRequestTimeout` | 30 seconds |
| `Retry` | Three retries, with exponential backoff and jitter |
| `CircuitBreaker` | On |
| `RateLimiter` | A concurrency limit of 1,000 calls, with no queue |

[Resilience of an API client](configuration-keys.md#resilience-of-an-api-client) has every value, as a configuration key.
