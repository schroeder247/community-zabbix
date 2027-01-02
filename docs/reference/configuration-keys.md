<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->

# Configuration keys

Every key of the `Zabbix` configuration document: its type, its default, what it may hold, and what it does.
[Configuration](../sdk/13-configuration.md) shows how to bind the document, which call binds which section, and where to keep
secrets.

## Read the tables

Each section below first lists the paths it describes. A key of its table follows any of those paths: `Server` under
`Zabbix:WireClients:{name}` is `Zabbix:WireClients:{name}:Server`, or `Zabbix__WireClients__{name}__Server` as an environment
variable. Names in braces are yours.

| Type | How to write it |
| --- | --- |
| Duration | `hh:mm:ss`, such as `00:00:30`, or `d.hh:mm:ss`. A number alone is days. |
| List | A JSON array, or one key for each entry: `AllowedPeers:0`, `AllowedPeers:1`. |
| Name | One of the names in the table, in any case. Where it says "names", join several with a comma. |

- **Checks.** A component validates its options when the host starts, and the exception names each key that is wrong. An empty
  "Allowed" cell means that nothing but the type is checked.
- **Changes while it runs.** A component reads its keys once, when it's built or started, so a change takes a restart. The
  exceptions are the `Resilience` subsections and the connector endpoint's keys. Their sections say so.
- **Names.** The names of rows are read when you call the method that binds them. A row added later isn't registered.

## API clients

- `Zabbix:Client`
- `Zabbix:Clients:{name}`

Read once. [The API client](../sdk/02-api-client.md) describes what the client does with them.

| Key | Type | Default | Allowed | Meaning |
| --- | --- | --- | --- | --- |
| `Endpoint` | Address | None | Required. | The web frontend's address, or that of its `api_jsonrpc.php`. |
| `FrontendUri` | Address | The endpoint's folder | An absolute `http` or `https` address | Where the web frontend is, for links to its pages. |
| `ApiToken` | Text | None | No whitespace. Not beside a login or a credential given in code. | The API token. A secret. |
| `UserName` | Text | None | With `Password`, or not at all | The user who logs in, in place of a token. |
| `Password` | Text | None | With `UserName`, or not at all | The user's password. A secret. |
| `AllowUnencryptedCredentials` | `true` or `false` | `false` | | Whether a credential may go to another host over plain `http`. A loopback address is always allowed. |
| `ApplicationName` | Text | None | One word, such as `inventory-sync` or `inventory-sync/2.1` | Your application's name, first in the `User-Agent` of each request. |
| `MaxConnectionsPerServer` | Number | 100 | 0 or more | The most connections held open to the server. 0 is the platform's default. |
| `MaxResponseContentBytes` | Number | 134217728 (128 MiB) | 1 to 2147483647 | The largest reply the client reads. A larger one fails the call. |
| `Timeouts:{method}` | Duration | See [Default deadlines](api-client-options.md#default-deadlines) | More than zero. `{method}` is an API method's name, in any case. | The deadline of one API method, in place of the attempt and the total timeout. |
| `WriteTimeout` | Duration | `00:01:40` | More than zero | The deadline of a method that changes the server and has no key under `Timeouts`. |
| `Batch:BatchSize` | Number | None: everything in one call | 1 or more | The most objects one call sends. |
| `Batch:MaxDegreeOfParallelism` | Number | 1 | 1 or more | The most batches in flight at once. It changes nothing without a `BatchSize`. |
| `Batch:FailurePolicy` | Name | `Stop` | `Stop`, `Continue`, `Bisect`, `RetryIndividually` | What happens after the server refuses a batch. See [The API at scale](../sdk/04-api-at-scale.md). |

### Resilience of an API client

- `Zabbix:Client:Resilience`
- `Zabbix:Clients:{name}:Resilience`

**A change is picked up while the application runs.** These are the options of .NET's standard HTTP resilience handler, which checks
each value's range itself. [Change retries and timeouts](../sdk/02-api-client.md#change-retries-and-timeouts) says what is retried.

| Key | Type | Default | Allowed | Meaning |
| --- | --- | --- | --- | --- |
| `AttemptTimeout:Timeout` | Duration | `00:00:10` | Less than the total timeout | How long one attempt of a read may take. |
| `AttemptTimeout:Name` | Text | `Standard-AttemptTimeout` | | The strategy's name in telemetry. |
| `TotalRequestTimeout:Timeout` | Duration | `00:00:30` | More than the attempt timeout | How long a read may take in all, retries included. |
| `TotalRequestTimeout:Name` | Text | `Standard-TotalRequestTimeout` | | The strategy's name in telemetry. |
| `Retry:MaxRetryAttempts` | Number | 3 | 1 or more | How many times a failed read is sent again. |
| `Retry:Delay` | Duration | `00:00:02` | | The delay the backoff starts from. |
| `Retry:MaxDelay` | Duration | None | | The longest delay between two attempts. |
| `Retry:BackoffType` | Name | `Exponential` | `Constant`, `Linear`, `Exponential` | How the delay grows. |
| `Retry:UseJitter` | `true` or `false` | `true` | | Whether each delay varies at random. |
| `Retry:ShouldRetryAfterHeader` | `true` or `false` | `true` | | Whether a reply's `Retry-After` header sets the delay. |
| `Retry:Name` | Text | `Standard-Retry` | | The strategy's name in telemetry. |
| `CircuitBreaker:FailureRatio` | Number | 0.1 | | The share of calls that must fail before the circuit opens. |
| `CircuitBreaker:MinimumThroughput` | Number | 100 | | How many calls the sampling time must see before the circuit can open. |
| `CircuitBreaker:SamplingDuration` | Duration | `00:00:30` | At least twice the attempt timeout | The time over which failures are counted. |
| `CircuitBreaker:BreakDuration` | Duration | `00:00:05` | | How long the circuit stays open. |
| `CircuitBreaker:Name` | Text | `Standard-CircuitBreaker` | | The strategy's name in telemetry. |
| `RateLimiter:DefaultRateLimiterOptions:PermitLimit` | Number | 1000 | 1 or more | How many calls may run at once. |
| `RateLimiter:DefaultRateLimiterOptions:QueueLimit` | Number | 0 | 0 or more | How many calls may wait for a place. |
| `RateLimiter:DefaultRateLimiterOptions:QueueProcessingOrder` | Name | `OldestFirst` | `OldestFirst`, `NewestFirst` | Which waiting call goes first. |
| `RateLimiter:Name` | Text | `Standard-RateLimiter` | | The strategy's name in telemetry. |

## Wire clients

- `Zabbix:WireClient`
- `Zabbix:WireClients:{name}`

Read once: the client copies its options when it's built. See [The wire client](../sdk/05-wire-client.md). Its `Connection` and
`Resilience` keys are under [Connection](#connection) and [Resilience of the Zabbix protocol](#resilience-of-the-zabbix-protocol).

| Key | Type | Default | Allowed | Meaning |
| --- | --- | --- | --- | --- |
| `Server` | Text | None | One server or proxy, `host` or `host:port`, or the nodes of one cluster joined by `;` | Where requests go. The port is 10051 unless you give one. A client that only reads from agents needs none. |
| `Token` | Text | None | No whitespace | The API token for the requests that need one, such as the status and the queue. A secret. |
| `AllowUnencryptedCredentials` | `true` or `false` | `false` | | Whether the token may go to another host over an unencrypted connection. |
| `BatchSize` | Number | 250 | 1 or more | The most values one frame carries. |
| `MaxBatchBytes` | Number | 1073741824 (1 GiB) | 36 to 1073741824 | The most bytes one frame's JSON takes before compression. |
| `CheckTimeout` | Duration | `00:00:03` | Whole seconds, 1 to 600 | How long an agent may take to answer a check. |

## Push agents

- `Zabbix:PushAgents:{name}`

Read once. See [Agents](../sdk/07-agents.md). The other keys of a push agent are under [Store and send loop](#store-and-send-loop),
[Connection](#connection), [Meters](#meters), [Resilience of the Zabbix protocol](#resilience-of-the-zabbix-protocol), and, for its
`Trapper`, [Listeners](#listeners).

| Key | Type | Default | Allowed | Meaning |
| --- | --- | --- | --- | --- |
| `Name` | Text | The row's name | | What logs, metrics, and status call the agent. A registered agent's own name takes its place. |
| `HostName` | Text | The row's name | Required by typed polls and meters | The host, as Zabbix knows it, that typed polls and meters report for. |
| `ServerActive` | Text | None | Required. `host`, `host:port`, or `[ipv6]:port`, joined by `;` or `,` | Where the agent sends. `;` joins the nodes of one cluster, and `,` separates destinations that each get every value. |

## Active agents

- `Zabbix:ActiveAgents:{name}`

Read once. See [Answer the server's active checks](../sdk/07-agents.md#answer-the-servers-active-checks). The other keys of an active
agent are under [Store and send loop](#store-and-send-loop), [Connection](#connection), [Meters](#meters),
[Resilience of the Zabbix protocol](#resilience-of-the-zabbix-protocol), [Plugins](#plugins), and
[.NET applications](#net-applications).

| Key | Type | Default | Allowed | Meaning |
| --- | --- | --- | --- | --- |
| `Name` | Text | The row's name | | What logs, metrics, and status call the agent. A registered agent's own name takes its place. |
| `HostName` | Text | The row's name | Letters, digits, spaces, `.`, `_`, and `-`, at most 128 characters | The host, as the server knows it. |
| `ServerActive` | Text | None | Required. `host`, `host:port`, or `[ipv6]:port`, joined by `;` or `,` | The servers and proxies to ask for checks. `;` joins the nodes of one cluster, and `,` separates destinations. |
| `HostMetadata` | Text | None | | What the server registers the host by, in autoregistration. |
| `HostMetadataItem` | Text | None | An item key other than `agent.hostmetadata` | One of the agent's own items, whose value is the metadata when `HostMetadata` isn't set. |
| `ListenAddress` | Text | None | An IP address | The address of the host's passive agent, which autoregistration gives the host's interface. |
| `ListenPort` | Number | None: 10050 | 1 to 65535 | The port of the host's passive agent, which autoregistration gives the host's interface. |
| `RefreshInterval` | Duration | `00:00:05` | Whole seconds, 1 to 86400 | How often the agent asks for its items. |
| `HeartbeatInterval` | Duration | `00:01:00` | Zero, or whole seconds from 1 to 3600 | How often the agent sends a heartbeat. Zero turns it off. |
| `CheckTimeout` | Duration | `00:00:03` | More than zero | How long a check may take when the server doesn't say. |
| `MaxConcurrentChecks` | Number | Four for each processor, and at least 4 | 1 to 65536 | How many checks run at once. |
| `KeyRules` | List | Empty: every key but `system.run` | `AllowKey=` and `DenyKey=` lines. Rules that allow every key are refused. | Which keys the agent answers. The first rule that matches decides. |
| `IncludeBundledItems` | `true` or `false` | `true` | | Whether the agent answers the [bundled items](bundled-items.md). |
| `WaitForServerAtStart` | `true` or `false` | `false` | | Whether the start waits for the server's first answer. |

## Passive agents

- `Zabbix:PassiveAgents:{name}`

Read once, at start. See [Answer the server's polls](../sdk/07-agents.md#answer-the-servers-polls). A passive agent is a listener, so
it also has every key under [Listeners](#listeners), in its own row. Its other keys are under [Plugins](#plugins) and
[.NET applications](#net-applications).

| Key | Type | Default | Allowed | Meaning |
| --- | --- | --- | --- | --- |
| `Name` | Text | The row's name | | What logs, metrics, and status call the agent. A registered agent's own name takes its place. |
| `HostName` | Text | The row's name | | What the item `agent.hostname` answers. |
| `CheckTimeout` | Duration | `00:00:03` | More than zero | How long a check may take when the request doesn't say. |
| `KeyRules` | List | Empty: every key but `system.run` | `AllowKey=` and `DenyKey=` lines. Rules that allow every key are refused. | Which keys the agent answers. The first rule that matches decides. |
| `IncludeBundledItems` | `true` or `false` | `true` | | Whether the agent answers the [bundled items](bundled-items.md). |

## Proxies

- `Zabbix:Proxies:{name}`

Read once. See [Proxies](../sdk/11-proxies.md). A proxy's other keys are under [Connection](#connection),
[Resilience of the Zabbix protocol](#resilience-of-the-zabbix-protocol), and, for its `Trapper`, [Listeners](#listeners).

| Key | Type | Default | Allowed | Meaning |
| --- | --- | --- | --- | --- |
| `Mode` | Name | `Active` | `Active`, `Passive` | Whether the proxy connects to its server or the server connects to it. |
| `Name` | Text | The row's name | | What logs, metrics, and status call the proxy. A registered proxy's own name takes its place. |
| `HostName` | Text | The proxy's name | Not blank | The proxy's name on the server, where it differs. A passive proxy sends no name. |
| `Server` | Text | None | Required. Active: one server, or the nodes of one cluster joined by `;`. Passive: addresses, CIDR blocks, and DNS names, joined by `,`. | The server an active proxy reports to, or the addresses a passive proxy's server connects from. |
| `Version` | Text | Active: `7.4.0` | `major.minor` or `major.minor.patch`. Required by a passive proxy. | The version the proxy announces. An active proxy takes the server's when it's refused. |
| `ConfigurationInterval` | Duration | `00:00:10` | More than zero | How often an active proxy asks for its configuration. |
| `DataInterval` | Duration | `00:00:01` | More than zero | How often an active proxy sends its data when nothing more waits. |
| `PageSize` | Number | 1000 | 1 to 100000 | The most values one page carries. |
| `OfflineBuffer` | Duration | `01:00:00` | 1 hour to 30 days | How long values that can't be sent are kept. Older ones are dropped. |
| `DrainTimeout` | Duration | `00:00:30` | Zero or more | How long a stopping proxy goes on sending what it holds. |
| `MaxItems` | Number | 100000. None for the history of a hybrid store. | 1 or more | The most values the store holds. |
| `FullMode` | Name | `DropOldest` | `Wait`, `DropOldest`, `DropWrite`, and `DropNewest` with a memory store without `MemoryBufferSize` | What a full store does. |
| `MemoryBufferSize` | Number | None. 16 MiB with a hybrid store. | 131072 (128 KiB) or more | The most bytes of memory that waiting values take. |
| `MemoryBufferAge` | Duration | None | 10 minutes to 10 days, and at most `OfflineBuffer` | How long a value waits in a hybrid store's memory before the store moves to disk. |
| `UseTrapper` | `true` or `false` | `false` | | Whether an active proxy opens its `Trapper`. A passive proxy always does. |
| `WaitForServerAtStart` | `true` or `false` | `false` | | Whether an active proxy's start waits for the server's first answer. |

## Store and send loop

- `Zabbix:PushAgents:{name}`
- `Zabbix:ActiveAgents:{name}`

Read once. They're the same for each of an agent's destinations, which has a store and a send loop of its own. See
[Send through the send loop](../sdk/07-agents.md#send-through-the-send-loop) and [Stores](../sdk/09-stores.md).

| Key | Type | Default | Allowed | Meaning |
| --- | --- | --- | --- | --- |
| `MaxItems` | Number | 100000 | 1 or more | The most values a store holds. |
| `FullMode` | Name | `DropOldest` | `DropOldest`, `DropWrite`, and `DropNewest` with a memory store without `MemoryBufferSize`. `Wait` is refused. | What a full store drops. |
| `MemoryBufferSize` | Number | 16 MiB for an active agent and for any hybrid store. None for a push agent's memory store. | 131072 (128 KiB) or more | The most bytes of memory that waiting values take. |
| `MemoryBufferAge` | Duration | None | 10 minutes to 10 days | How long a value waits in a hybrid store's memory before the store moves to disk. |
| `Send:BatchSize` | Number | 250 | 1 to 100000 | The most values one frame carries. |
| `Send:FlushInterval` | Duration | `00:00:05` | More than zero | How long a batch that isn't full waits. |
| `Send:DrainTimeout` | Duration | `00:00:10` | Zero or more | How long a stopping agent goes on delivering. |

## Meters

- `Zabbix:PushAgents:{name}:Meters`
- `Zabbix:ActiveAgents:{name}:Meters`
- `Zabbix:ActiveAgents:{name}:DotNetApplications:Meters`
- `Zabbix:PassiveAgents:{name}:DotNetApplications:Meters`

Read once. The first two are for the application's own instruments
([Send or answer your application's metrics](../sdk/07-agents.md#send-or-answer-your-applications-metrics)), and the last two for
those of the .NET applications on the host ([.NET applications](../sdk/10-dotnet-applications.md)).

| Key | Type | Default | Allowed | Meaning |
| --- | --- | --- | --- | --- |
| `Interval` | Duration | `00:00:30`. `00:00:10` under `DotNetApplications`. | More than zero. Whole seconds under `DotNetApplications`. | How often the instruments are read. |
| `MaxSeriesPerInstrument` | Number | 100 | 1 or more | The most series one instrument makes. |
| `HistogramStatistics` | Names | `Summary, Percentiles` | `None`, `Count`, `Sum`, `Minimum`, `Maximum`, `Summary`, `Percentile50`, `Percentile95`, `Percentile99`, `Percentiles`, `Buckets` | The keys a histogram gives. |
| `Instruments:{instrument}:Tags` | List | Empty | No empty or repeated name | The instrument's tags, in the order of the key's parameters. |
| `Instruments:{instrument}:BucketBoundaries` | List | Empty: the instrument's own | Finite numbers, each greater than the one before | A histogram's bucket boundaries. |
| `Instruments:{instrument}:HistogramStatistics` | Names | The agent's | The same names | The keys this histogram gives. |
| `Instruments:{instrument}:MaxSeries` | Number | The agent's | 1 or more | The most series this instrument makes. |

## Listeners

- `Zabbix:Listeners:{name}`
- `Zabbix:PassiveAgents:{name}`
- `Zabbix:PushAgents:{name}:Trapper`
- `Zabbix:Proxies:{name}:Trapper`

Read once, at start: a change doesn't move the port or change who may connect. See [Listeners](../sdk/12-listeners.md).

| Key | Type | Default | Allowed | Meaning |
| --- | --- | --- | --- | --- |
| `Address` | Text | `0.0.0.0` | IP addresses, joined by `,` | The addresses to listen on. |
| `Port` | Number | 10051. 10050 for a passive agent. | 0 to 65535 | The port of every address. 0 takes a free one. |
| `AllowedPeers` | List | Empty | Addresses, CIDR blocks, and DNS names. Required, except by a passive proxy's `Trapper`, which also admits the proxy's `Server`. | Who may connect. |
| `MaxConcurrentConnections` | Number | 256 | 1 to 65536 | How many connections are served at once. The rest wait. |
| `MaxConnectionsPerPeer` | Number | 16 | 1 to 65536 | How many connections one address may hold. More are refused. |
| `MaxPayloadBytes` | Number | 16777216 (16 MiB) | 1 to 2147483591 | The largest request accepted. |
| `Timeout` | Duration | `00:00:30` | More than zero | How long one request may take, from the connection to the reply. |
| `Compress` | `true` or `false` | `false` | | Whether replies are compressed. |
| `TlsAccept` | Names | `Unencrypted` | `Unencrypted`, `Psk`, `Certificate` | Which kinds of connection are accepted. |
| `AllowedPsks:{identity}` | Text | None | 32 to 512 hex digits, an even number | The pre-shared key of one peer, by its identity. A secret. |

## Connection

- `Zabbix:WireClient:Connection`
- `Zabbix:WireClients:{name}:Connection`
- `Zabbix:PushAgents:{name}:Connection`
- `Zabbix:ActiveAgents:{name}:Connection`
- `Zabbix:Proxies:{name}:Connection`

Read once. They say how the component connects to a server, proxy, or agent.

| Key | Type | Default | Allowed | Meaning |
| --- | --- | --- | --- | --- |
| `Timeout` | Duration | `00:00:10` | More than zero, at most about 24.8 days | How long one attempt on one node may take. |
| `Compress` | `true` or `false` | `false` | | Whether a request is compressed when that makes it smaller. |
| `MaxPayloadBytes` | Number | 16 MiB, and 128 MiB for a proxy's configuration | 1 to 2147483591 | The largest reply accepted. Set, it limits the configuration too. |

## TLS

- `Zabbix:WireClient:Connection:Tls`
- `Zabbix:WireClients:{name}:Connection:Tls`
- `Zabbix:PushAgents:{name}:Connection:Tls`
- `Zabbix:ActiveAgents:{name}:Connection:Tls`
- `Zabbix:Proxies:{name}:Connection:Tls`
- `Zabbix:Listeners:{name}:Tls`
- `Zabbix:PassiveAgents:{name}:Tls`
- `Zabbix:PushAgents:{name}:Trapper:Tls`
- `Zabbix:Proxies:{name}:Trapper:Tls`

Read once. See [TLS and PSK](../sdk/14-tls-and-psk.md). The side that connects chooses with `Mode`. A listener leaves `Mode` alone and
says what it accepts with `TlsAccept`, and a key or certificate that `TlsAccept` doesn't include is refused.

| Key | Type | Default | Allowed | Meaning |
| --- | --- | --- | --- | --- |
| `Mode` | Name | `Unencrypted` | `Unencrypted`, `Psk`, `Certificate`. Only `Unencrypted` on a listener. | How the connection is protected. |
| `PskIdentity` | Text | None | At most 128 characters and 512 bytes of UTF-8. With `Psk`. | The identity of the pre-shared key. |
| `Psk` | Text | None | 32 to 512 hex digits, an even number. With `PskIdentity`. | The pre-shared key. A secret. |
| `CertificateFile` | Text | None | Required with a certificate, unless code gives it | The component's own certificate, a PEM file. |
| `KeyFile` | Text | None | With `CertificateFile` | The certificate's private key, a PEM file. |
| `CaFile` | Text | None | Required by `Mode` `Certificate`, unless code gives the authorities | The authorities that may sign the peer's certificate, a PEM file. The system's own aren't used. |
| `CrlFile` | Text | None | Only with a certificate | Revocation lists, a PEM file. Without it, revocation isn't checked. |
| `PeerCertificateIssuer` | Text | None | Only with a certificate | The issuer the peer's certificate must have. |
| `PeerCertificateSubject` | Text | None | Only with a certificate | The subject the peer's certificate must have. |

## Resilience of the Zabbix protocol

- `Zabbix:WireClient:Resilience`
- `Zabbix:WireClients:{name}:Resilience`
- `Zabbix:PushAgents:{name}:Resilience`
- `Zabbix:ActiveAgents:{name}:Resilience`
- `Zabbix:Proxies:{name}:Resilience`

**A change is picked up while the component runs.** See [Tune how an agent retries](../sdk/07-agents.md#tune-how-an-agent-retries).
Each component reads only the roles it has:

- `Request` is a wire client's calls.
- `Config` is an active agent asking for its items, and an active proxy asking for its configuration.
- `Upload` is the values a push agent, an active agent, or an active proxy sends.
- A passive proxy reads none of them, because its server connects to it.

Where one row names three keys, its defaults are in the same order. Polly checks each value's range.

| Key | Type | Default | Allowed | Meaning |
| --- | --- | --- | --- | --- |
| `Request:Retry:MaxRetryAttempts`, `Config:Retry:MaxRetryAttempts`, `Upload:Retry:MaxRetryAttempts` | Number | 3; 2147483647; 2147483647 | 1 or more | How many times the request is tried again. A batch is dropped when its `Upload` retries run out. |
| `Request:Retry:Delay`, `Config:Retry:Delay`, `Upload:Retry:Delay` | Duration | `00:00:02`; `00:00:02`; `00:00:00.5000000` | | The delay the backoff starts from. |
| `Request:Retry:MaxDelay`, `Config:Retry:MaxDelay`, `Upload:Retry:MaxDelay` | Duration | None; `00:01:00`; `00:00:05` | | The longest delay between two attempts. |
| `Request:Retry:BackoffType`, `Config:Retry:BackoffType`, `Upload:Retry:BackoffType` | Name | `Exponential` for each | `Constant`, `Linear`, `Exponential` | How the delay grows. |
| `Request:Retry:UseJitter`, `Config:Retry:UseJitter`, `Upload:Retry:UseJitter` | `true` or `false` | `true` for each | | Whether each delay varies at random. |
| `Request:Retry:Name`, `Config:Retry:Name`, `Upload:Retry:Name` | Text | `Retry` for each | | The strategy's name in telemetry. |
| `Request:TotalTimeout`, `Config:TotalTimeout`, `Upload:TotalTimeout` | Duration | `00:00:30`; none; none | 10 milliseconds to 1 day | How long the attempts and delays may take in all. |

## Connector endpoints

- `Zabbix:Connector`
- `Zabbix:Connectors:{name}`

**A change reaches the next request**, so a rotated token needs no restart. See
[Receive a connector's stream](../sdk/12-listeners.md#receive-a-connectors-stream). Set a token, a list of peers, or
`AllowAnonymous`: the endpoint refuses to start without one of them. With a token and a list, a request needs both.

| Key | Type | Default | Allowed | Meaning |
| --- | --- | --- | --- | --- |
| `BearerToken` | Text | None | | The token the connector object sends. A secret. |
| `AllowedPeers` | List | Empty | Addresses, CIDR blocks, and DNS names | Who may post. |
| `AllowAnonymous` | `true` or `false` | `false` | | Whether anyone may post, where your application's own authorization guards the endpoint. |

## Plugins

- `Zabbix:ActiveAgents:{name}:Plugins`
- `Zabbix:PassiveAgents:{name}:Plugins`

Read once, when `AddPlugins` is called. Each plugin's own settings go beside these two keys, under the plugin's name, and aren't
listed here. See [Load keys from plugins](../sdk/08-custom-items.md#load-keys-from-plugins).

| Key | Type | Default | Allowed | Meaning |
| --- | --- | --- | --- | --- |
| `Path` | Text | None | Required when `Assemblies` names a plugin | The folder that holds one folder for each plugin. |
| `Assemblies` | List | Empty | | The plugins to load, in order, by their assemblies' names. A plugin nothing names isn't loaded. |

## .NET applications

- `Zabbix:ActiveAgents:{name}:DotNetApplications`
- `Zabbix:PassiveAgents:{name}:DotNetApplications`

Read once, when the agent is built. See [.NET applications](../sdk/10-dotnet-applications.md#configure-it). The `Meters` keys are
under [Meters](#meters).

| Key | Type | Default | Allowed | Meaning |
| --- | --- | --- | --- | --- |
| `Applications` | List | Empty: every application | Names, each with at most one `*` | The applications the agent answers for. |
| `MaxApplications` | Number | 50 | 1 to 1000 | How many applications the agent reads at once, its own not counted. |
| `MaxHistograms` | Number | 20 | 1 to 1000, and at most `MaxTimeSeries` | How many histogram series an application's runtime tracks for the agent. |
| `MaxTimeSeries` | Number | 1000 | 1 to 100000 | How many series, histograms' included, an application's runtime tracks for the agent. |
| `IncludeDefaultMeters` | `true` or `false` | `true` | | Whether the agent reads the meters of the runtime, ASP.NET Core, and `HttpClient`. |
| `MeterNames` | List | Empty | Names, each with a `*` only at its end, and no comma, semicolon, backslash, quote, or line break | The other meters to read. A prefix such as `Orders*` needs .NET 9 or later in the application. |
| `IncludeCommandLine` | `true` or `false` | `false` | | Whether `dotnet.app.info` reports an application's command line, which can hold a secret. |
