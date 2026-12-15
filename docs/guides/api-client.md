<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
-->
# The API client

`ZabbixClient` calls the Zabbix JSON-RPC API on Zabbix 7.0, 7.4, and 8.0. Use it to read and change hosts, items, and every other
API object, and to link to their pages in the web frontend. To send values or read an agent, use
[`ZabbixWireClient`](wire-client.md) instead.

```bash
dotnet add package Community.Zabbix.Sdk
```

```csharp
using Community.Zabbix;

string token = Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!;
await using var zabbix = new ZabbixClient("https://zabbix.example/", token);

Console.WriteLine(await zabbix.GetApiVersionAsync());

var hosts = await zabbix.Hosts.GetAsync(q =>
{
    q.Search.VisibleName = "web";
    q.Limit = 10;
});

foreach (ZabbixHost host in hosts)
    Console.WriteLine($"{host.HostId} {host.VisibleName}");
```

Never put a token in your source. Requests go through the platform's HTTP pipeline: `IHttpClientFactory` and the standard resilience
handler.

`using Community.Zabbix;` is the only `using` this needs. The requests, parameters, filters and searches a call fills
(`ZabbixHostGetParameters`, `ZabbixHostCreateRequest`) are in `Community.Zabbix.Requests`. A lambda or a target-typed `new()`
reaches them without naming them. Add `using Community.Zabbix.Requests;` only in a file that names one.

## Create a client

Pass the frontend's address and an API token. You must dispose a client you construct. It behaves the same as one you
[register in a host](#in-an-application-with-a-host).

- An address whose path names no `.php` script gets the frontend's `api_jsonrpc.php`: `https://zabbix.example/zabbix/` posts to
  `https://zabbix.example/zabbix/api_jsonrpc.php`.
- An address that names a script is used as given. `ZabbixClientOptions.GetApiEndpoint` returns what an address becomes.

To set more than the address and the credential, use the builder:

```csharp
using ILoggerFactory loggers = LoggerFactory.Create(logging =>
{
    logging.AddConsole().EnableRedaction();
    logging.Services.AddRedaction(redaction => redaction.SetZabbixRedactors());
});

await using ZabbixClient zabbix = ZabbixClient.CreateBuilder()
    .WithEndpoint("https://zabbix.example/")
    .WithToken(token)
    .WithMaxConnectionsPerServer(20)
    .UseLogging(loggers)
    .Build();
```

Each of these gives the same client, with the same HTTP pipeline and resilience:

| To | Use |
| --- | --- |
| Pass the address and a credential | `new ZabbixClient(endpoint, token)`, with a `NetworkCredential` or a `ZabbixCredential` in place of the token if you need one |
| Set more | `ZabbixClient.CreateBuilder()`, its verbs, and `Build()` |
| Share a client in an application with a host | `AddZabbixClient`, with the same verbs. See [In an application with a host](#in-an-application-with-a-host). |

The builder's verbs apply in the order you call them:

| Verb | What it sets |
| --- | --- |
| `WithEndpoint` | The frontend's address or the JSON-RPC endpoint, as a `Uri` or as text. |
| `WithToken`, `WithLogin`, `WithCredential` | The credential: an API token, a user's name and password, or a `ZabbixCredential`. A later one replaces an earlier one. See [Authenticate](#authenticate). |
| `AllowUnencryptedCredentials` | Lets the credential go over plain `http` to another host. |
| `WithFrontend` | Where the web frontend is, when it isn't at the endpoint's folder. |
| `WithMaxConnectionsPerServer`, `WithMaxResponseContentBytes` | The most connections to the server, and the largest reply the client reads. |
| `WithProxy`, `WithClientCertificate`, `ConfigureSocketsHttpHandler` | A proxy, a client certificate for mutual TLS, or any other setting of the client's `SocketsHttpHandler`. See [Use a proxy or a client certificate](#use-a-proxy-or-a-client-certificate). |
| `WithTimeout` | How long a call may take, retries included, or how long one method's calls may take. See [Change retries and timeouts](#change-retries-and-timeouts). |
| `ConfigureResilience`, `AddResilience`, `ConfigureHttpClientBuilder` | The standard resilience handler's options, a strategy that runs inside it, and the builder of the client's `HttpClient`. See [Change retries and timeouts](#change-retries-and-timeouts). |
| `Configure` | Any option, through a delegate. [Configuration](configuration.md) lists the options. |
| `Bind` | The options in a configuration section, keyed by their names. |
| `UseLogging`, `UseTimeProvider`, `UseMeterFactory` | Where the client logs, the clock it reads, and the meters it counts on. Only the builder from `CreateBuilder()` has these: in a host, the client uses the host's. |

- `Build()` checks the options with the rules a host checks at start. If they don't validate, it throws `InvalidOperationException`,
  with each failure in the `OptionsValidationException` inside. A constructor checks the same rules, and throws `ArgumentException`
  naming `endpoint` instead, with the same `OptionsValidationException` inside: what you passed it is what's wrong.
- `Build()` runs once. To build another client, create another builder.
- You must dispose the client you build. The logger factory you pass to `UseLogging` stays yours.
- Without `UseLogging`, the client logs nowhere. Its traces and metrics still flow, because activity sources and meters are
  process-wide. With `UseMeterFactory`, its instruments are created on your meter factory.
- `AddConsole` comes from the `Microsoft.Extensions.Logging.Console` package.

### Use a proxy or a client certificate

```csharp
using System.Net;

await using ZabbixClient zabbix = ZabbixClient.CreateBuilder()
    .WithEndpoint("https://zabbix.example/")
    .WithToken(token)
    .WithProxy(new WebProxy("http://proxy.example:3128"))
    .WithClientCertificate(certificate)   // an X509Certificate2 with its private key
    .Build();
```

- The client has one long-lived `SocketsHttpHandler`. Its connections are renewed every 5 minutes, so a DNS change reaches it.
  It doesn't follow redirects, and it holds at most `MaxConnectionsPerServer` connections.
- `WithProxy`, `WithClientCertificate` and `ConfigureSocketsHttpHandler` change that handler after the SDK's settings, so those stay.
  `ConfigureSocketsHttpHandler` sets anything else, such as `SslOptions.RemoteCertificateValidationCallback` for your own trust.
- The certificate stays yours: the client never disposes it.
- A primary handler you give `ConfigureHttpClientBuilder` replaces the SDK's handler. It then decides the connection lifetime and DNS:
  the client keeps that handler for as long as it runs, so a handler without a `PooledConnectionLifetime` never sees a DNS change.

To add a handler of your own, such as one that adds a header or writes an audit log, keep these verbs for the connection and add it
with `ConfigureHttpClientBuilder`. It runs inside the SDK's pipeline, once for each attempt:

```csharp
using System.Net;

builder.Services.AddZabbixClient("prod")
    .WithProxy(new WebProxy("http://proxy.example:3128"))
    .WithClientCertificate(certificate)
    .ConfigureHttpClientBuilder(http => http.AddHttpMessageHandler(() => new AuditHandler()));   // a DelegatingHandler of yours
```

[Test code that uses the SDK](testing.md#answer-the-api-clients-http-calls) gives `ConfigureHttpClientBuilder` a primary handler
that answers the API's calls in a test.

## Authenticate

| Pass | How it authenticates |
| --- | --- |
| A `string` token, or `WithToken` | Sends an API token (*Users → API tokens*) as `Authorization: Bearer`. `ZabbixClientOptions.ApiToken` does the same. |
| A `NetworkCredential`, or `WithLogin` | Calls `user.login` with its user name and password on the first request that needs it. The session id is the token from then on. |
| A `ZabbixCredential`, or `WithCredential` | Your own, such as one that reads a vault, or `ZabbixCredential.FromApiToken`, `FromLogin`, or `Anonymous`, which sends no token, so only the methods that need no authentication answer. `Anonymous` is the default when you give neither a token nor a credential. |

A credential goes only over `https` or to a loopback host. To send one over plain `http`, call `AllowUnencryptedCredentials`, or
set `ZabbixClientOptions.AllowUnencryptedCredentials`. The client never follows an HTTP redirect, so the token goes only to the configured
endpoint ([SECURITY.md](../../SECURITY.md)).

### Log in with a user name and password

```csharp
await using var client = new ZabbixClient("https://zabbix.example/", new NetworkCredential("api-reader", password));
```

- The client logs in once, however many requests race for it.
- A session the server has ended (`SessionTerminated`) is renewed once per refused request, and the request goes again. That's safe
  for a write, because Zabbix authenticates before it runs the method.
- A refused login is answered from memory for `LoginBackoff` (30 seconds), because Zabbix blocks an account after repeated failures.
- A user whose group requires multi-factor authentication can't log in through the API. The login throws
  `ZabbixMfaRequiredException`, an `AuthenticationException` whose `error.type` is `mfa_required`. Use an API token.
- One credential can serve several clients, of one server or of several. It keeps a session for each client, so a session
  one server issued never goes to another.
- To keep the password out of the process between logins, pass a provider: `new ZabbixSessionCredential(user, provider)`, where
  `provider` is a `Func<CancellationToken, ValueTask<string>>`.

### End a session

| What you call | What happens |
| --- | --- |
| `LogOffAsync(cancellationToken)` | Sends `user.logout`, and throws if the server refuses. |
| `await using`, `DisposeAsync`, or a container disposed asynchronously | Sends `user.logout` as a best effort, and logs a failure at Debug (event 4007). A client from a container ends its session when the container is disposed, not when you dispose it. |
| `Dispose` | Sends nothing. The session stays on the server until its idle timeout ends it. |

### Write your own credential

To read a token from a vault, for example, derive from `ZabbixCredential`:

```csharp
internal sealed class VaultCredential(IVault vault) : ZabbixCredential
{
    public override async ValueTask<string?> GetTokenAsync(ZabbixTokenRequestContext context, CancellationToken cancellationToken = default)
        => await vault.ReadTokenAsync(cancellationToken);

    public override bool Invalidate(string token, ZabbixApiException refusal)
        => refusal.Kind is ZabbixApiErrorKind.SessionTerminated or ZabbixApiErrorKind.NotAuthorized;
}
```

- `GetTokenAsync` answers the bearer token for each request. Its `ZabbixTokenRequestContext` carries the transport to log in through,
  the method being called, and the clock.
- `Invalidate` is called when a request that carried a token gets any API error on its first attempt. Answer `true` only when the
  server refused the token before running the method and the next `GetTokenAsync` will give a different token. The request then goes
  once more, so answering `true` for another error could run a write twice.

## Read objects

`ZabbixClient` holds one client per API object: `zabbix.Hosts`, `zabbix.Items`, `zabbix.HostGroups`, and 65 more. Each has the
object's methods, with typed records.

```csharp
var enabled = await zabbix.Hosts.GetAsync(q => q.Filter.Status = [ZabbixHostStatus.Enabled]);
long webHosts = await zabbix.Hosts.CountAsync(q => q.Search.VisibleName = "web");

ZabbixHost host = await zabbix.Hosts["web-01"].GetAsync();         // one host, by name
ZabbixHost same = await zabbix.Hosts[10084].GetAsync();            // the same node, by id
ZabbixItem item = await zabbix.Items[itemId].GetAsync();           // one object of any client, by id
await zabbix.Items[itemId].DeleteAsync();
```

| Method | What it does | What it returns |
| --- | --- | --- |
| `GetAsync` | Reads the objects its parameters select. Pass a lambda that sets them, a `*GetParameters` record, or nothing for every object. | The records |
| `FindAsync` | Reads one object by id, on a client whose objects have an id of their own: history and trends, whose rows share their item's id, have none. For an event, see [Find one object by a name or id](api-client-reads.md#find-one-object-by-a-name-or-id). | The record, or `null` when there's none you may read |
| `CountAsync` | Counts objects, with the same parameters (`countOutput`) | The count |
| `CreateAsync`, `UpdateAsync` | Changes one object or several | The ids the server answered |
| `DeleteAsync` | Deletes one object or several | For several, the ids the server answered. For one, nothing. |
| `this[id]` | One object: `GetAsync`, `FindAsync`, and `UpdateAsync` and `DeleteAsync` where the API changes and deletes it. It makes no call until you ask. | A node |
| `this[name]` | The same node, by a name unique to the object, on hosts, host groups, templates, proxies, proxy groups and users | A node |
| `EnumerateAsync` | Reads what its parameters select page by page, on every list read that has ids or a cursor. See below. | The records, one at a time |

To write the same reads as a query, `zabbix.Hosts.Where(h => h.Status == ZabbixHostStatus.Enabled).ToListAsync()`, see
[Query with LINQ](linq-queries.md).

- `Hosts["web-01"]` takes a host's name, and `HostGroups["Linux servers"]` a group's. `Hosts[10084]` and `HostGroups[5]` take
  their ids and give the same node. Each node reads, finds, updates, and deletes its object, a host's reaches its items,
  `Hosts["web-01"].Items["system.uptime"]`, and a group's its hosts, `HostGroups["Linux servers"].Hosts["web-01"]`. See
  [The tree and the watcher](tree-and-watcher.md).
- A `Get…Async` throws `ZabbixNotFoundException` when there's nothing to return, and its `Find…Async` returns `null`.
- Every method takes an optional `CancellationToken` last, on every form: `await zabbix.Hosts.GetAsync(cancellationToken)`,
  `await zabbix.Hosts.GetAsync(q => q.Limit = 10, cancellationToken)`.

The parameters of a get:

| Member | What it does |
| --- | --- |
| `Filter` | Matches by equality: `q.Filter.Status = [ZabbixHostStatus.Enabled]` |
| `Search` | Matches a substring: `q.Search.VisibleName = "web"` |
| `Output` | Names the fields that come back: the record's `Zabbix*Fields`, or `ZabbixOutput.Extend` for every field |
| `Select*` | Adds related objects, and names their fields the same way: `q.SelectInterfaces = ZabbixOutput.Extend` |
| `Sort` | Orders by fields of the record, each ascending unless it says `Descending()`: `q.Sort = [ZabbixHostFields.VisibleName]` |
| `Limit` | Caps the objects that come back: 1 or more, or unset for no cap |

```csharp
var hosts = await zabbix.Hosts.GetAsync(q =>
{
    q.Output = [ZabbixHostFields.HostId, ZabbixHostFields.VisibleName];
    q.SelectInterfaces = [ZabbixHostInterfaceFields.IP, ZabbixHostInterfaceFields.Port];
    q.Sort = [ZabbixHostFields.VisibleName.Descending(), ZabbixHostFields.HostId];
});
```

- `Output`, each `Select*`, and `Sort` take the fields of the record they return, a `ZabbixField<TRecord>`, so a host's field
  doesn't compile in an item's query. `ZabbixOutput.Extend` fits any output or select.
- `Sort` is one list: the API's `sortfield` and `sortorder`, a direction for each field.
- `Filter` and `Search` are never `null`, and only what you set is sent.

[Read objects: the details](api-client-reads.md) covers the rest: finding by a name, the fields each select takes, the
conditions Zabbix's versions read differently (an empty filter, a `false` switch), events of any source, and what to do
for a field, parameter or method the SDK doesn't name.

### Read large results page by page

Items, triggers, events and the audit log can be too many for one reply. `EnumerateAsync` reads them 5,000 at a time and
returns each record as it comes, as `Directory.EnumerateFiles` is the lazy twin of `GetFiles`. It takes the same lambda as
`GetAsync`, or the parameters themselves, so a stored query enumerates as a written one. It returns `IAsyncEnumerable<T>`,
so `await foreach` reads it and .NET's own `System.Linq.AsyncEnumerable` operators (`Where`, `Select`, `Take`) compose
over it on the client.

```csharp
await foreach (ZabbixItem item in zabbix.Items.EnumerateAsync(q =>
{
    q.Output = [ZabbixItemFields.ItemId, ZabbixItemFields.Name, ZabbixItemFields.LastValue];
    q.Monitored = true;
}))
    Console.WriteLine($"{item.Name}: {item.LastValue}");
```

Most reads have no cursor, so `EnumerateAsync` pages them by their ids:

- The first page is the `.get` itself, limited to 5,000. A read that fits is that one call.
- When the first page is full, the next call reads only the ids the parameters select, with no selects: a few bytes an
  object. Then each page is the same `.get` with the next 5,000 of those ids, and comes back in the ids' order.
- `Sort` and `Limit` apply to the ids, so they decide what is read and in what order. With no `Sort`, the order is by id.
- An object deleted between the two calls is skipped, and one created after the first call isn't read.

Events, problems, alerts and the audit log have a cursor of their own, so they page on it instead:

```csharp
DateTimeOffset since = DateTimeOffset.UtcNow.AddDays(-1);

await foreach (ZabbixAuditLogEntry record in zabbix.AuditLogs.EnumerateAsync(q => q.TimeFrom = since))
    Console.WriteLine($"{record.Clock} {record.UserName} {record.ResourceName}");

await foreach (ZabbixEvent e in zabbix.Events.EnumerateAsync(q => q.Severities = [ZabbixSeverity.High, ZabbixSeverity.Disaster]))
    Console.WriteLine(e.Name);
```

- Events and problems continue from the event id after the last one read, in `eventid` order. Alerts and
  the audit log continue from the second after the last one read, in `clock` order. A second that a page ends inside is read
  again whole, so records that share it are neither lost nor read twice.
- On these four, the method sets the sort. Setting `Sort` throws `ArgumentException`, which names it.
- A lower bound on the cursor's field starts the read there: `EventIdFrom` for events and problems, `TimeFrom` for alerts and
  the audit log. No page goes back before it. An upper bound, `EventIdTo` or `TimeTo`, is sent on every page and ends the read.
- `Limit` caps the total, and the last page asks only for the rest.
- A page is read when the loop reaches it. Cancelling stops the next request.
- An `Output` that names fields gets the cursor's field added.
- Trends have neither a sort nor ids of their own, so they have no `EnumerateAsync`. Read them in time windows with `TimeFrom`
  and `TimeTo`.

## Create and update objects

A create takes the fields the API requires, and a lambda that sets any of the others. A node changes its object with a lambda, and
fills in the object's id.

```csharp
using System.Net;

ZabbixHostGroupId linux = await zabbix.HostGroups.CreateAsync("Linux servers");
ZabbixHostId id = await zabbix.Hosts.CreateAsync("web-02", [linux], h =>
{
    h.Interfaces = [ZabbixInterface.Agent(IPAddress.Parse("10.0.0.2"))];
    h.Tags = [("env", "prod")];
});

ZabbixItemKey<ulong> pending = new("orders.pending");
ZabbixItemId pendingId = await zabbix.Items.CreateAsync(id, pending, ZabbixItemType.Trapper);

await zabbix.Hosts["web-02"].UpdateAsync(h => h.Status = ZabbixHostStatus.Disabled);
await zabbix.Items[itemId].UpdateAsync(i => i.Delay = TimeSpan.FromMinutes(5));
await zabbix.HostGroups["Linux servers"].UpdateAsync(g => g.Name = "Linux");
```

- A request's required fields are `required` members, and its constructor takes them in the order the create does. Its other fields
  have setters, which the lambda sets. What you leave unset isn't sent, so an update changes only what you set.
- An item's create takes a typed key, as a send and a read do. The item's key is the key's text, and so is its name unless the
  lambda sets `Name`. Its value type follows the key's type: unsigned for the integer types (`long`, `int`, `ulong` and the rest),
  `bool` and `DateTimeOffset`, float for `double`, `decimal` and `TimeSpan`, and text for `string` and any other type.
- Zabbix refuses a negative value for an unsigned item when the value arrives, not when you create the item. A key whose values
  can be negative takes the value type as an argument:
  `CreateAsync(hostId, balance, ZabbixItemType.Trapper, ZabbixItemValueType.Float)`. So does a character or a log item.
- A create also takes the request itself, which a target-typed `new` builds:
  `await zabbix.Hosts.CreateAsync(new("web-03", [linux]) { VisibleName = "Web 3" })`. Several requests go in one call as a list.
- A request that links an object by its id also takes the record you read: a host's templates and groups, a maintenance's hosts and
  groups, a template's groups, a user's groups, a trigger's dependencies. The record must have its id, or the constructor throws
  `ArgumentException`.

```csharp
ZabbixTemplate active = await zabbix.Templates["Linux by Zabbix agent active"].GetAsync();
ZabbixHostGroup servers = await zabbix.HostGroups["Linux servers"].GetAsync();
ZabbixHostId web04 = await zabbix.Hosts.CreateAsync(new("web-04", [new(servers)]) { Templates = [new(active)] });
```

- An item is created under a host node too. The node reads the host's id once, and a missing host throws
  `ZabbixNotFoundException` before anything is written:
  `await zabbix.Hosts["web-02"].Items.CreateAsync(pending, ZabbixItemType.Trapper)`.

- A node by name reads its object's id first, and throws `ZabbixNotFoundException` when there's none. A node by id sends the update
  without reading. The lambda can't change the id: a request's required members are set once.
- A value nested in a request needs no `new`:

| Value | How you write it |
| --- | --- |
| A group, a template, or another object named by its id | The id: `Groups = [linux]` |
| A tag | A pair: `Tags = [("env", "prod")]` |
| A user macro | A pair: `Macros = [("{$SNMP_COMMUNITY}", "public")]` |
| A host's interface | `ZabbixInterface.Agent`, `Snmp`, `Ipmi`, or `Jmx`, at an `IPAddress` or a DNS name, on the port Zabbix uses for the kind unless you pass one |
| An item's update interval | A `TimeSpan`: `Delay = TimeSpan.FromMinutes(5)` sends `5m`. For a macro or a flexible interval, `ZabbixInterval.Parse("1m;10s/1-5,09:00-18:00")` |
| A length of time: how long an item's history and trends are kept, a timeout, a discovery rule's lifetime, an action's escalation period, and every other time unit the API takes | A `TimeSpan`: `History = TimeSpan.FromDays(90)` sends `90d`. For a macro, `ZabbixDuration.Parse("{$HISTORY}")` |
| A port: an interface's, a proxy's, a script's, a user directory's, or a media type's SMTP port | A number: `Port = 10050`. For a macro, `ZabbixPort.Parse("{$AGENT_PORT}")`, which a factory's interface takes with `with { Port = … }` |
| An item's key | A `ZabbixItemKey`: `Key = ZabbixItemKey.Create("vfs.fs.size", "/", "pfree")`, or a typed key's `Key` |
| The hosts that may send to a trapper item | Addresses and blocks: `TrapperHosts = [IPNetwork.Parse("10.0.0.0/8"), IPAddress.IPv6Loopback]`. For a DNS name or a macro, `ZabbixPeer.Parse("monitor.example")`, and for Zabbix's list, `ZabbixPeer.ParseList("10.0.0.0/8, ::1")` |
| The days or months a maintenance period or a report runs on | A set: `DayOfWeek = ZabbixWeekdays.Monday \| ZabbixWeekdays.Friday`, `Month = ZabbixMonths.December` |

- The first interface of each type in a host's list is its main one, unless you mark another with
  `with { Main = ZabbixInterfacePriority.Primary }`. Zabbix needs one main interface of each type a host has.
- `ZabbixInterface.Snmp` makes an SNMPv2c interface whose community is the `{$SNMP_COMMUNITY}` macro. Pass a community, or a
  `ZabbixHostInterfaceDetailRequest` for SNMPv1 or SNMPv3.
- To add an interface to a host that exists, pass one with the host's id:
  `await zabbix.HostInterfaces.CreateAsync(hostId, ZabbixInterface.Snmp(IPAddress.Parse("10.0.0.2")))`.
- An interval, a length, a port, and a trapper's hosts read back as the server wrote them, and `ToString()` gives that text.
  `item.Delay?.UpdateInterval` and `item.History?.Length` are `TimeSpan` values, and `null` for a macro. An empty list of trapper
  hosts lets any host send.
- `ZabbixInterval`, `ZabbixDuration`, `ZabbixPort`, `ZabbixPeer`, `ZabbixItemKey`, and `ZabbixApiMethod` parse and format as
  `IPAddress` does: `Parse` and `TryParse` take a string, characters, or UTF-8 bytes, and `TryFormat` writes the text `ToString()`
  gives into characters or UTF-8 bytes. Generic code reaches them through `ISpanParsable<T>` and `IUtf8SpanFormattable`. They take
  no format and no culture: a format other than the empty one throws `FormatException`.
- A `default` value is the zero port, the zero length, or the zero interval. A default peer, item key, or method is empty. A
  request that holds a default peer or method throws `ArgumentException` when it's sent; a default item key is sent as empty text,
  which the server refuses where it needs a key.

### Split a call over many objects into batches

A call that takes a list (`CreateAsync(requests)`, `UpdateAsync(requests)`, `DeleteAsync(ids)` and the other calls that take
ids) sends the whole list in one call unless you set a batch size. Zabbix applies one call to every object or, when it
refuses one, to none. With `BatchSize`, the list goes in calls of at most that many objects, one after another, and
`BatchSize = 1` sends one object a call. The same three settings work in every style:

```csharp
// the client's default, for every list call and query action: 100 objects a call, 4 calls at once
var zabbix = ZabbixClient.CreateBuilder().WithEndpoint(endpoint).WithToken(token)
    .WithBatchSize(100).WithMaxDegreeOfParallelism(4).WithBatchFailurePolicy(ZabbixBatchFailurePolicy.Bisect).Build();

// one call: a lambda, or an options object
await zabbix.Hosts.DeleteAsync(hostIds, o => o.BatchSize = 1);
await zabbix.Hosts.CreateAsync(requests, new ZabbixBatchOptions { BatchSize = 50, FailurePolicy = ZabbixBatchFailurePolicy.Continue });
```

In configuration, the client's default is `Batch:BatchSize`, `Batch:MaxDegreeOfParallelism` and `Batch:FailurePolicy` (the
policy's name). A query's actions take `WithBatchSize`, `WithMaxDegreeOfParallelism`, `WithBatchFailurePolicy` and `WithBatchOptions` ([Query with LINQ](linq-queries.md#act-on-what-a-query-selects)).

| Setting | Default | What it does |
| --- | --- | --- |
| `BatchSize` | unset: one call | The most objects one call sends |
| `MaxDegreeOfParallelism` | 1 | The most batches in flight at once, as in .NET's `ParallelOptions`; it needs a `BatchSize` |
| `FailurePolicy` | `Stop` | What happens after the server refuses a batch (below) |

#### When the server refuses a batch

A Zabbix call is one transaction, so a refused batch changed nothing, and the server rarely says which object it refused.
Only its input validator names one, by position (`Invalid parameter "/3/name": cannot be empty.`), and only the first it
found. A missing object or a permission refusal names none (`No permissions to referred object or it does not exist!`).
`FailurePolicy` decides what happens next:

| Policy | After a refused batch | Calls for k bad objects in a batch of n |
| --- | --- | --- |
| `Stop` (default) | The batch fails whole and no batch starts after it | none |
| `Continue` | The batch fails whole and the next batches run | none |
| `Bisect` | Halves of it go again, down to the objects the server refuses; the next batches run | about 2k·log2(n) |
| `RetryIndividually` | Each object goes again in a call of its own; the next batches run | n |

`Bisect` and `RetryIndividually` split a batch only when the server refused it for what it carried: an object it doesn't know
or you may not change, a validation or a database refusal. A refusal of the caller (the token, the role, a missing method)
would fail every part the same way, and a call the transport lost may have been carried out, so neither is ever sent again.
When the validator names a position, only that object fails, and the rest go again together. They split even without a
`BatchSize`: the whole list is then the one batch.

These are the shapes other SDKs use. `Stop` is EF Core's `SaveChanges` (one transaction, nothing applied on failure) and
Elasticsearch's `BulkAll`, which halts unless you set `ContinueAfterDroppedDocuments`. `Bisect` is AWS Lambda's
`BisectBatchOnFunctionError`, the established answer for a batch that fails whole without naming the bad record. Services that
answer each item (Elasticsearch's `_bulk`, Microsoft Graph's `$batch`, Azure's `BlobBatchClient`) don't need it, because the
server names the failure.

When anything fails, the call throws `ZabbixBatchException<T>` at the end, where `T` is what the list held (an id type or a
request type). `Succeeded`, `Failed` and `NotSent` list those objects, `Failures` pairs each failed object with the failure of
the call that carried it, `Answered` holds the ids the server answered, and `InnerExceptions` holds each failure once. It's
the shape .NET uses for work that fails in parts: `ZabbixBatchException<T>` is an `AggregateException`, as
`Parallel.ForEachAsync` and `Task.WhenAll` throw, and like Azure's `BlobBatchClient` it throws even when it ran every batch,
with the per-object results inside. One method keeps one return type and one failure shape whatever the options say. With
`MaxDegreeOfParallelism` above 1, a `Stop` stops new batches from starting and lets those already in flight finish, so every
object is in exactly one of the three lists. Batches in flight together reach the server in
no set order, so use parallel batches only where the objects don't depend on each other. The answers still come back in the
order of the list. A call that isn't split (no `BatchSize`, policy `Stop`) throws its failure as it is.

#### Choose the numbers

Leave them unset for most work: one call is one database transaction on the server (`CLocalApiClient` wraps each method
in `DBstart` and `DBend`), so a list either all lands or none of it does, which is usually what you want. Split a call
when it's too big for one request:

- **The frontend's PHP limits bound a call.** Zabbix's setup asks for at least 128 MB of `memory_limit`, 300 seconds of
  `max_execution_time` and 16 MB of `post_max_size` (`CFrontendSetup`), and a call that passes any of them fails whole. There's
  no count limit in the API itself, so the right size depends on how big each object is. Start around 100 to 500 objects a
  call for hosts, items or triggers, and go lower for objects that carry a lot (templates with many items, large maps).
  That range is a starting point to measure from. It isn't a number Zabbix defines.
- **Keep parallelism low.** Each create reserves its ids by locking the table's row in `ids` (`SELECT … FOR UPDATE` in
  `DB::reserveIds`) until the call commits, so parallel creates of the same kind of object wait for each other. Most of what
  parallelism buys is the time each call spends in PHP and on the network. 2 to 4 is a sensible ceiling. Deletes and updates
  of unrelated objects gain more than creates do, and higher values mostly add lock waits and load on the frontend.
- **Splitting gives up all-or-nothing.** Batches that were answered before a failure stay done. Use `Bisect` when you
  want every object the server takes to land, and check `ZabbixBatchException<T>.Failed` to report or fix the rest.

A batch size splits one call into several. It's not the JSON-RPC batch below, which joins several different calls into one
request.

## Send several calls in one request

A batch sends calls that don't depend on each other in one request, as one JSON-RPC batch. Make each call on the client the
lambda is given, then send the batch:

```csharp
await using ZabbixBatch batch = zabbix.CreateBatch();
ZabbixBatchCall<IReadOnlyList<ZabbixHostGroup>> groups = batch.Add(z => z.HostGroups.GetAsync(q => q.Filter.Name = ["Linux servers"]));
ZabbixBatchCall<IReadOnlyList<ZabbixTemplate>> templates = batch.Add(z => z.Templates.GetAsync(q => q.Filter.HostName = ["Linux by Zabbix agent"]));
await batch.SendAsync();

ZabbixHostId hostId = await zabbix.Hosts.CreateAsync("web-03", [groups.Value[0].GroupId!.Value], h =>
    h.Templates = [templates.Value[0].TemplateId!.Value]);
```

- `Add` runs the lambda at once. The call's arguments are checked then, as when it's sent alone, and its request is held.
  Nothing is sent before `SendAsync`. A call made on another client than the one the lambda is given, such as the `zabbix`
  outside it, is sent on its own at once, and nothing warns ([known limitations](../KNOWN-LIMITATIONS.md#behaviour)). A call that depends on the server's version waits for it: when the client hasn't read the
  version yet, `SendAsync` reads it first.
- After `SendAsync`, each call has the outcome it would have had alone. `Value` is its result, or throws what the call threw,
  such as the `ZabbixApiException` of its error object. `Exception` is that exception, or `null`. Read before the call has its
  outcome, both throw `InvalidOperationException`. A call with no result, such as `DeleteAsync(id)`, returns a `ZabbixBatchCall`, which
  has `Exception`.
- One call's error doesn't fail the others. Zabbix runs the calls one after another, each in its own transaction, so a batch
  saves round trips and isn't a transaction: a call that fails rolls back only itself, and the calls after it still run.
- Each answer is matched to its call by its id. The server may answer in any order: Zabbix 8.0 answers the calls it refuses
  first.
- `SendAsync` throws only when the batch fails as a whole: an HTTP failure, a deadline, a reply that isn't the batch's, the
  server refusing the array, or a read of the server's version that failed, which the calls waited for, so the batch isn't
  sent. Every call fails with the same exception. An empty reply means the frontend stopped while it ran the calls, so those
  before the failure may have run.
- `batch.Calls` lists the calls in the order you added them, so one loop reads every outcome:
  `foreach (ZabbixBatchCall call in batch.Calls) if (call.Exception is { } e) …`.
- Every call works in a batch. A call that makes more than one request, such as `host.massupdate`, which the SDK emulates on 8.0,
  sends its first request in the batch and the others on their own. `apiinfo.version`, `user.login` and
  `user.checkAuthentication` are sent on their own, at once: they're sent without an `Authorization` header, and the batch
  carries one.
- A batch that holds a write is never sent again once it may have reached the server, as a write sent alone isn't. A batch of
  reads is retried as a read is. Zabbix runs the calls one after another, so the batch's deadline is the sum of its calls':
  the one `WithTimeout(method, timeout)` gives a call's method, or the configured one. A handler in the pipeline reads a
  batch's methods, in order, from its `ZabbixHttp.BatchMethods` option.
- A batch is sent once: `Add` and `SendAsync` after it throw `InvalidOperationException`.
- Dispose a batch, as `await using` does. Until it's sent, it holds each call's request and a registration on the call's
  token, so a batch you drop unsent would keep them as long as a long-lived token, such as a worker's `stoppingToken`, lives.
  Disposed before it's sent, it sends nothing, and each call it holds ends with an `OperationCanceledException`; disposed
  after, it changes nothing. `DisposeAsync` returns once every call has its outcome.
- Each call has its own span, duration sample and log events, as when it's sent alone. Its duration is the whole batch's,
  and its span carries `zabbix.api.batch.size`, the number of calls the request carried.
- The whole batch runs in one PHP request, under the frontend's `memory_limit` and `max_execution_time`. Keep a batch to calls
  that each answer quickly.

## Store values with their own clocks

`history.push` stores values in trapper and HTTP agent items through the API, each at the time you give it. It takes the
`ZabbixValue` the sender and the agents use, so you write no JSON.

```csharp
ZabbixHistoryPushResult result = await zabbix.History.PushAsync(
[
    new ZabbixValue("web-01", "orders.pending", 42, DateTimeOffset.UtcNow.AddMinutes(-5)),
    new ZabbixValue("web-01", "orders.pending", 40, DateTimeOffset.UtcNow),
]);

foreach (ZabbixHistoryPushResultValue row in result.Values ?? [])
    if (row.Error is not null) Console.WriteLine(row.Error);

ZabbixItemKey<ulong> pending = new("orders.pending");
await zabbix.History.PushAsync("web-01", pending, 41UL);
```

- Each value goes as its host, key, text and clock. The API takes the text for every value type.
- A value the server refuses doesn't throw. Its row in `Values`, in the order you sent, has the `Error`, and the other values are
  stored. Until the server's configuration cache knows a new item, its values are refused this way.
- A typed key's form stamps the value with the client's `TimeProvider`.
- A value of an item that wasn't supported (`IsSupported` is `false`) throws `ArgumentException`: its text is a reason, not a value.
- For an item by its id, or a value as JSON, send a `ZabbixHistoryPushRequest`.

## Export, copy and import configuration

A configuration export in JSON is a `ZabbixConfigurationDocument`. Export hosts and templates as one document, merge
documents, redact the secrets in one, rename a host or a template in it, and import it, with the calls
`Export-ZbxConfiguration`, `Copy-ZbxHost`, `Copy-ZbxTemplate` and `Import-ZbxConfiguration` make.

```csharp
using Community.Zabbix.Requests;   // names the export's options

ZabbixConfigurationDocument export = await zabbix.Configuration.ExportDocumentAsync(
    new ZabbixConfigurationExportOptionRequest { HostGroups = [7], Hosts = [10084, 10085] });

Console.WriteLine($"{export.SecretCount} secrets");
File.WriteAllText("export.json", export.Redact().ToString());

await zabbix.Configuration.ImportDocumentAsync(export.RenameHost("web-01", "web-03"));

ZabbixHost copy = await zabbix.Hosts["web-01"].CopyAsync("web-02");
ZabbixTemplate template = await zabbix.Templates.CopyAsync(10001, "Template App copy", ZabbixTemplateClient.OverwriteCopyRules);
```

- `ExportDocumentAsync` exports hosts and templates 20 at a time and merges the answers, so a large export stays under
  the frontend's PHP memory limit. Pass a batch size to change it. One call's answer is kept as the server wrote it.
- `Redact` replaces the value of every password, passphrase, key, token and SNMP community with `"***REDACTED***"` and
  keeps the rest of the text. A value that is only a user macro (`{$SNMP_COMMUNITY}`) stays, since an import needs it. `SecretFields` names the fields, for a document in another format.
- `ImportDocumentAsync` creates what is missing and updates what exists, for every kind of object that 7.0 to 8.0
  import. It deletes nothing. Pass a `ZabbixConfigurationImportRuleRequest` for other rules.
- `CopyAsync` exports the host, renames it and its references, imports the copy and reads it back. A host that already
  has the new name keeps what it has, unless the rules you pass update it: `ZabbixHostNode.OverwriteCopyRules` does.
- `Templates.CopyAsync` copies a template by its id the same way, and gives the copy new UUIDs, since the import matches
  a template and its parts by UUID before name. `ZabbixTemplateClient.CopyRules` and `OverwriteCopyRules` are its rules.
- The SDK reads JSON only. To export or import YAML or XML, send a `ZabbixConfigurationExportRequest` or a
  `ZabbixConfigurationImportRequest` with its `Format`, and keep the text as it is.

## Check what the server's version supports

```csharp
Version version = await zabbix.GetApiVersionAsync();
bool hasRules = ZabbixApiMethods.Supports(ZabbixApiMethod.CepRuleGet, version);
```

`GetApiVersionAsync` reads the server's version once per client. That version gates every method that isn't in all three versions,
every get option that isn't (one newer than its get, or one a version took out of it), and the request fields a version refuses. A
call the version doesn't have throws `ZabbixVersionException`, a `NotSupportedException`, before anything is sent. Its `Method`,
`Field`, `ServerVersion`, `Since`, `RemovedIn`, and `Replacement` say what's refused and what to use instead.

- A get option matters most: a get that doesn't know an option ignores it, so 8.0's `maintenance.get` `triggerids` on 7.4 would
  read every maintenance.
- A request field newer than the oldest version is the server's to judge: its absence from an older version's rules proves nothing.
- `SendAsync` gates nothing: it sends what it's given.

- Versions compare by major and minor.
- To test first, call `ZabbixApiMethods.Supports(method, version)` or `ZabbixApiMethods.SupportsField(method, field, version)`.
- A fake client throws the same exception with its data: its constructors are public, as [Test code that uses the SDK](testing.md#throw-what-the-client-throws)
  shows.
- A field Zabbix deprecates is `[Obsolete]` with the id `ZBX1001`, and names the member to use instead where there is one. Code
  that must still send it to an older server can switch that id off alone: `#pragma warning disable ZBX1001`. A member renamed
  after a release keeps its old name as `ZBX1002`. The ids are listed in [the diagnostics page](../generator-diagnostics.md).
- A `ZabbixApiMethod` names a method. Its members name every method of the three versions, `ZabbixApiMethod.HostGet` among them; for
  one the SDK doesn't name, write `new ZabbixApiMethod("object.method")` or `ZabbixApiMethod.Parse(name)`. A string doesn't convert to
  one.
- A method the model doesn't know goes to the server, which answers.

Zabbix 8.0 removed `host.massupdate`, `template.massupdate`, `hostgroup.massupdate`, `templategroup.massupdate`, and every
`hostinterface` method but `hostinterface.get`. The client doesn't refuse them on 8.0. `MassUpdateAsync` and the `HostInterfaces`
client's writes use the methods 8.0 kept, and a call that reads before it writes isn't atomic
([known limitations](../KNOWN-LIMITATIONS.md#behaviour)).

## Handle errors

```csharp
try
{
    await zabbix.HostGroups.CreateAsync("Linux servers");
}
catch (ZabbixApiException e) when (e.Kind == ZabbixApiErrorKind.Validation)
{
    Console.WriteLine(e.Message);   // the method, then what the server said
}
```

| Failure | Exception |
| --- | --- |
| The server answered with an error object | `ZabbixApiException`: `Kind`, `Code`, `ServerMessage`, `Detail`, `ParameterPath`, `Reason`, `Error`, `Method`, `IsTransient` |
| The server's version lacks the method or field | `ZabbixVersionException`, before the request |
| The request couldn't be sent, the reply is an HTTP error status, the circuit is open, or the concurrency limit is reached | `HttpRequestException` |
| The call passed its deadline | `TimeoutException` |
| A session credential's user must complete multi-factor authentication, which the API can't | `ZabbixMfaRequiredException`, an `AuthenticationException` |
| The reply isn't JSON-RPC (the frontend's HTML page, when the endpoint lacks `api_jsonrpc.php`), has the wrong shape, or is larger than `MaxResponseContentBytes` | `InvalidDataException`. For a reply that isn't JSON-RPC, the message names the endpoint and the `api_jsonrpc.php` to use. |
| The reply opens as JSON and then isn't, or its `result` doesn't fit the record | `JsonException` |

Filter on `Kind` (`ZabbixApiErrorKind`) instead of parsing the message. It comes from the JSON-RPC code and the start of the server's
`data` text, which the API always writes in English. Its values are `Validation`, `NotAuthorized`, `SessionTerminated`, `TokenExpired`,
`LoginFailed`, `Permission`, `PermissionOrNotFound`, `MethodNotFound`, `AuthorizationHeaderRefused`, `Transient`, `Database`, and
`Unknown`. [Troubleshooting](../TROUBLESHOOTING.md) says what to do about them.

When the server refuses a parameter, `ParameterPath` and `Reason` say which and why, from `Invalid parameter "/2/interfaces/1/ip": an IP
address is expected.` The path counts from 1, as the server writes it, so `/2/...` is the second object of a batch:

```csharp
try
{
    await zabbix.HostGroups.CreateAsync("Linux servers");
}
catch (ZabbixApiException e) when (e.ParameterPath is not null)
{
    Console.WriteLine($"{e.ParameterPath}: {e.Reason}");   // /2/interfaces/1/ip: an IP address is expected
}
```

`Error` is the error object as the server sent it: `code`, `message`, `data`, and the `debug` member a frontend in debug mode adds.

## Change retries and timeouts

Change the pipeline per client, with the verbs of a builder or of a [registered client](#in-an-application-with-a-host):

```csharp
builder.Services.AddZabbixClient("prod")
    .WithEndpoint("https://zabbix.example/")
    .WithToken(token)
    .WithTimeout(ZabbixApiMethod.ConfigurationImport, TimeSpan.FromMinutes(5))   // this method's attempt and total timeout
    .ConfigureResilience(resilience =>
    {
        resilience.Retry.MaxRetryAttempts = 5;
        resilience.TotalRequestTimeout.Timeout = TimeSpan.FromMinutes(1);
    });
```

`WithTimeout(TimeSpan)` sets how long any call may take, retries included: the attempt and the total timeout together, with the
circuit breaker's sampling duration widened to match. A method `WithTimeout(method, timeout)` names keeps its own. A `Timeouts` key in
configuration that names no API method fails validation, so a misspelt method doesn't stay on the default deadline.

### Name your application

Every request carries a `User-Agent` that names the SDK and its version, such as `Community.Zabbix/1.0.0 (.NET 10.0.1; Linux)`, so
a Zabbix operator can tell these calls apart in the web server's log. `WithApplicationName("inventory-sync")`, or `ApplicationName`
in configuration, puts your application's name first. To send no `User-Agent`, clear it:
`ConfigureHttpClientBuilder(http => http.ConfigureHttpClient(c => c.DefaultRequestHeaders.UserAgent.Clear()))`.

The pipeline keeps the standard handler's defaults:

| Setting | Default |
| --- | --- |
| `AttemptTimeout` | 10 seconds |
| `TotalRequestTimeout` | 30 seconds |
| `Retry` | Three retries, with exponential backoff and jitter |
| `CircuitBreaker` | On |
| `RateLimiter` | A concurrency limit of 1,000 calls, with no queue |

- The same settings bind from the `Resilience` subsection of a server's configuration, and that subsection reloads while the
  application runs.
- The standard handler validates its own options. The total timeout must exceed the attempt timeout, and the circuit breaker's
  sampling duration must be at least twice the attempt timeout.
- A `Retry.ShouldHandle` you set narrows the SDK's gate and never widens it, so a write that may have happened is never sent twice. To
  stop retrying, narrow it to nothing: `Retry.ShouldHandle = _ => PredicateResult.False()`.
- `AddResilience` adds a strategy inside the standard handler, so it runs once for each attempt: a timeout of your own, or a chaos fault
  in a test. It never replaces the standard handler or its gate. Don't add a retry there, because it would retry inside the standard
  handler's own.
- `ConfigureHttpClientBuilder` adds a delegating handler inside the SDK's pipeline. A primary handler given there replaces the SDK's own,
  and with it the connection lifetime that follows DNS. Use `WithProxy`, `WithClientCertificate` or `ConfigureSocketsHttpHandler` to
  keep it.
- Nothing limits the request rate per endpoint ([known limitations](../KNOWN-LIMITATIONS.md#behaviour)).

### What gets retried

Every JSON-RPC call is a POST, so the SDK decides by the method. A read is retried after a transient failure. A write is retried only
when it never left: its server's name didn't resolve, or the connection or its TLS handshake failed. After any other failure, a write
may still have happened, so it isn't sent again.

- A read is a method the model marks as safe to send twice (`ZabbixApiMethods.IsIdempotent(method)`). A method the model doesn't know
  isn't retried. A handler you add reads a request's method from its `ZabbixHttp.Method` option, and a batch's methods from its
  `ZabbixHttp.BatchMethods` option, which a single call's request doesn't carry.
- A transient failure is the standard handler's (a 5xx, 408, or 429 status, a connection failure, or an attempt timeout) or the API's
  `-32603` answer (`ZabbixApiException.IsTransient`).
- A request that never left fails with an `HttpRequestException` whose `HttpRequestError` is `NameResolutionError`,
  `ConnectionError`, or `SecureConnectionError`.
- An application error (`-32500`, `Database` included) is never retried.
- When the retries run out, you get the last outcome, such as the `ZabbixApiException` itself.
- An application's defaults don't reach the client. A resilience handler that `ConfigureHttpClientDefaults` adds to every `HttpClient`,
  as Aspire's service defaults do, is removed from the client's pipeline, so it can't send a write again. Change the client's retries
  with `ConfigureResilience`.

## Link to a page in the web frontend

```csharp
ZabbixFrontend frontend = await zabbix.GetFrontendAsync();

Uri form = frontend.UriFor(host);                                         // any API record with a page
Uri latest = frontend.UriFor(host, ZabbixPageView.Latest);
Uri map = frontend.UriFor(new ZabbixPageTarget(ZabbixPageKind.Map, 3UL));   // a bare id
```

`GetFrontendAsync` pairs the frontend's address with the server's version, whose routes the links follow. Zabbix 7.0 opens most forms
from their list, and 7.4 and 8.0 address them directly.

- `UriFor` takes an `IZabbixFrontendPage`: every API record the frontend has a page for implements it (a host, an item, a dashboard, and
  the other kinds `ZabbixPageKind` names), and so does `ZabbixPageTarget`. Code that holds an `object`, such as a pipeline, tests for
  the interface: `if (record is IZabbixFrontendPage page)`.
- `page.ToPageTarget()` shows what a link reads off the record: the kind, the id, and the name, host, context, event source or trigger a
  route needs.

- The frontend's address is the endpoint's folder: `https://zabbix.example/` for `https://zabbix.example/api_jsonrpc.php`. Set
  `ZabbixClientOptions.FrontendUri` when the frontend is elsewhere.
- The record must carry its id, so include the id field in `Output`.
- A view the kind has no page for throws `ArgumentException`. `ZabbixFrontend.ViewsOf(kind)` lists the views it has.
- Without a connected server, `new ZabbixFrontend(baseUri, version)` builds the same links.
- A link needs a signed-in browser.

## In an application with a host

Register the client, and the container shares it, and disposes it:

```csharp
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Community.Zabbix;

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
builder.Services.AddZabbixClient("prod")
    .WithEndpoint("https://zabbix.example/")
    .Bind(builder.Configuration.GetSection("Zabbix:Clients:prod"));   // the token, kept out of the source
builder.Logging.EnableRedaction();
builder.Services.AddRedaction(redaction => redaction.SetZabbixRedactors());   // erases [ZabbixSecret] values from logs

using IHost app = builder.Build();
ZabbixClient zabbix = app.Services.GetRequiredService<IZabbixClientFactory>().CreateClient("prod");
```

- `AddZabbixClient("prod")` registers one client under a name and returns an `IZabbixClientBuilder`, which takes the verbs of
  [Create a client](#create-a-client) except `UseLogging`, `UseTimeProvider`, and `UseMeterFactory`.
- `AddZabbixClient()` without a name registers the unnamed client, which is also injected as plain `ZabbixClient`.
- Registering a name again continues setting up the same client. It never adds a second pipeline.
- `Bind` reads the options from a section, keyed by their names. `AddZabbixClients` registers every server a configuration
  declares. See [Configuration](configuration.md).
- Giving both `ZabbixClientOptions.ApiToken` and a credential verb fails validation.
- `IZabbixClientFactory.CreateClient(name)` returns the client registered under the name, built once and shared. It throws
  `KeyNotFoundException` for a name nobody registered, and `TryCreateClient` asks first.
- A client from the container, injected or returned by the factory, is the container's. Your `Dispose` or `DisposeAsync` leaves
  it running, as disposing an `HttpClient` from `IHttpClientFactory` leaves its handler, and the container's disposal ends it and
  its login session. A client you construct or build is yours to dispose.
- The client is also a keyed singleton: `[FromKeyedServices("prod")] ZabbixClient zabbix`.
- The options are validated when the host starts. A missing `Endpoint`, a token holding whitespace (a token read from a file keeps its
  line end), a credential bound for plain `http`, or a `Timeouts` key that names no API method fails with `OptionsValidationException`.
- A login can come from configuration too: `UserName` and `Password` in the row, in place of `ApiToken`.

On the host builder, `builder.AddZabbixClient("prod")` registers the same client and reads the host's configuration itself: the row
`Zabbix:Clients:prod`, then `ConnectionStrings:prod`, an absolute URL, `Endpoint=…;ApiToken=…` or `Endpoint=…;UserName=…;Password=…`,
then the verbs you chain. The name is the client's key. `builder.AddZabbixClient()` registers the unnamed client, injected as plain
`ZabbixClient`, from the row `Zabbix:Client` and `ConnectionStrings:Zabbix`. See
[Register from the host builder](configuration.md#register-from-the-host-builder).

```csharp
builder.AddZabbixClient("prod")
    .WithTimeout(ZabbixApiMethod.ConfigurationImport, TimeSpan.FromMinutes(5));
```

### Report the client's health

```csharp
builder.Services.AddHealthChecks().AddZabbixClient("prod");
```

- A call the server refused for the client's credential fails the check until a later call with the credential succeeds: an
  unknown token (`NotAuthorized`), an expired one (`TokenExpired`), a terminated session (`SessionTerminated`), a refused login
  (`LoginFailed`), or a login that wants a second factor. The check says which. Time doesn't clear it, since every call the
  application makes with that credential still fails.
- Otherwise the check answers from the client's own calls. When one ended in the last 30 seconds, the newest decides. A call that
  got no answer (a failed connection, a timeout, an open circuit) is not healthy. Any other answer is healthy, another refusal
  included.
- When the client has been idle longer, the check calls `apiinfo.version`. It takes no credential and prolongs no session, so its
  answer never clears a refused credential, and it counts as a call, so checks less than 30 seconds apart send one request.
- When the server doesn't answer or refuses the credential, the check reports `failureStatus`, `Unhealthy` unless you pass another.
- Its name is `zabbix-client-prod`, or `zabbix-client` for the unnamed client, and its tags are `zabbix` and `api`, unless you pass
  `name` and `tags`. `timeout` limits how long it may take.

## Use it from PowerShell

The `Community.Zabbix` module has a command for each API object, built on this client:

```powershell
Connect-ZbxServer -Uri https://zabbix.example/ -ApiToken (Read-Host -AsSecureString 'API token')

Get-ZbxHost -Name 'web-*' | Format-Table HostName, VisibleName, Status
Invoke-ZbxApi -Method host.get -Body @{ output = 'hostid'; limit = 1 }
Get-ZbxHost -Name web-01 | Show-ZbxPage
```

See [PowerShell](powershell.md).

## See also

- [The tree and the watcher](tree-and-watcher.md): read latest values and history by host and item, and watch them.
- [Configuration](configuration.md): bind the same clients from `appsettings.json` and environment variables.
- [Telemetry](telemetry.md): the API's spans, metrics, and log events, and redaction.
- [Get started with the SDK](../GETTING-STARTED.md): a program built step by step.
- [Troubleshooting](../TROUBLESHOOTING.md), [Known limitations](../KNOWN-LIMITATIONS.md), and [SECURITY.md](../../SECURITY.md).
- [Test code that uses the SDK](testing.md): fake the client, or answer its HTTP calls.
- The [QueryApi, MinimalApi, WorkerService and ClientTests samples](../../samples/README.md).
