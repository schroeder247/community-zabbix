<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 2. The API client

**The .NET path** · Chapter 2 of 16 · Beginner · Before this: [1. Your first program](01-quickstart.md)

## Why it's included

Everything you configure in Zabbix, from hosts and templates to users, maintenance windows and dashboards, is reached
through the Zabbix JSON-RPC API. Calling that API by hand means writing JSON, tracking which fields each of the three
supported Zabbix versions accepts, and handling sessions, retries and errors yourself. `ZabbixClient` does that work: it
is generated from the API's own source, so every object and method of Zabbix 7.0, 7.4 and 8.0 is a typed C# call, and it
runs on .NET's standard HTTP pipeline with resilience built in.

## What it can do

| Task | Where |
| --- | --- |
| Connect with an API token, a user name and password, or a credential of your own | [Create a client](#create-a-client), [Authenticate](#authenticate) |
| Read, count, create, update and delete every API object, with typed records | [Read objects](#read-objects), [Create and update objects](#create-and-update-objects) |
| Tell one failure from another, and retry only what is safe to retry | [Handle errors](#handle-errors), [Change retries and timeouts](#change-retries-and-timeouts) |
| Refuse a call the server's version doesn't support, before it is sent | [Check what the server's version supports](#check-what-the-servers-version-supports) |
| Link to an object's page in the web frontend | [Link to a page in the web frontend](#link-to-a-page-in-the-web-frontend) |
| Share one client in an application with a host, with a health check | [In an application with a host](#in-an-application-with-a-host) |

Later chapters build on this one: [3. Query with LINQ](03-linq-queries.md) writes reads as queries, and
[4. The API at scale](04-api-at-scale.md) covers large reads, batches, imports and exports. To send monitoring values or read
an agent, which use the Zabbix protocol rather than the API, see [5. The wire client](05-wire-client.md).

## Start here
`ZabbixClient` calls the Zabbix JSON-RPC API on Zabbix 7.0, 7.4, and 8.0. Use it to read and change hosts, items, and every other
API object, and to link to their pages in the web frontend. To send values or read an agent, use
[`ZabbixWireClient`](05-wire-client.md) instead.

```bash
dotnet add package Community.Zabbix.Sdk --prerelease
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

The samples after this one continue it. They use its `zabbix` and `token`, and show only the `using` lines they add. The
solutions under [Try it](#try-it) are whole programs. The server `zabbix.example` stands for yours, `http://localhost:8080/` on
the [lab server](../start/lab.md). The hosts `web-02` to `web-06` and their group, `Web servers`, are the chapters' own:
[Create and update objects](#create-and-update-objects) makes the first of them, chapters 3 and 4 use them, and
[chapter 4 deletes them](04-api-at-scale.md#clean-up). `Zabbix server`, `Linux servers` and `Zabbix servers` exist on every
new server, and the samples only read them.

## Create a client

Pass the frontend's address and an API token. You must dispose a client you construct. It behaves the same as one you
[register in a host](#in-an-application-with-a-host).

- An address whose path names no `.php` script gets the frontend's `api_jsonrpc.php`: `https://zabbix.example/zabbix/` posts to
  `https://zabbix.example/zabbix/api_jsonrpc.php`.
- An address that names a script is used as given. `ZabbixClientOptions.GetApiEndpoint` returns what an address becomes.

To set more than the address and the credential, use the builder:

```csharp
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Community.Zabbix;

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
| `Configure` | Any option, through a delegate. [Configuration](13-configuration.md) lists the options. |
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
using Community.Zabbix;

await using ZabbixClient zabbix = ZabbixClient.CreateBuilder()
    .WithEndpoint("https://zabbix.example/")
    .WithToken(token)
    .WithProxy(new WebProxy("http://proxy.example:3128"))
    .WithClientCertificate(certificate)   // an X509Certificate2 with its private key
    .Build();
```

- The client has one long-lived `SocketsHttpHandler`. Its connections are renewed every 5 minutes, so a DNS change reaches it.
  It holds at most `MaxConnectionsPerServer` connections.
- It doesn't follow redirects. A 301 or 302 fails the call with an `HttpRequestException` whose message, and `Data["Location"]`,
  name where the frontend moved, so you can set the endpoint to it.
- It asks for compressed replies (`Accept-Encoding`) and inflates them. `MaxResponseContentBytes` counts the bytes after inflating.
  Turn compression on for `application/json` in the web server to use it. To turn it off in the client, call
  `ConfigureSocketsHttpHandler(h => h.AutomaticDecompression = DecompressionMethods.None)`.
- `WithProxy`, `WithClientCertificate` and `ConfigureSocketsHttpHandler` change that handler after the SDK's settings, so those stay.
  `ConfigureSocketsHttpHandler` sets anything else, such as `SslOptions.RemoteCertificateValidationCallback` for your own trust.
- The certificate stays yours: the client never disposes it.
- A primary handler you give `ConfigureHttpClientBuilder` replaces the SDK's handler. It then decides the connection lifetime and DNS:
  the client keeps that handler for as long as it runs, so a handler without a `PooledConnectionLifetime` never sees a DNS change.

To add a handler of your own, such as one that adds a header or writes an audit log, keep these verbs for the connection and add it
with `ConfigureHttpClientBuilder`. It runs inside the SDK's pipeline, once for each attempt:

```csharp
using System.Net;
using Microsoft.Extensions.DependencyInjection;    // AddHttpMessageHandler

builder.Services.AddZabbixClient("prod")
    .WithProxy(new WebProxy("http://proxy.example:3128"))
    .WithClientCertificate(certificate)
    .ConfigureHttpClientBuilder(http => http.AddHttpMessageHandler(() => new AuditHandler()));   // a DelegatingHandler of yours
```

[16. Test your code](16-testing.md#answer-the-api-clients-http-calls) gives `ConfigureHttpClientBuilder` a primary handler
that answers the API's calls in a test.

## Authenticate

| Pass | How it authenticates |
| --- | --- |
| A `string` token, or `WithToken` | Sends an API token (*Users → API tokens*) as `Authorization: Bearer`. `ZabbixClientOptions.ApiToken` does the same. |
| A `NetworkCredential`, or `WithLogin` | Calls `user.login` with its user name and password on the first request that needs it. The session id is the token from then on. |
| A `ZabbixCredential`, or `WithCredential` | Your own, such as one that reads a vault, or `ZabbixCredential.FromApiToken`, `FromLogin`, or `Anonymous`, which sends no token, so only the methods that need no authentication answer. `Anonymous` is the default when you give neither a token nor a credential. |

A credential goes only over `https` or to a loopback host. To send one over plain `http`, call `AllowUnencryptedCredentials`, or
set `ZabbixClientOptions.AllowUnencryptedCredentials`. The client never follows an HTTP redirect, so the token goes only to the
configured endpoint ([SECURITY.md](../../SECURITY.md)).

### Log in with a user name and password

```csharp
using System.Net;
using Community.Zabbix;

await using var client = new ZabbixClient("https://zabbix.example/", new NetworkCredential("api-reader", password));
```

- The client logs in once, however many requests race for it.
- A session the server has ended (`SessionTerminated`) is renewed once per refused request, and the request goes again. That's safe
  for a write, because Zabbix authenticates before it runs the method. A `user.logout`, sent alone or in a batch, is never sent
  again: the client forgets the ended session, the refusal is yours, and the next request logs in afresh.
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

ZabbixHost host = await zabbix.Hosts["Zabbix server"].GetAsync();        // one host, by name
ZabbixHost same = await zabbix.Hosts[host.HostId!.Value].GetAsync();    // the same node, by id
ZabbixHostGroup group = await zabbix.HostGroups[4].GetAsync();          // one object of any client, by id
```

`Zabbix server` is the host a new server monitors itself as, and group 4 is its group, `Zabbix servers`, on a new server.

| Method | What it does | What it returns |
| --- | --- | --- |
| `GetAsync` | Reads the objects its parameters select. Pass a lambda that sets them, a `*GetParameters` record, or nothing for every object. | The records |
| `FindAsync` | Reads one object by id, on a client whose objects have an id of their own: history and trends, whose rows share their item's id, have none. For an event, see [Find one object by a name or id](03-linq-queries.md#find-one-object-by-a-name-or-id). | The record, or `null` when there's none you may read |
| `CountAsync` | Counts objects, with the same parameters (`countOutput`) | The count |
| `CreateAsync`, `UpdateAsync` | Changes one object or several | The ids the server answered |
| `DeleteAsync` | Deletes one object or several | For several, the ids the server answered. For one, nothing. |
| `this[id]` | One object: `GetAsync`, `FindAsync`, and `UpdateAsync` and `DeleteAsync` where the API changes and deletes it. It makes no call until you ask. | A node |
| `this[name]` | The same node, by a name unique to the object, on hosts, host groups, templates, proxies, proxy groups and users | A node |
| `EnumerateAsync` | Reads what its parameters select page by page, on every list read that has ids or a cursor. See below. | The records, one at a time |

To write the same reads as a query, `zabbix.Hosts.Where(h => h.Status == ZabbixHostStatus.Enabled).ToListAsync()`, see
[Query with LINQ](03-linq-queries.md).

- `Hosts["web-01"]` takes a host's name, and `HostGroups["Linux servers"]` a group's. `Hosts[10084]` and `HostGroups[5]` take
  their ids and give the same node. Each node reads, finds, updates, and deletes its object, a host's reaches its items,
  `Hosts["web-01"].Items["system.uptime"]`, and a group's its hosts, `HostGroups["Linux servers"].Hosts["web-01"]`. See
  [6. Read and watch values](06-read-and-watch-values.md).
- A `Get…Async` throws `ZabbixNotFoundException` when there's nothing to return, and its `Find…Async` returns `null`.
- Every method takes an optional `CancellationToken` last, on every form: `await zabbix.Hosts.GetAsync(cancellationToken)`,
  `await zabbix.Hosts.GetAsync(q => q.Limit = 10, cancellationToken)`.

The parameters of a get:

| Member | What it does |
| --- | --- |
| `Filter` | Matches by equality: `q.Filter.Status = [ZabbixHostStatus.Enabled]`. It has no member for a long text field (a trigger's `Description`, an item's `Posts`): Zabbix skips a filter on one without an error and returns every object, so those are on `Search` only, and the indexer refuses their names |
| `Search` | Matches a substring, whatever its case: `q.Search.VisibleName = "web"` |
| `StartSearch`, `SearchWildcardsEnabled`, `SearchByAny`, `ExcludeSearch` | Change how `Search` matches: only at the start of the field, with `*` as a wildcard, on any of the fields you set rather than all of them, or everything that doesn't match |
| A switch, such as `MonitoredHosts` or `WithItems` | Narrows the read when `true`: `q.WithItems = true`. A switch is a `bool`, never 0 or 1 |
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
- The search options apply to every field of `Search` at once:

```csharp
var webHostsByPrefix = await zabbix.Hosts.GetAsync(q =>
{
    q.Search.HostName = "web-";
    q.StartSearch = true;                  // names that start with web-
});
var secondOfEach = await zabbix.Hosts.GetAsync(q =>
{
    q.Search.HostName = "*-02";
    q.SearchWildcardsEnabled = true;       // * matches any text
});
```

[Find one object by a name or id](03-linq-queries.md#find-one-object-by-a-name-or-id) and the sections after it, in chapter 3,
cover the rest: finding by a name, the fields each select takes, the conditions Zabbix's versions read differently (an empty
filter, a `false` switch), events of any source, and what to do for a field, parameter or method the SDK doesn't name.

### Ids

Every API object has an id type of its own: `ZabbixHostId`, `ZabbixHostGroupId`, `ZabbixItemId`, and so on. A create returns
one, a record carries one, and the calls that take an id take that type, so a group's id doesn't compile where a host's belongs.

```csharp
ZabbixHost server = await zabbix.Hosts["Zabbix server"].GetAsync();
ZabbixHostId serverId = server.HostId!.Value;     // the record's id
ZabbixHostId fromNumber = 10084;                  // a number converts to an id
ulong number = serverId.Value;                    // an id converts back only when you ask: .Value, or (ulong)serverId

var items = await zabbix.Items.GetAsync(q => q.HostIds = [serverId]);
```

- A number converts to any id without a cast, so a literal goes wherever an id does: `zabbix.Hosts[10084]`,
  `q.GroupIds = [2, 4]`. An id never converts to another object's id, and `await zabbix.Hosts.DeleteAsync(groupId)` with a
  `ZabbixHostGroupId` is a compile error (`CS1503`).
- Every field of a record is nullable, its id included, because `Output` decides which fields the server sends. So
  `server.HostId` is a `ZabbixHostId?`, and `server.HostId!.Value` is the id itself. An id's own `Value` is its number.
- An id prints as its number, and parses and formats as a number does (`ZabbixHostId.Parse("10084")`).
- A field that can name objects of several kinds stays a number: an event's `ObjectId` is a `ulong`. The record has a typed
  reading for each kind beside it, such as `ZabbixEvent.TriggerId` and `ItemId`, which are `null` when the event is about
  another kind of object.

## Create and update objects

A create takes the fields the API requires, and a lambda that sets any of the others. A node changes its object with a lambda, and
fills in the object's id.

```csharp
using System.Net;

ZabbixHostGroupId web = await zabbix.HostGroups.CreateAsync("Web servers");
ZabbixHostId id = await zabbix.Hosts.CreateAsync("web-02", [web], h =>
{
    h.Interfaces = [ZabbixInterface.Agent(IPAddress.Parse("10.0.0.2"))];
    h.Tags = [("env", "lab")];
});

ZabbixItemKey<ulong> pending = new("orders.pending");
ZabbixItemId pendingId = await zabbix.Items.CreateAsync(id, pending, ZabbixItemType.Trapper);

await zabbix.Hosts["web-02"].UpdateAsync(h => h.Description = "Takes the shop's orders");
await zabbix.Items[pendingId].UpdateAsync(i => i.History = TimeSpan.FromDays(30));
await zabbix.HostGroups["Web servers"].UpdateAsync(g => g.Name = "Web servers (lab)");
```

A second run stops at the first line with a `ZabbixApiException`, because the group then exists:
[Handle errors](#handle-errors) catches it, and [Delete objects](#delete-objects) removes what this section creates.

- A request's required fields are `required` members, and its constructor takes them in the order the create does. Its other fields
  have setters, which the lambda sets. What you leave unset isn't sent, so an update changes only what you set.
- An item's create takes a typed key, as a send and a read do. The item's key is the key's text, and so is its name unless the
  lambda sets `Name`. Its value type follows the key's type: unsigned for the integer types (`long`, `int`, `ulong` and the rest),
  `bool` and `DateTimeOffset`, float for `double`, `decimal` and `TimeSpan`, and text for `string` and any other type.
- Zabbix refuses a negative value for an unsigned item when the value arrives, not when you create the item. A key whose values
  can be negative takes the value type as an argument:
  `CreateAsync(hostId, balance, ZabbixItemType.Trapper, ZabbixItemValueType.Float)`. So does a character or a log item.
- A create also takes the request itself, which a target-typed `new` builds:
  `await zabbix.Hosts.CreateAsync(new("web-03", [web]) { VisibleName = "Web 3" })`. Several requests go in one call as a list.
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

- The first interface of each type in a host's list is its main one, unless you mark another with
  `with { Main = ZabbixInterfacePriority.Primary }`. Zabbix needs one main interface of each type a host has.
- `ZabbixInterface.Snmp` makes an SNMPv2c interface whose community is the `{$SNMP_COMMUNITY}` macro. For another community,
  pass it after the port, `ZabbixInterface.Snmp(IPAddress.Parse("10.0.0.9"), 161, "{$SITE_COMMUNITY}")`, and for SNMPv1 or
  SNMPv3 pass a `ZabbixHostInterfaceDetailRequest` there.
- To add an interface to a host that exists, pass one with the host's id:
  `await zabbix.HostInterfaces.CreateAsync(hostId, ZabbixInterface.Snmp(IPAddress.Parse("10.0.0.2")))`.
- An interval, a length, a port, and a trapper's hosts read back as the server wrote them, and `ToString()` gives that text: for a
  trapper's hosts, a list, each host's `ToString()`.
  `item.Delay?.UpdateInterval` and `item.History?.Length` are `TimeSpan` values, and `null` for a macro. An empty list of trapper
  hosts lets any host send.
- `ZabbixInterval`, `ZabbixDuration`, `ZabbixPort`, `ZabbixPeer`, `ZabbixItemKey`, and `ZabbixApiMethod` parse and format as
  `IPAddress` does: `Parse` and `TryParse` take a string, characters, or UTF-8 bytes, and `TryFormat` writes the text `ToString()`
  gives into characters or UTF-8 bytes. Generic code reaches them through `ISpanParsable<T>` and `IUtf8SpanFormattable`. They take
  no format and no culture: a format other than the empty one throws `FormatException`.
- A `default` value is the zero port, the zero length, or the zero interval. A default peer, item key, or method is empty. A
  request that holds a default peer or method throws `ArgumentException` when it's sent; a default item key is sent as empty text,
  which the server refuses where it needs a key.

### Delete objects

A node deletes its object, and a client deletes one object or several by id. Deleting a host deletes its items. The sections
after this one, and chapters 3 and 4, still use `web-02` and its item, so run this only if you stop here:
[chapter 4's clean-up](04-api-at-scale.md#clean-up) deletes what the three chapters create.

```csharp
await zabbix.Hosts["web-04"].DeleteAsync();
await zabbix.Hosts.DeleteAsync(id);          // web-02, by the id its create returned
await zabbix.HostGroups[web].DeleteAsync();
```

## Handle errors

```csharp
try
{
    await zabbix.HostGroups.CreateAsync("Linux servers");   // exists on every new server, so the server refuses it
}
catch (ZabbixApiException e) when (e.Kind == ZabbixApiErrorKind.Validation)
{
    Console.WriteLine(e.Message);   // the method, then what the server said
}
```

```text
hostgroup.create: Invalid params. Host group "Linux servers" already exists.
```

`ServerMessage` is the error's short text (`Invalid params.`), and `Detail` is the sentence that says what was wrong.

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
`Unknown`. [Troubleshooting](../reference/troubleshooting.md) says what to do about them.

When the server refuses a parameter, `ParameterPath` and `Reason` say which and why, from
`Invalid parameter "/1/delay": value must be 0.` The path counts from 1, as the server writes it, so `/2/...` is the second
object of a batch. An error that names no parameter, such as a duplicate name, leaves both `null`:

```csharp
try
{
    await zabbix.Items[pendingId].UpdateAsync(i => i.Delay = TimeSpan.FromMinutes(5));   // a trapper item has no interval
}
catch (ZabbixApiException e) when (e.ParameterPath is not null)
{
    Console.WriteLine($"{e.ParameterPath}: {e.Reason}");   // /1/delay: value must be 0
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
circuit breaker's sampling duration widened to match. It also replaces the default deadlines below. A method
`WithTimeout(method, timeout)` names keeps its own. A `Timeouts` key in configuration that names no API method fails validation, so a
misspelt method doesn't stay on the default deadline.

A call's deadline depends on what it does:

| Call | Default deadline | Change it with |
| --- | --- | --- |
| A read | 10 seconds an attempt, 30 seconds in all, retries included | `ConfigureResilience`, or `Resilience` in configuration |
| A write, such as `host.create` | 100 seconds, tried once | `WriteTimeout` |
| `history.get`, `trend.get` | 100 seconds, tried once | `WithTimeout(method, timeout)`, or `Timeouts:history.get` |
| `configuration.import`, `configuration.importcompare`, `configuration.export`, `history.clear`, and the `massadd`, `massupdate`, `massremove` and `propagate` methods | 300 seconds, tried once | `WithTimeout(method, timeout)`, or `Timeouts:<method>` |

- A write gets longer than a read because the server may still commit it after the client stops waiting. A `TimeoutException` from
  a write doesn't mean it failed: read the object back before you send it again.
- A method with its own deadline is tried once within it, so a slow `history.get` isn't sent a second time while the server still
  runs the first.
- `ZabbixClientOptions.Timeouts` starts with these defaults. Set a key to change one, or remove it to put the method back on the
  read's deadlines.
- A wide read of another kind, such as a `host.get` that selects every item, still has 10 seconds an attempt. Name it:
  `WithTimeout(ZabbixApiMethod.HostGet, TimeSpan.FromMinutes(2))`.

### Name your application

Every request carries a `User-Agent` that names the SDK and its version, such as `Community.Zabbix/1.0.0 (.NET 10.0.1; Linux)`, so
a Zabbix operator can tell these calls apart in the web server's log. `WithApplicationName("inventory-sync")`, or `ApplicationName`
in configuration, puts your application's name first. To send no `User-Agent`, clear it:
`ConfigureHttpClientBuilder(http => http.ConfigureHttpClient(c => c.DefaultRequestHeaders.UserAgent.Clear()))`.

For a read, the pipeline keeps the standard handler's defaults:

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
  stop retrying, narrow it to nothing: `Retry.ShouldHandle = _ => PredicateResult.False()` (`PredicateResult` is Polly's, so
  the file needs `using Polly;`).
- `AddResilience` adds a strategy inside the standard handler, so it runs once for each attempt: a timeout of your own, or a chaos fault
  in a test. It never replaces the standard handler or its gate. Don't add a retry there, because it would retry inside the standard
  handler's own.
- `ConfigureHttpClientBuilder` adds a delegating handler inside the SDK's pipeline. A primary handler given there replaces the
  SDK's own, and with it the connection lifetime that follows DNS. Use `WithProxy`, `WithClientCertificate` or
  `ConfigureSocketsHttpHandler` to keep it.
- Nothing limits the request rate per endpoint ([known limitations](../reference/known-limitations.md#behaviour)).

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

## Check what the server's version supports

```csharp
Version version = await zabbix.GetApiVersionAsync();
bool hasRules = ZabbixApiMethods.Supports(ZabbixApiMethod.CepRuleGet, version);
```

`GetApiVersionAsync` reads the server's version once per client. That version gates every method that isn't in all three versions,
every get option that isn't (one newer than its get, or one a version took out of it), and the request fields a version refuses. A
call the version doesn't have throws `ZabbixVersionException`, a `NotSupportedException`, before anything is sent. Its `Method`,
`Field`, `ServerVersion`, `Since`, `RemovedIn`, and `Replacement` say what's refused and what to use instead.

To hear about it at compile time instead, name the server in the project file, `<ZabbixServerVersion>7.0</ZabbixServerVersion>`:
the analyzer in `Community.Zabbix.Api` then warns where code uses a member that version lacks (ZBX2001, ZBX2002; see
[Analyzer diagnostics](../analyzer-diagnostics.md)).

- A get option matters most: a get that doesn't know an option ignores it, so 8.0's `maintenance.get` `triggerids` on 7.4 would
  read every maintenance.
- A request field newer than the oldest version is the server's to judge: its absence from an older version's rules proves nothing.
- `SendAsync` gates nothing: it sends what it's given.

- Versions compare by major and minor.
- To test first, call `ZabbixApiMethods.Supports(method, version)` or `ZabbixApiMethods.SupportsField(method, field, version)`.
- A fake client throws the same exception with its data: its constructors are public, as [16. Test your
  code](16-testing.md#throw-what-the-client-throws) shows.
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
([known limitations](../reference/known-limitations.md#behaviour)).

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
  declares. See [Configuration](13-configuration.md).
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
[Register from the host builder](13-configuration.md#register-from-the-host-builder).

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
  got no answer (a failed connection, a timeout, an open circuit, a page that isn't the API's) is not healthy. Any other answer is
  healthy, another refusal included, and so is a reply the client couldn't use: one larger than `MaxResponseContentBytes`, or a
  result the model couldn't read. Those fail the call, and the server did answer.
- When the client has been idle longer, the check calls `apiinfo.version`. It takes no credential and prolongs no session, so its
  answer never clears a refused credential, and it counts as a call, so checks less than 30 seconds apart send one request.
- When the server doesn't answer or refuses the credential, the check reports `failureStatus`, `Unhealthy` unless you pass another.
- Its name is `zabbix-client-prod`, or `zabbix-client` for the unnamed client, and its tags are `zabbix` and `api`, unless you pass
  `name` and `tags`. `timeout` limits how long it may take.

## Try it

**Exercise 2.1: Disable the lab's hosts.** Write a program that disables every host tagged `env` = `lab`, and turns them back on.
[Create and update objects](#create-and-update-objects) gave `web-02` that tag, so it needs that section's host.

<details>
<summary>Hint</summary>

Read the hosts with their tags, then update each one through the client's indexer. See [Read objects](#read-objects) and
[Create and update objects](#create-and-update-objects).

</details>

<details>
<summary>Solution</summary>

```csharp
using Community.Zabbix;
using Community.Zabbix.Requests;

await using var zabbix = new ZabbixClient("https://zabbix.example/", Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

var lab = await zabbix.Hosts.GetAsync(q =>
{
    q.Tags = [new ZabbixTagFilter("env") { Operator = ZabbixTagOperator.Equal, Value = "lab" }];
    q.Output = [ZabbixHostFields.HostId, ZabbixHostFields.HostName];
});

foreach (ZabbixHost host in lab)
    await zabbix.Hosts[host.HostId!.Value].UpdateAsync(h => h.Status = ZabbixHostStatus.Disabled);
Console.WriteLine($"disabled {lab.Count}");

foreach (ZabbixHost host in lab)
    await zabbix.Hosts[host.HostId!.Value].UpdateAsync(h => h.Status = ZabbixHostStatus.Enabled);
Console.WriteLine($"enabled {lab.Count}");
```

With only `web-02` tagged, it prints `disabled 1`, then `enabled 1`. A node by id, `Hosts[id]`, sends the update without reading
the host first. The lambda sets only `Status`, so nothing else
changes. [Chapter 3](03-linq-queries.md#act-on-what-a-query-selects) does the same in one call with a query.

</details>

**Exercise 2.2: Catch a refused create.** Create the host group `Zabbix servers`, which exists on every server, and print the
error's kind and what the server said instead of letting the exception end the program.

<details>
<summary>Hint</summary>

See [Handle errors](#handle-errors).

</details>

<details>
<summary>Solution</summary>

```csharp
using Community.Zabbix;

await using var zabbix = new ZabbixClient("https://zabbix.example/", Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

try
{
    await zabbix.HostGroups.CreateAsync("Zabbix servers");
}
catch (ZabbixApiException e)
{
    Console.WriteLine($"{e.Kind}: {e.Detail}");
}
```

```text
Validation: Host group "Zabbix servers" already exists.
```

A group name that already exists is refused by the server's validation, so `Kind` is `Validation`. Branch on `Kind`, not on
the message.

</details>

## Check yourself

- You can say when to use `ZabbixClient` and when to use `ZabbixWireClient`.
- Your token stays out of your source.
- You ask for only the fields you use.
- You can say which failures the client retries, and why it never retries a write the server may have received
  ([What gets retried](#what-gets-retried)).
- You know what `ZabbixVersionException` means, and when it's thrown.

## Next

[3. Query with LINQ](03-linq-queries.md): write the same reads as typed queries, and act on what they select.

Later chapters cover what this one points to:

- [6. Read and watch values](06-read-and-watch-values.md): read latest values and history by host and item, and watch them.
- [13. Configuration](13-configuration.md): bind the same clients from `appsettings.json` and environment variables.
- [15. Telemetry](15-telemetry.md): the API's spans, metrics, and log events, and redaction.
- [16. Test your code](16-testing.md): fake the client, or answer its HTTP calls.
- [Troubleshooting](../reference/troubleshooting.md), [Known limitations](../reference/known-limitations.md), and
  [SECURITY.md](../../SECURITY.md).
- The [QueryApi, MinimalApi, WorkerService and ClientTests samples](../../samples/README.md).
