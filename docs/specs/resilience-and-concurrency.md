<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Resilience and concurrency

- **Applies to:** `Community.Zabbix.Sdk`, `Community.Zabbix.Wire`, `Community.Zabbix.Agent`, `Community.Zabbix.Proxy`, `Community.Zabbix.Testing`, `Community.Zabbix.Testing.Server`, PowerShell modules
- **Batch and wire timeouts** are defined in [ZabbixHttp.cs](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.Sdk/ZabbixHttp.cs) and [ZabbixConnectionOptions.cs](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.Wire/ZabbixConnectionOptions.cs). See also [known limitations](../reference/known-limitations.md).

The key words **MUST**, **MUST NOT**, **REQUIRED**, **SHOULD**, and **MAY** in this document are to be interpreted as described in RFC 2119 and RFC 8174 when, and only when, they appear in all capitals.

## 1. Retry and idempotency contract

Because every Zabbix JSON-RPC call is an HTTP `POST`, the HTTP verb **MUST NOT** be used to decide retry safety. The HTTP client checks cancellation and whether the request was sent. If it may have been sent, the method must be idempotent and the failure transient. Caller policy and the remaining retry budget can narrow these cases.

| Operation / failure | Retry eligibility | Rule |
| --- | :---: | --- |
| Idempotent API read (`*.get`, `apiinfo.version`, etc.) on a transient transport failure or `ZabbixApiErrorKind.Transient` (`-32603`) | Eligible | The configured retry policy and remaining budget decide whether to retry. A method with a deadline of its own, as `history.get` and `trend.get` have by default (100 s), isn't sent again after a timeout, because one attempt may use the whole deadline. Any other transient failure inside the deadline is still retried. |
| Non-idempotent API write (`*.create`, `*.update`, `*.delete`, etc.) classified as unsent | Eligible | The server could not have executed the write |
| Non-idempotent API write that **may have reached** the server | **No** | Never retried (sending `host.create` twice creates duplicate hosts) |
| `ZabbixBatch` containing *at least one* non-idempotent method | **No** (if sent) | `ZabbixHttp.Method` carries a write method whenever any item in the batch writes; `ZabbixHttp.BatchMethods` exposes the full list |
| HTTP name resolution, connection or secure connection failure classified as unsent | Eligible | The retry gate allows these even for a write when retries are enabled |
| A wire peer refusing the TLS handshake, or an API validation, permission or login error | **No** | Check the configuration or permissions before another attempt |
| PowerShell `-MaximumRetryCount` | Fixed delay | Zero by default. `-RetryIntervalSec` sets the usual interval. On the HTTP API a server `Retry-After` can determine the wait. Each transport applies its own retry rules. |

## 2. Timeout layering matrix

| Layer | Scope | Default / cap |
| --- | --- | --- |
| API per-method deadline (`ZabbixHttp.Deadline`) | A single call whose method is named in `ZabbixClientOptions.Timeouts` or isn't idempotent (`WriteTimeout`), and a batch in which every call is one of these | Replaces both attempt and total timeouts for the request. For a batch it's the capped sum below. |
| API batch deadline (internal batch ceiling in [ZabbixHttp.cs](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.Sdk/ZabbixHttp.cs)) | `ZabbixBatch` (PHP executes calls sequentially in one request) | Sum of call deadlines, capped at **300 s** (the PHP `max_execution_time` a Zabbix frontend is installed with, not PHP's own default) unless a single call in the batch declares a longer timeout |
| Wire node timeout (`ZabbixConnectionOptions.Timeout`) | One TCP connect/exchange attempt against one HA node | Worst-case single try = `nodes × Timeout` |
| Wire client total timeout (`Resilience.Request.TotalTimeout`) | Whole `ZabbixWireClient` call across retries | **30 s** (PowerShell wire commands have no total cap; agent/proxy loops retry until stopped) |
| Proxy configuration exchange (`ZabbixProxyUplink.ConfigurationTimeout`) | Connected exchange for large proxy configuration fetch | **600 s** (connect and handshake keep `Timeout`) |

## 3. Thread-safety and disposal matrix

Unless noted otherwise, static helpers and immutable value types/records are thread-safe.

| Type | Thread-safe for concurrent use? | Disposal requirement | Notes |
| --- | :---: | --- | --- |
| `ZabbixClient` | **Yes** (share one instance) | `await using` (if self-constructed) | Container-owned clients are disposed by the host; do not dispose them manually |
| `ZabbixWireClient` | **Yes** (share one instance) | `await using` (if self-constructed) | Each call opens its own connection; disposal releases certificate private keys |
| `ZabbixBatch` | `Add`: **Yes**, until `SendAsync` is called. `SendAsync`: once | `await using` / `SendAsync` | Concurrent `Add` calls are safe, but the order of `Calls` and of the request is then the order they ran in. Finish every `Add` before `SendAsync`: an `Add` after it throws `InvalidOperationException`. Calls must go through the lambda's client parameter (`ZBX2005`) |
| `ZabbixWatcher` | Safe to consume via single reader | **Required (`await using`)** | Async-only teardown (`IAsyncDisposable`); stops background polling cleanly |
| `ZabbixPushAgent` / `ZabbixActiveAgent` | **Yes** (run once per host) | `await using` | Calling `StopAsync` / disposing flushes durable/hybrid stores before exit |
| `ZabbixPassiveAgent` / `ZabbixActiveProxy` / `ZabbixPassiveProxy` / `ZabbixListener` | **Yes** (run once per host) | `await using` | Reads certificate/CRL files once at start; renew by recreating the instance |
| `ZabbixStore<T>` / `ZabbixHybridStore<T>` / `ZabbixFileStore` | Multi-writer, **single-consumer** lease model | **Required (`await using`)** | Async-only teardown (`IAsyncDisposable`); do not attach two competing consumers |
| `FakeZabbixApi` / `FakeZabbixServer` | Test-scoped setup then concurrent calls | `await using` (`FakeZabbixServer`) | `FakeZabbixServer` is `IAsyncDisposable`-only |

> [!NOTE]
> Generated API records compare list, dictionary, and JSON members by content. They remain immutable only as long as the caller does not mutate a list passed into `IReadOnlyList<T>`. See [Known limitations](../reference/known-limitations.md).
