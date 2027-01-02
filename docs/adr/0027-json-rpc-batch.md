<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 0027. A JSON-RPC batch on the API client

- **Status:** Accepted
- **Date:** 2026-12-11

## Context

The API client sends one JSON-RPC request per call. Provisioning a host costs three or four lookups that don't depend on
each other (its group, its templates, its proxy), and each is a round trip. JSON-RPC 2.0 lets a client send an array of
requests in one HTTP request. The known limitations listed a batch as an addition for after 1.0, waiting for a need. This
record reads what Zabbix does with an array at the three pinned releases, decides whether the client sends one, and gives
it a shape.

## What the sources say

| Source | What it says | Used in |
| --- | --- | --- |
| [JSON-RPC 2.0](https://www.jsonrpc.org/specification), sections 4.1, 5 and 6 | A client "MAY send an Array filled with Request objects". The server may process them "in any order and with any width of parallelism", and the responses "MAY be returned in any order within the Array": the client matches them "based on the id member". A request without an `id` is a notification, and gets no response, in a batch too. An array that isn't valid JSON, or is empty, gets one response object, not an array | §1, §3 |
| Zabbix 7.0.32 and 7.4.16, `ui/include/classes/core/CJsonRpc.php`, `execute()` (7.0: lines 60–115; 7.4: 58–108) | Each element of the array is validated, run (`callMethod`, 7.0: 99) and answered in turn, so the answers come in the request order. An array is answered with an array (7.0: 108–111); an element without an `id` runs and gets no answer (157–164) | §1, §3 |
| Zabbix 8.0.0, `CJsonRpc.php`, `execute()` (lines 58–199) | The whole array is authenticated once, from the request's one `Authorization` header (141–145). An element it refuses (not a request, an unknown method, a header on a method that takes none) is answered in the first loop (92–139); then the calls that need a session run in order (147–158), then those that don't (160–171). So the answers don't come in the request order. When the authentication fails, each call gets its error | §1, §3, §5 |
| Zabbix 7.0.32, 7.4.16 and 8.0.0, `ui/include/classes/api/clients/CLocalApiClient.php`, `callMethod()` | Each call runs in a database transaction of its own: `DBstart()` before the method, `DBend(true)` after it, and `DBend(false)` when it throws (7.0: 119–153; 8.0: 96–130). 7.0 and 7.4 authenticate each call (7.0: 105). 7.0 and 7.4 refuse an `Authorization` header on `user.login`, `user.checkAuthentication` and `apiinfo.version`; 8.0 on the first two (`CJsonRpc.php` 116–126). `user.logout` clears the session's user (8.0: `CUser.php` 2377), and 8.0 then answers the array's later calls "Session terminated" (`callMethod`, 75) | §1, §4, §5 |
| Zabbix, `ui/api_jsonrpc.php` (7.0.32 and 7.4.16: lines 49–74; 8.0.0: 49–81) | An exception no method caught is answered with `-32603` only when the request has an `id` at its top. An array has none, so an array that stops on one is answered with HTTP 200 and an empty body, after the calls before it have committed. The array runs in one PHP request, under the frontend's `memory_limit` and `max_execution_time` (`CFrontendSetup.php`) | §6 |
| Microsoft Graph, [JSON batching](https://learn.microsoft.com/graph/json-batching) and [batching with the SDKs](https://learn.microsoft.com/graph/sdks/batch-requests); the .NET SDK's [`BatchRequestContentCollection`](https://github.com/microsoftgraph/msgraph-sdk-dotnet-core/blob/main/src/Microsoft.Graph.Core/Requests/Content/BatchRequestContentCollection.cs) and [`BatchResponseContent`](https://github.com/microsoftgraph/msgraph-sdk-dotnet-core/blob/main/src/Microsoft.Graph.Core/Requests/Content/BatchResponseContent.cs) | Responses "might appear in a different order than the requests", matched by `id`; each has its own status, and the batch's 200 "doesn't indicate that the individual requests inside the batch succeeded". The SDK adds a request the same request builders describe (`AddBatchRequestStepAsync(RequestInformation)`, which returns the step's id), posts once, and reads each answer by id as a typed model (`GetResponseByIdAsync<T>`), which throws for a failed step. It splits past 20 requests | §2, §3 |
| Azure Storage, [`BlobBatchClient.SubmitBatchAsync`](https://learn.microsoft.com/dotnet/api/azure.storage.blobs.specialized.blobbatchclient.submitbatchasync), [`BlobBatch`](https://learn.microsoft.com/dotnet/api/azure.storage.blobs.specialized.blobbatch) and their [source](https://github.com/Azure/azure-sdk-for-net/tree/main/sdk/storage/Azure.Storage.Blobs.Batch/src) | `CreateBatch()` on the client. Each operation added returns a delayed response that "cannot be used until the batch has been submitted": read before, it throws `InvalidOperationException`. Submitting throws when the batch as a whole fails, and a failed operation throws only when the caller asks. A batch is submitted once, and a submitted batch can't be changed | §2, §6 |

## Decision

### 1. Zabbix runs a batch, and the client sends one

Every supported release takes an array and answers it with an array. The client sends the calls of a batch as one JSON
array in one HTTP POST. Every request in it has an `id`, so every call gets an answer: the client sends no notification.
An answer is matched to its call by `id`, never by its place in the array: 7.0 and 7.4 answer in the request order, and
8.0 answers the calls it refuses first.

A batch saves round trips. It isn't a transaction: Zabbix runs each call in its own, so a call that fails rolls back only
itself, and the calls after it still run.

### 2. A batch of typed calls

```csharp
ZabbixBatch batch = zabbix.CreateBatch();
ZabbixBatchCall<IReadOnlyList<ZabbixHostGroup>> groups = batch.Add(z => z.HostGroups
    .ListAsync(q => q.Filter.Name = ["Linux servers"]));
ZabbixBatchCall<IReadOnlyList<ZabbixTemplate>> templates = batch.Add(z => z.Templates
    .ListAsync(q => q.Filter.HostName = ["Linux by Zabbix agent"]));
await batch.SendAsync(cancellationToken);

ulong groupId = groups.Value[0].GroupId!.Value;
```

- `ZabbixClient.CreateBatch()` returns a new batch and sends nothing.
- `Add` takes a lambda that makes a call on the client it's given, and runs it at once. That client is this one, with its
  endpoint, credential and version, except that the requests made on it are held for the batch. So a batch takes every
  call the typed clients have, with their argument checks, version gate and result reading, and adds no member for each
  API method. `Add(Func<ZabbixClient, Task>)` takes a call with no result.
- `SendAsync` sends the held requests in one request, and returns when every call has its outcome. A batch is sent once:
  `Add` and `SendAsync` after it throw `InvalidOperationException`. A batch with nothing to send sends nothing.
- `Add` returns a `ZabbixBatchCall<TResult>`: `Value` is the result, or throws what the call would have thrown alone;
  `Exception` is that exception, or `null`; `IsCompleted` says whether the call has its outcome. Read before it has one,
  `Value` and `Exception` throw `InvalidOperationException`. It isn't a `Task`: a task awaited before its batch is sent
  would wait for ever.
- `ZabbixBatch` and `ZabbixBatchCall` have protected constructors and virtual members, so a test can replace them.

### 3. Each call's outcome is the one it would have had alone

- A result is read with the call's own type information, and its error object is a `ZabbixApiException` that names the
  call's method. A result the model can't read is that call's `JsonException`.
- One call's refusal doesn't fail the others.
- A call that fails before anything is sent (an argument, or a method or field its server's version doesn't have) has its
  outcome then, and isn't sent.
- A call the reply doesn't answer fails with `InvalidDataException`.

### 4. The version gate, and calls that are more than one request

- A call gated on the server's version waits for it. When the client hasn't read the version yet, `SendAsync` reads it
  first, and the calls waiting on it write their requests into the batch before it's sent.
- A request a call makes after its batch was sent (the next step of a method the SDK emulates, such as
  `host.massupdate` on 8.0, or the next source `Events.FindAsync` asks) is sent on its own, under the batch's token and
  its own. Every call works in a batch; the calls that are one request share its round trip.
- A method sent without a credential (`apiinfo.version`, `user.login`, `user.checkAuthentication`) is sent on its own, at
  once: the batch's `Authorization` header would make 7.0 and 7.4 refuse it.

### 5. Authentication, retries, deadlines and cancellation

- The batch carries one `Authorization` header, with the token the credential gives once for the batch.
- When every call is refused for its session, none of them ran: a login credential logs in again and the batch is sent
  once more, as a single call is.
- The resilience pipeline sees one request. `ZabbixHttp.Method` carries the method of a write when the batch holds one, so
  the retry gate never sends it twice, and a batch of reads is retried as a read is. Its deadline is the longest of its
  calls' deadlines ([0014](0014-connection-resilience.md)).
- `SendAsync`'s token cancels the request and every call still waiting on it. A call's own token ends that call's wait,
  and the request goes on for the others, so the server may still run it.

### 6. A batch that fails as a whole

- An HTTP failure, a deadline, a credential that gives no token, a reply that isn't the batch's (not JSON-RPC, an `id` it
  didn't send, or the same one twice), or one error object in place of an array (the server refused the array): every
  call fails with that exception, and `SendAsync` throws it. A refused array's error is a `ZabbixApiException` for each
  call, naming its method.
- An empty reply means the frontend stopped while it ran the calls: every call fails with an `InvalidDataException` that
  says the calls before the failure may have run, and `SendAsync` throws it.
- The client doesn't split a batch. Zabbix sets no limit on its length, and the limits that apply (`memory_limit`,
  `max_execution_time` and `post_max_size` of the one PHP request, the client's `MaxResponseContentBytes` for the reply)
  are the frontend's and the reply's, not a count.

### 7. Telemetry and health

Each call is one call to the API layer, as if sent alone: a span named for its method with its own request id, a
`rpc.client.call.duration` sample with its method and `error.type`, and its log events. The spans are siblings under the
caller's, as is the HTTP request's. The client's health check counts each call's outcome.

### 8. Clients without the SDK's transport

A client that isn't over the SDK's JSON-RPC transport, such as a subclass that replaces it in a test
([0022](0022-testing.md)), gives a batch whose calls run on the client itself, at once, and whose `SendAsync` waits for
them. `FakeZabbixApi` answers an array as the version it fakes does: 7.0 and 7.4 in the request order, 8.0 the calls it
has no answer for first.

### 9. Nothing for the PowerShell modules

A cmdlet makes its call and writes its objects as they come, and `Invoke-ZbxApi` takes one method. A batch would hold
every result until the reply. The need measured, lookups before a create, is a program's.

## Rejected

- **A batch whose clients return tasks (`batch.Hosts.ListAsync()`, completed when the batch is sent)**, as
  StackExchange.Redis's `IBatch` does. A task awaited before the batch is sent never completes, and the batch would need
  every client property generated a second time.
- **A request value for each method (`ToGetRequest`), as Graph's `ToGetRequestInformation`.** A second generated member
  beside every method, without the argument checks, version gate and result reading the method does.
- **`Add(method, parameters, parametersInfo, resultInfo)`.** Nothing ties a method to its parameters and its result, and
  the caller writes type information the clients hold. A method the clients don't name is still a batch call:
  `batch.Add(z => z.SendAsync(method, parameters))`.
- **Splitting a long batch, as Graph does past 20.** Zabbix sets no count, and a split makes one batch several requests.
- **Throwing from `SendAsync` for any failed call (Azure's `throwOnAnyFailure`).** Each call's `Value` throws its own.

## Consequences

- `Zabbix.Sdk` adds `ZabbixClient.CreateBatch()`, `ZabbixBatch`, `ZabbixBatchCall` and `ZabbixBatchCall<TResult>`. No call
  that exists changes.
- `FakeZabbixApi` answers an array.
- The API client's guide gains a section on batches, and the known limitation is removed.

## Amendment: the deadline, disposal, a failed version read, and what a batch shows

A review of the batch against the sources above found two defects and a shape gap. What changes:

- **The deadline is the sum of the calls' deadlines, not the longest** (§5). Zabbix runs a batch's calls one after another
  in one request (`CJsonRpc::execute()` at the three pinned releases), so ten reads that each answer inside the configured
  timeout could time out together, contrary to §3, and a batch of reads that timed out was run again whole. Each call
  brings the deadline `ZabbixClientOptions.Timeouts` names for its method, or the configured attempt and total timeouts;
  a batch whose every method is named carries the sum as `ZabbixHttp.Deadline`. The sum stops at 300 seconds, or at the longest
  deadline one of the batch's calls has when that is longer: the one request the calls run in is also what PHP's
  `max_execution_time` (300 seconds as Zabbix is installed) ends as a whole, so a longer sum is a wait for an answer that
  can't come ([0014](0014-connection-resilience.md)). No deadline passes the longest a timer runs (`int.MaxValue`
  milliseconds). `SendAsync` gets no deadline of its own: `WithTimeout(method, …)` sets a method's share,
  and the caller's token a shorter bound.
- **A batch is disposable** (§2). Until it's sent it holds each call's request, and a registration on the call's token,
  and nothing released them for a batch dropped before `SendAsync`: a worker's long-lived `stoppingToken` kept them as long
  as it lived. Disposing a batch not sent sends nothing, ends each call as cancelled, and releases the registrations;
  disposing one sent changes nothing. `Add` and `SendAsync` after it throw `ObjectDisposedException`. Azure's
  [`BlobBatch`](https://learn.microsoft.com/dotnet/api/azure.storage.blobs.specialized.blobbatch), whose delayed responses §2
  follows, is `IDisposable` too. `ZabbixBatch` is `IDisposable` and `IAsyncDisposable`, with the
  [dispose pattern](https://learn.microsoft.com/dotnet/standard/design-guidelines/dispose-pattern)'s protected virtual
  `Dispose(bool)` and `DisposeAsyncCore()` for an unsealed class, as `ZabbixClient` has: it holds the client, which is
  `IAsyncDisposable`, and the repository's rule holds such a type to both. `DisposeAsync` returns once every call has its
  outcome, which `Dispose` can't promise, since a cancelled call ends on the thread pool. Adding the interfaces after 1.0
  would have made every caller's batch a missing `using`.
- **A read of the version that fails fails the batch as a whole** (§4, §6). `SendAsync` returned normally when the calls
  waited on the version and its read failed, and sent the calls that didn't wait to the server that had just not
  answered. Now the batch isn't sent: every call fails with the read's exception, and `SendAsync` throws it.
- **What a batch shows** (§2, §5, §7). `ZabbixBatch.Calls` lists the calls in the order they were added, as Azure's batch
  counts its requests and Graph's content holds its steps. `ZabbixHttp.BatchMethods` carries a batch's methods, in order,
  on a batch's request only, so a handler or a strategy tells a batch from a single call. A batched call's span carries
  `zabbix.api.batch.size`, how many calls the request carried, because its duration is the whole batch's; the duration
  sample doesn't, so batching adds no series.
- **Not built: a warning for a call made on another client.** `batch.Add(_ => zabbix.Hosts.ListAsync())` compiles and
  sends the call on its own, at once. A compile-time rule needs an analyzer shipped in the package, which the SDK doesn't
  have; `ZBX1001` and `ZBX1002` are ids of generated `[Obsolete]` members, not analyzer rules
  ([known limitations](../reference/known-limitations.md#behaviour)).
