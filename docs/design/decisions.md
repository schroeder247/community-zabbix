<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
-->
# Design decisions

The SDK's design rules are: platform first (the BCL, Microsoft libraries and .NET extension points before owning
anything); a hand-written type needs a recorded reason; native interfaces implemented all the way down; designed errors;
full telemetry; test-driven. This file records how they apply to Zabbix: the vocabulary, the map from each Zabbix
concept to a .NET type, the decisions taken with their reasons, the shapes tried and rejected, and the measured facts
the decisions rest on. Record a new decision here so it is not re-argued; [the architecture](architecture.md) shows the
resulting shape.

## Precedence

Where a decision, a rejected shape or a convention in this repository's documents disagrees with Microsoft's published
guidance (on Microsoft Learn: the Framework Design Guidelines, the library guidance, the Microsoft.Extensions
documentation, the PowerShell cmdlet development guidelines) or with the shape of the Microsoft libraries that guidance
names, Microsoft's guidance wins and the document is corrected, with the source cited in the corrected passage. The
order is Microsoft's guidance, then this register, the architecture, the binding survey, the platform survey and the
ADRs: a lower document may add to a higher one and never contradicts it. Where the code still differs from a corrected document, the difference is listed under
[Documented divergences, to be closed](#documented-divergences-to-be-closed) until a change closes it.

---

## Vocabulary

- **Zabbix noun first, .NET role on top.** *host*, *item*, *key*, *value*, *clock*/*ns*, *trigger*, *template*,
  *host group*, *proxy*, *proxy group*, *trapper*, *sender*, *active check*/*passive check*, *history*, *trend*,
  *event*, *problem*, *maintenance*, *discovery* (LLD), *autoregistration* keep Zabbix's spelling, then PascalCase /
  `I` / `Async`. Never *device*. Never HTTP words for the framed protocol: it is the *Zabbix protocol header*
  (`ZabbixHeader`), a *frame*, a *request*. *Proxy* is Zabbix's proxy, never a .NET or HTTP proxy in an identifier.
- **Type prefix `Zabbix`; shell noun prefix `Zbx`.** `ZabbixItem`, `ZabbixItemKey`, `ZabbixClient`; `Get-ZbxHost`,
  `Connect-ZbxServer` (shell users know the short noun; a shell noun is not a type name). Every generated type is
  `Zabbix`-prefixed (`ZabbixHost`, `ZabbixItemGetParameters`, `ZabbixHostCreateRequest`). The Framework Design
  Guidelines ask for exactly this qualification of generic names ("DO NOT introduce generic type names such as
  `Element`, `Node`, `Log`, and `Message` ... qualify the generic type names", [names of
  namespaces](https://learn.microsoft.com/dotnet/standard/design-guidelines/names-of-namespaces)). The same page asks
  for a prefix on the namespace, and the root namespace is `Community.Zabbix`: the word the package ids, the
  assemblies and the modules carry ("Zabbix's trademark and licences"), so `Zabbix` alone stays free for the vendor and
  for other libraries, and a developer types the name they installed (`using Community.Zabbix;`).
- **The root namespace holds what a caller names; requests are one level down.** `Community.Zabbix` holds the clients,
  builders, options, the `Add…`, `Map…`, `CreateBuilder` and verb extensions, the typed values, the read records, the
  enums, the `…Fields` catalogues and the exceptions. What a caller sends is in `Community.Zabbix.Requests`, by its
  role and not its name: every request, the records nested in one, every get's parameters, filter and search. A caller
  reaches them through a lambda or a target-typed `new()`, and adds `using Community.Zabbix.Requests;` only to name one.
  What a server returns stays in the root, even a record whose name ends in `Filter` or `Request` (`ZabbixActionReadFilter`). The modules add no type accelerator; a script casts with the
  full name (`[Community.Zabbix.Requests.ZabbixHostCreateRequest]@{…}`). The Azure SDK guidelines ask for few types in
  the main namespace ([ADR 0021](../adr/0021-namespaces.md)).
- **The sample is `ZabbixValue(HostName, Key, Value, Time)`.** `Time` is a `DateTimeOffset`, the BCL's instant. The record
  keeps the wire's seconds and nanoseconds internally, because a `DateTimeOffset` has 100 ns ticks and two values 50 ns
  apart would collide on history's `(itemid, clock, ns)` key when the SDK forwards them. Not `Sample` or `Reading`.
- **The root is `ZabbixClient`**: one endpoint and one credential, the client of one Zabbix server. The Azure SDK
  guidelines name the root a caller talks to a service through: "DO name service client types with the Client suffix"
  ([.NET Azure SDK guidelines](https://azure.github.io/azure-sdk/dotnet_introduction.html)), and
  `IZabbixClientFactory` keeps the `IHttpClientFactory` shape. Not `ZabbixServer`: it reads as the server itself, which
  this library never runs.
- **`Watch` is the one word for continuous observation** (`node.Watch(plan)`, and the watch `Start-ZbxWatch` starts:
  a job, which `Receive-Job` reads and `Stop-Job` stops, ADR 0023). **`Send` is the
  verb on the push seam** (`zabbix_sender` is the tool, `sender data` the request). A proxy *uploads* (`proxy data`).
  A store is **drained** by the sender and **pumped** into by an agent; "block", "link", "post" and "offer" are not in
  the vocabulary.
- **`GetAsync(parameters)` reads, `FindAsync(id)` reads one object or `null` (as `DbSet<T>.FindAsync` does),
  `CreateAsync`/`UpdateAsync`/`DeleteAsync` write; one request answers one id, several answer the list.** The parameters are the wire's own
  words (`Filter`, `Search`, `Sort`, `Output`, `Limit`): `Output` is not `Select`, because the API returns fields,
  it does not project. There is no LINQ-style query provider over them (ADR 0006): it would compile the same small
  grammar a second way, and the typed parameters already serve every consumer.
- **`As*` is lazy, `To*` materialises, `Try*` never throws.**
- **Push-plane nouns:** a **listener** accepts (`ZabbixListener`), a **trapper** takes values, an **uplink** is a
  proxy's side of the server conversation (`ZabbixProxyUplink`), a **feed** is the connector's stream, a **wire** is
  the server's own request set (`ZabbixWireClient`). `ZabbixProxyClient`, `ZabbixConnector` and `ZabbixHostClient` are
  generated API clients, so a protocol façade never ends in `Client` and never takes an API object's bare name.
- **Two TLS vocabularies, two types.** `ZabbixTlsConnectMode` is how a connection is made (one mode), the API's
  `tls_connect` and the wire's `ZabbixTlsOptions.Mode` alike: `Community.Zabbix.Abstractions` declares it, because
  `Community.Zabbix.Wire` can't reference the API (ADR 0006), and the generator names it without writing it.
  `ZabbixTlsAcceptModes` is the generated `[Flags]` enum of Zabbix's 1/2/4 bits, so a listener's `TlsAccept` is a set
  (`psk,cert` is `Psk | Certificate`), enforced per connection.
- **A set is plural, a choice is singular.** A `[Flags]` enum is named in the plural (`ZabbixTlsAcceptModes`,
  `ZabbixPasswordCheckRules`, `ZabbixEventActions`, `ZabbixDiscoveryKinds`) and has `None = 0`, the empty set, as the
  framework's flags enums do: the API accepts it for `passwd_check_rules`, and refuses it for `tls_accept`, which
  `ZabbixTlsAcceptModes.None` says (a test and two consumers use the member); a single-code
  enum is singular (`ZabbixHostPrototypeInterfaceMode`, not `...CustomInterfaces`). Every flags member is one bit or a
  union of the others (ZBX0008 otherwise).

## The domain-to-type map

**Mated**: the platform type is the model. **Owned**: no platform type fits, and the reason is written at the type.

| Zabbix object (source) | Type | Status |
| --- | --- | --- |
| ZBXD frame (`comms.c`) | `ZabbixHeader` on `PipeReader`/`IBufferWriter`, `BinaryPrimitives`, `ZLibStream`; upstream's validity rules; a reply capped at 16 MiB by default (upstream: 1 GiB) | mated |
| server node `host[:port]`, `[v6]:port` (`ip.c`) | `DnsEndPoint`, which has no parser, so `ZabbixEndPoint.Parse` and `Format` read and write the grammar | BCL |
| HA node list (`commshigh.c`) | `ZabbixNodeLink`: connect-phase failover, sticky node, walked over the declared node list as upstream walks it | owned |
| `;` HA nodes versus `,` destinations (`cfg.c`) | Text, as Zabbix writes it; `ZabbixEndPoint.ParseServerActive` reads it | BCL |
| item key `name[p,"q",[a,b]]` (`expr.c`) | `ZabbixItemKey`: the verbatim text is the identity, parameters a view | owned |
| item delay, flexible and scheduling (`interval.c`) | `ZabbixInterval`, one grammar for the API, the agent and the proxy; an agent's schedule (`GetNextCheck`) + a due `PriorityQueue` on `TimeProvider` | owned |
| low-level discovery data, an LLD macro's characters (`macro.c`) | `ZabbixDiscovery`: an `IReadOnlyList` of rows, `ISpanParsable`, written with `Utf8JsonWriter`; a macro is `{#NAME}` of upper-case letters, digits, `.` and `_` | owned (no BCL type is discovery data) |
| a histogram's percentile from its buckets (`calc.c`, `histogram_quantile`) | the agents' `.pNN` keys, interpolated as `bucket_percentile` interpolates, written from a description of the method and pinned by Zabbix's own cases (`zbx_eval_execute.yaml`) as data | owned |
| an application's instruments | `IMetricsListener` named after the agent, fed by Microsoft's metrics rules (`AddMeter`, `EnableMetrics`, the `Metrics` section) | mated |
| another .NET process's diagnostics port: ProcessInfo2/3, ProcessEnvironment, CollectTracing2/3 and StopTracing (dotnet/diagnostics `ipc-protocol.md`) | the .NET applications package's own client over `Socket` and `NamedPipeClientStream`, written from the protocol document: connected by exact path, a pipe at `TokenImpersonationLevel.Identification`, `OTEL_SERVICE_NAME` alone of the environment kept, and the session's stream handed to TraceEvent; Microsoft's `DiagnosticsClient` and `DiagnosticsClientConnector` are banned whole | owned (the client opens a pipe at the impersonation level, and its `GetProcessEnvironment` decodes every variable) |
| a runtime's metric and event-counter events (`MetricsEventSource`, `EventCounters`) | TraceEvent's `EventPipeEventSource`; payloads read as dotnet/diagnostics' `TraceEventExtensions.cs` (MIT) reads them, in the project's own code with the file and lines cited; event counters before .NET 9 given the .NET 9 instruments' names | mated |
| a length of time (`API_TIME_UNIT`: an item's history, trends and timeout) | `ZabbixDuration`, from a `TimeSpan` or a macro | owned (a `TimeSpan` holds no macro) |
| an interface's port (`API_PORT`) | `ZabbixPort`, from an `int` or a macro | owned (an `int` holds no macro) |
| clock + ns | `DateTimeOffset` in every public signature, with an internal exact instant behind it; every `(clock, ns)` pair of a record is one member and every Unix time a `DateTimeOffset` of its second (`DesignConformanceTests.Clocks`) | BCL |
| a date (`API_DATE`, `YYYY-MM-DD`) | `DateOnly` | mated |
| a time of day (seconds after midnight, a `start_time`) | `TimeOnly` | mated |
| object id (`bigint unsigned`; the API's decimal string, the framed protocol's number; `0` for none) | `ulong(ulong)`: `ISpanParsable`, `IUtf8SpanParsable`, `ISpanFormattable`, `IUtf8SpanFormattable`; one type on the API's records, the wire's rows and the hosts' assignments; `0UL` is `0`; a CUID id (`auditid`, `recordsetid`, `ha_nodeid`: a 25-character string, `ZBX_TYPE_CUID`) is a `string`, never a `ulong` | owned (a `ulong` carries the number but neither JSON form nor the one name across packages) |
| API version | `System.Version`; methods gated by `ZabbixSupportedAttribute`, a get's options where they arrived and where they left, a request's fields where a version refuses them (`ZabbixApiMethods.SupportsField`), refused with `ZabbixVersionException` before sending | mated |
| proxy and server component version | `System.Version` in the public members; the internal `ZabbixComponentVersion` reads upstream's spelling into it | owned parse, mated value |
| allowed peers / `Server=` / `trapper_hosts` | `ZabbixPeer` per entry, `IPNetwork` for an address or a block; a listener's list names resolved per check, empty refused; an item's `trapper_hosts` names resolved when a proxy takes a configuration and again at each pull (the check is synchronous), a lookup that fails keeping the last addresses found | owned |
| TLS certificate mode (`tls_openssl.c`) | `SslStream` + `CertificateChainPolicy` + `CustomRootTrust`; revocation from `TLSCRLFile` only | mated |
| certificate issuer/subject pins | `ZabbixCertificateName` over `EnumerateRelativeDistinguishedNames` and `AsnReader` | owned |
| TLS-PSK | BouncyCastle: upstream's TLS 1.3 pair and six TLS 1.2 suites, P-256 only; `ZabbixTlsAcceptor` server side | owned (no PSK in .NET) |
| JSON-RPC envelope (`CJsonRpc.php`) | `JsonRpcTransport` writing `Utf8JsonWriter` | owned |
| JSON-RPC error `{code, message, data}` | `ZabbixApiException` + `ZabbixApiErrorKind` | mated |
| the API model | generated from `schema/zabbix-api.json`, extracted from the 7.0/7.4/8.0 PHP source | mated |
| enum values (`defines.inc.php`), 0/1/2 fields | per-object enums read by `ZabbixEnumConverter<TEnum>` | owned converter |
| `.get` filter/search grammar (`dbFilter`) | the generated `*GetParameters` records (`Filter`, `Search`, `Output`) | generated (`IQueryable` and an expression walker rejected) |
| history paging (`time_from` inclusive; `clock,ns`) | `ZabbixHistoryRead`: a second cursor, saturated seconds read whole, k-way merge | owned |
| trapper frontend requests (`queue.get`, `status.get`, `zabbix.stats`, `item.test`) | `ZabbixWireClient`; each reply a record the wire's JSON context reads (`ZabbixServerStatus`, `ZabbixServerStatistics`, `ZabbixItemTestResult`) | mated shape |
| active heartbeat (one-way) | `ZabbixNotificationCallback`, a delegate beside `ZabbixExchangeCallback` | owned |
| passive proxy (conversations) | `ZabbixConversationCallback` owning the connection | owned |
| proxy config (tables, deltas) | `ZabbixProxyConfiguration`: merged by id, a `FrozenDictionary` per revision | mated |
| a value computed at `proxy data` time; a task; a pushed config; `zabbix.stats` | `ZabbixProxyDataCallback`, `ZabbixProxyTaskCallback`, `ZabbixPassiveProxyConfigurationCallback`, `ZabbixProxyStatisticsCallback`, `ZabbixProxyQueueCallback` delegates | mated |
| upload state | `ZabbixSendOutcome.Held` | owned |
| store / durable store | `ZabbixStore<T> : ChannelWriter<T>, IAsyncEnumerable<T>` / `ZabbixEntityFrameworkStore<T>` (a table per store) | mated |
| telemetry | `ZabbixLayerTelemetry` per layer on `ActivitySource`/`IMeterFactory`; `[LoggerMessage]` per layer; `DataClassification` + the redactor | mated |
| lifecycle / limits / health / cadence | `IHostedLifecycleService` / `RateLimiting` / `IHealthCheck` / `PeriodicTimer` over `TimeProvider` | mated |
| shell value → SDK record | `ZabbixRecordConverter : PSTypeConverter`, registered by the generated `Community.Zabbix.types.ps1xml` | mated |
| unmodelled wire field on a read record | `ZabbixAdditionalFieldsAdapter : PSPropertyAdapter` | mated |
| the module's reference (an id, a name, a piped object) | `ZabbixReference<TEntity>` over the SDK's `ulong` | owned |

## Decisions

### Groups, templates and proxies are selections, not rungs

A host is in many groups and has many templates, so neither can be a container in a tree without lying about
cardinality. `client.HostGroups["x"].Hosts` is a view over the host set; narrowing preserves the type. *Consequence:* the tree has
three tiers (server, host, item) and no subtree axis.

### The `.get` grammar is the whole query language

`filter` is equality/IN, `search` is substring (a field may take a list of patterns), and `searchByAny` turns both from
AND across fields into OR. There are no comparison operators. *Consequence:* the SDK never returns `IQueryable<T>` over
the API; the typed `*GetParameters` record is the query, and a field it does not name goes nowhere. The field names are
typed too, from the same description: `Zabbix{Object}GetFilter` holds one list per field `filter` accepts, typed as the
read record types the field (`Status = [ZabbixHostStatus.Enabled]`), `Zabbix{Object}GetSearch` one text per field
`search` accepts, and `Zabbix{Record}Fields` every field of a record an `output`, a `select` or a `sortfield` names, as a
`ZabbixField<TRecord>` under its C# name, so a host's field doesn't compile in an item's query. A get's sort is one list
of fields with their directions (`Sort`), sent as the `sortfield` and `sortorder` lists in step. `Filter` and `Search`
are the generated `Zabbix*GetFilter` and `Zabbix*GetSearch`, never `null`, so `q.Filter.HostName = ["web-01"]` binds.
*Why a filter is also a dictionary:* each is an `IReadOnlyDictionary<string, ZabbixFieldValue>` whose indexer sets a
field the record does not type (one the API accepts but the description cannot place), so that field is still sent.

### The Zabbix source is the model's authority

`tools/ZabbixApiExtract` evaluates the PHP API's `$api_input_rules`, `defines.inc.php`, `ACCESS_RULES` and
`CApiServiceFactory` per version (7.0, 7.4, 8.0) into `schema/zabbix-api.json`, the generator's one input. *Why:* a
model taken from a previous SDK recompiles its defects faithfully (swapped enums, 0/1/2 fields as `bool`, fields
dropped on 8.0). *Consequence:* a 0/1/2 field is an enum, availability per version is data, and the reason to re-open
is Zabbix publishing a machine-readable schema.

### A read record is what its get returns, named as the frontend names it

A read record's members are the fields its object's get returns: the output rule's or `OUTPUT_FIELDS`, the computed
ones, and under `output=extend` the table's columns the object's own writes take, less what the get takes out of every
object and the columns another object sharing the table owns. *Why:* reading every column of a shared table would give a
template a host's `ProxyId` and `TlsPsk`, a discovery rule an item's `History`, a host a template's `VendorName`: members
that are always empty or never sent, typed and documented as if they meant something. A field the server sends that a
record does not name is still in `AdditionalFields`. Where the wire's word misleads, the member takes the frontend's:
a trigger's `description` is its `Name` and its `comments` its `Description` (`New-ZbxTrigger -Name`, as `Get-ZbxTrigger
-Name` selects by `description`), and a template's `templates` are `ChildTemplates` beside `ParentTemplates`,
while a request's `LinkedTemplates` are the templates it links. *Consequence:* the wire name is on every member
(`JsonPropertyName`) and in its sentence, so the API reference still finds it.

### A field whose meaning depends on another field stays a documented number

An item's `authtype` (and an item prototype's, a discovery rule's and its prototype's) is one wire field with two
vocabularies chosen by the item's `type`: `ITEM_AUTHTYPE_PASSWORD`/`_PUBLICKEY` (0, 1) for an SSH item and
`ZBX_HTTP_AUTH_NONE` to `_DIGEST` (0 to 4) for an HTTP agent item. One enum over both would give 0 and 1 two names each,
which CA1069 forbids ("Enums should not have duplicate values",
[CA1069](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1069)); two typed properties
over one wire field would be two members writing the same JSON name. The field stays an `int`; its documentation and
the cmdlets' help list both vocabularies, and the two enums the API has for them (`ZabbixItemAuthenticationType` on a script,
`ZabbixHttpAuthentication` on a connector and a web scenario) name the values for a caller who casts. A time of day
is not such a field: a maintenance period's and a report's `start_time` are seconds after midnight whatever else the
record says, so they are `TimeOnly` (the `timeofday` kind, `ZabbixTimeOfDayConverter`; `ZabbixTimeOfDayAttribute`
reads a number as seconds in the shell).

### One generator, at build time

One Roslyn incremental generator over the API description emits the records, the clients, the JSON context and the
PowerShell CRUD cmdlets. A source generator's output is invisible to other generators in the same compilation, so the
records live in `Zabbix.Api` and the clients in `Zabbix.Sdk`, and the System.Text.Json context is real source that the
same emitter writes. *Consequence:* no hand-kept manifests, models, builders or CRUD cmdlets: what the generator
cannot derive from the model is reviewed data in `schema/overlay.json`, carried into the description and checked
against it (the object an id refers to, a field required only under a condition, and the cmdlets' own shape: the
objects left to hand-written commands, the builders, the switches, the objects whose visible name sits beside a
technical one, and the property a field takes where its own name would hide a `PSCmdlet` member); so is the kind a field
of a typed grammar takes (the overlay's `fieldKinds`: `interval`, `duration`, `port`, `itemkey` and `list:peer`, as
`clock` and `timeofday` are, so the merge checks each against the model). Three choices stay in the generator as code: the `PSCmdlet` members a parameter would hide (a fact of PowerShell), the field a record is
named by (`ZabbixCmdletEmitter.EntityNameField`: a user's `username`, the `host` of the objects in the hosts table,
else `name`), and the order of the objects a `Get-` help example prefers to scope by. A field whose name would hide a
member and that the overlay does not name takes its name followed by `Value`, a rule.

### A list read is one reply

A list `GetAsync` answers `Task<IReadOnlyList<T>>`, read whole and bounded by `ZabbixClientOptions.MaxResponseContentBytes`.
Its lazy twin `EnumerateAsync` answers `IAsyncEnumerable<T>`, read page by page. *Why:* the `.get` grammar has `limit`
but no offset and no comparison operator, so neither an offset nor an id cursor (`id > last`) can be built over it, and
a pager that re-reads with a growing `limit` costs the square of the result. Two things can be built instead. Events,
problems, alerts and the audit log have a moving filter sorted into a cursor (`eventid_from`, `time_from`), so their
`EnumerateAsync` pages on it (ADR 0018, section 6). Every other list get with ids of its own takes them as an IN list,
so its `EnumerateAsync` reads the ids first and the objects 5,000 ids at a time (ADR 0033). *Consequence:* every
generated list read's remarks name its `EnumerateAsync`, or say why it has none
(`GeneratedApiTests.Every_list_read_says_it_is_one_reply_and_why`). History is paged by the tree (by time).

### Indexers mint sub-clients without a call

`client.Hosts["web-01"]`, `client.Hosts[10084]` and `host.Items[key]` mint sub-clients (the Azure `GetBlobContainerClient`
shape). A host or a host group is one node type whether an id or a name reached it, at every depth (`HostGroups["Linux"].Hosts[10084]`
too). An item is not yet: `host.Items[key]` is the tree's `ZabbixItemNode`, and `client.Items[id]` the generic object node,
without the latest value, the history or `Watch`, until an item reached by id can name its host without a call. An
indexer must not do I/O, and minting costs no call.
*Consequence:* the first read of a missing name or id throws `ZabbixNotFoundException : KeyNotFoundException`, and
`ExistsAsync` is the Tester-Doer beside it, at every depth. Every `Get…Async` that finds nothing throws it, and its
`Find…Async` returns `null` (ADR 0013, section 4).

### A client's name is its key

`AddZabbixClient(name)` on the host builder and on a service collection registers a keyed client: the name is its key, its row
(`Zabbix:Clients:{name}`) and its connection string. The unnamed client, `AddZabbixClient()`, is the plain `ZabbixClient`, with
its own row, `Zabbix:Client`, and connection string, `ConnectionStrings:Zabbix`. An Aspire integration spells it the other way
(`Add…Client(connectionName)` registers the plain type, `AddKeyed…Client(name)` the keyed one); the SDK keeps one meaning for a
name across both doors and the factory, `IZabbixClientFactory.CreateClient(name)`, so a name never means "the plain type" in one
place and "a key" in another.
*Consequence:* `ApiClientConfigurationTests` resolves the unnamed door's client as the plain type and a named one by its key.

### Each package describes its rows of the configuration document

A package that binds rows of the `Zabbix` document ships `ConfigurationSchema.json` at its root and a
`buildTransitive/<tfm>/<PackageId>.targets`, one for each target framework, that adds the file as a `JsonSchemaSegment` with
`FilePathPattern="appsettings\..*json"`: the layout Aspire packs every client integration in
([src/Components/Directory.Build.targets](https://github.com/microsoft/aspire/blob/main/src/Components/Directory.Build.targets),
[src/Components/Common/Package.targets](https://github.com/microsoft/aspire/blob/main/src/Components/Common/Package.targets)),
whose [checklist](https://github.com/microsoft/aspire/blob/main/src/Components/README.md) requires the file. Visual Studio collects
those items and builds the schema it applies to `appsettings*.json`, and any editor that reads JSON Schema can take the file
itself ([dotnet/aspire#963](https://github.com/dotnet/aspire/discussions/963), the maintainers' answer). As Aspire's
[ConfigurationSchemaGenerator](https://github.com/microsoft/aspire/tree/main/src/Tools/ConfigurationSchemaGenerator) does, the
build writes the schema after each compile from the options types and their XML documentation, in its shape (nested from the
root, a row's name as `additionalProperties`, an enum's names, `TimeSpan`'s pattern, properties sorted), and the checked-in copy
is the one packed. Two things differ. The project lists its rows as `ZabbixConfigurationSchema` items, not with an assembly
attribute, so the shipped assembly carries nothing for it. And the tool loads the compiled assembly rather than reading its
metadata, so a key's default is what a fresh options object holds, where Aspire's states one only for a `bool` whose
documentation names it; a default that depends on the machine is left out, so the file is the same everywhere.
*Consequence:* `ConfigurationSchemaTests` fails while a checked-in schema differs from what the build writes or lacks a key the
configuration guide documents, and the package smoke fails a package without its schema or its segment.

### One raw door; the plumbing under it is internal

`ZabbixClient.SendAsync` is the one raw JSON-RPC door. The transport under it, the clients' transport constructors,
the scalar-result readers the generated clients call and the API-error classifier are internal ("do not expose
implementation details", [type design](https://learn.microsoft.com/dotnet/standard/design-guidelines/type)); a test
substitutes a client through its protected constructor and virtual calls, never by handing it a transport.
`ZabbixHttp` stays public: its request-option keys are what a handler added through `ConfigureHttpClientBuilder` reads to see a
request's `ZabbixApiMethod` and deadline, the extension point the HTTP pipeline offers, and `ZabbixApiMethods.IsIdempotent` tells a
read from a write.
`IZabbixTransport` stays public as the credential's seam: a credential is handed it in `ZabbixTokenRequestContext` to log
in through (a session's `user.login`), and Abstractions carries it so a credential is written without the SDK (ADR 0006).
No other public member takes or returns it. The container registers it only keyed by the client's name, the seam the
PowerShell module's server-protocol session (`sid`) logs in through, and never unkeyed: an application injects
`ZabbixClient`, not a second raw door.
*Consequence:* `DesignConformanceTests.No_public_member_of_the_api_client_exposes_the_transport` (Sdk, Api and
Abstractions, the credential's seam excepted) and
`DesignConformanceTests.The_container_registers_the_transport_only_under_a_client_s_name`.

### A store is a channel, not a Dataflow block

The push plane is one line, sources → store → wire, with one consumer per edge and no predicate-routed link. A store is
a buffer with a policy, and the platform's buffer with a policy is `Channel<T>`. Both shapes were built to the same
guarantees and measured on the same harness:

| | Dataflow | Channels + `IAsyncEnumerable` |
| --- | --- | --- |
| store, 1,000,000 values in and out | 716–836 ms, 81–99 MB allocated | 252–313 ms, 8.0 MB |
| send, 20,000 batches of 50 | 125–174 ms, 13.6 MB | 177–381 ms, 9.0 MB |
| loss / back-pressure | counted drops; `Wait` postpones | the channel's own `itemDropped` and `FullMode` |
| the public contract | `IPropagatorBlock<T,T>`, a Dataflow type on the Abstractions surface | `ChannelWriter<T>, IAsyncEnumerable<T>`, the BCL's two faces |

The send loop pays a fraction of a microsecond per value for reading one item at a time, below measurement at an
agent's rates. *Consequence:* `ZabbixStore<T>` is a `ChannelWriter<T>` and an `IAsyncEnumerable<T>`; the policy's
`FullMode` is `BoundedChannelFullMode` itself; no project references Dataflow.

### Failover walks the node list as upstream does, and a pipeline retries around the walk

`ZabbixNodeLink` fails over only at connect or TLS handshake, keeps the node that answered first, moves a failed first
node behind the others, and never re-sends after the write (`commshigh.c`). A Polly pipeline wraps that attempt and never
runs inside the walk ([ADR 0014](../adr/0014-connection-resilience.md)). *Why:* a retry policy sees only the exception and
cannot tell a connect-phase failure from a reply-phase one; a Polly retry around each node re-sent frames the server had
already received (measured: three sends reached both nodes three times). So the link marks a failure that happened before
a byte of the request was written (`ZabbixUnsent`, in the exception's `Data`), and the gate retries a committed request
only when it's a read or the server drops the repeat (`ZabbixRequestTable`). *Consequence:* every connection to a server
retries on one of three pipelines, `Request`, `Config` and `Upload`, registered with `AddResiliencePipeline` under a
`ZabbixPipelineKey`; the gate is joined with a caller's `ShouldHandle` by "and", so a caller narrows it and never widens
it; `Zabbix.Wire` takes `Polly.Core` and `Polly.Extensions`, and never `Microsoft.Extensions.Resilience`.

### Classify API errors once

`ZabbixApiErrorKind` is derived from the JSON-RPC code and the `data` prefix in one place (`ZabbixApiException`), with
`IsTransient` for the retry gate. *Why:* API mode always answers in English (`initLocales('en_us')`), so the prefix is
exact; classifying once beats loose substring matches in each caller. *Consequence:* a read is retried on a transient
kind; a write only when it never left (a name resolution, connection or TLS failure, `HttpRequestError`). `error.type`
on the API span is the RPC status code itself, per the RPC semantic conventions.

### Refusals and failures are two families

A caller must tell "the peer said no" from "the peer could not be asked" without knowing every type, so every
exception the SDK throws for a Zabbix outcome is in one of two families. *Why:* without the two bases a caller has to know
every type, and a refusal thrown as an `InvalidDataException` is indistinguishable from a broken transport.

| Type | Base | Thrown when |
| --- | --- | --- |
| `ZabbixRefusedException` (abstract, `Zabbix.Abstractions`) | `Exception` | the base of every refusal: a peer read the request and declined it |
| `ZabbixApiException` | `ZabbixRefusedException` | the API answered with an error object (`Kind` classifies it) |
| `ZabbixTrapperRefusedException` | `ZabbixRefusedException` | the trapper did not answer a counted `success` |
| `ZabbixServerRefusedException` | `ZabbixRefusedException` | the server answered a wire request `failed` |
| `ZabbixAgentRefusedException` | `ZabbixRefusedException` | a passive agent refused the request as a whole; `Error` is its reason |
| `ZabbixItemNotSupportedException` | `ZabbixRefusedException` | an agent answered a typed read that it doesn't support the key; `Error` is its reason, as on `ZabbixAgentAnswer` |
| `ZabbixProxyRefusedException` | `ZabbixRefusedException` | the server refused a proxy's `proxy config` or `proxy data` |
| `ZabbixWireException` (internal, abstract, `Zabbix.Wire`) | `IOException` | the base of the wire's own exchange failures, which name the endpoint or the redirect; a caller catches them as the `IOException` they are |
| `ZabbixSenderIncompleteException` | `IOException` | a send of several frames stopped at a failed one after earlier frames were taken; it carries what was taken and what was not confirmed, the failed frame's exception inside |
| `ZabbixSenderCanceledException` | `OperationCanceledException` | the caller cancelled a send of several frames after earlier frames were taken; it carries the same as the incomplete send, and its `CancellationToken` is the caller's |
| `ZabbixVersionException` | `NotSupportedException` | the server's version does not have the method or field; nothing was sent |
| `ZabbixMfaRequiredException` | `AuthenticationException` | a session credential's user must complete multi-factor authentication, which the API can't; its `error.type` is `mfa_required`, since any other `AuthenticationException` is a refused TLS handshake |
| `ZabbixNotFoundException` | `KeyNotFoundException` | a sub-client's name or key matched nothing |

Everything else is the most specific standard type: `SocketException` (no node reachable), `IOException` (a lost
connection), `AuthenticationException` (a refused TLS handshake), `TimeoutException` (the deadline),
`InvalidDataException` (a reply that is not the protocol), `ArgumentException` and its kin, `ObjectDisposedException`.
Every wire request throws the same type for the same failure: `ZabbixWireClient` rethrows the exchange's own exception,
and a request to the server adds the request and the endpoint to its `Data` (`Zabbix.Request`,
`Zabbix.Node`), which its message does not name ([`Exception.Data`](https://learn.microsoft.com/dotnet/api/system.exception.data)).
The API plane does the same for its resilience pipeline: Polly's `TimeoutRejectedException` surfaces as a
`TimeoutException`, and its `BrokenCircuitException` and `RateLimiterRejectedException` as an `HttpRequestException`,
each with Polly's exception inside, so one `catch (TimeoutException)` serves both planes.
*Consequence:* every concrete public exception is sealed, has the three standard constructors and names its own
`error.type` (`IZabbixErrorTyped`); no library exception derives from `Exception` itself except the refusal base; a
message is a sentence and carries no personal or secret value, with one exception: a refusal's message carries the peer's
words (an API error's `data`, a trapper's or agent's `info`), because they are what its caller needs to see what was
refused, so a log site writes a refusal as a classified detail, never as the exception object (below, "Each layer owns its
log and telemetry"). `DesignConformanceTests` holds each rule. The family
follows Microsoft's exception guidance: derive from `Exception` or a common base, never from `ApplicationException`, and
use an existing type where it carries the meaning ([using standard exception
types](https://learn.microsoft.com/dotnet/standard/design-guidelines/using-standard-exception-types)); three common
constructors, and messages that are grammatically correct sentences with ending punctuation ([best practices for
exceptions](https://learn.microsoft.com/dotnet/standard/exceptions/best-practices-for-exceptions)). Sealing is the one
rule the guidelines question: "DO NOT seal classes without having a good reason to do so"
([sealing](https://learn.microsoft.com/dotnet/standard/design-guidelines/sealing)). The reason: a concrete exception
here is a classification, not a base. Its type is what a caller's `catch` and the `error.type` on a span both key on,
and both are fixed by the library (`IZabbixErrorTyped`), so a type derived outside would carry the library's
`error.type` for a failure the library never raised and be caught as one. The extension points are the abstract bases
(`ZabbixRefusedException`, and the BCL types the failures derive from), which stay open; nothing the library throws is
ever a derived concrete type, so leaving a concrete one open would offer a caller nothing they can rely on.

### The sender frames as zabbix_sender does

`ZabbixWireClient.SendAsync` sends at most `BatchSize` values (250, upstream's `VALUES_MAX`) and `MaxBatchBytes` bytes a frame,
in order, each when the one before was answered, and stops at the first frame that fails, as `zabbix_sender` stops at a
failed batch. *Why:* ten thousand values in one frame take long enough to hit the deadline, and a partial failure must be
honest: the trapper protocol has no per-call id, so a caller that sent everything again would store the taken frames
twice. *Consequence:* a first frame that fails throws its own exception (nothing was taken); a later one throws
`ZabbixSenderIncompleteException` with the answer for the frames taken and the items not confirmed; a cancellation after a
frame was taken is a `ZabbixSenderCanceledException` that carries the same, still an `OperationCanceledException` as
`TaskCanceledException` is. A send loop's batch goes as one frame (`DeliverAsync`), because its retry resends the whole
batch.

### The connection owns the certificate trust

Certificate mode reads a private key and certificates once, into a trust held by the node link (`ZabbixNodeLink`) or a
listener's acceptor, and whoever builds that connection disposes it: a wire client built from nodes, the agents and
proxies for their links, a listener for its acceptor. A façade over an exchange it was
handed owns nothing. *Why:* the key's handle otherwise lives until the collector finds it. *Consequence:* `ZabbixWireClient` is
`IDisposable`; an exchange taken from a disposed link throws `ObjectDisposedException`.
`ZabbixFrames.Over` still builds a link nobody disposes, for callers that take a delegate per call.

### One host per name

`AddZabbixClient(name)`, `AddZabbixPushAgent(name)` and their siblings are `(Name, Services)` builders whose verbs write named
options, with one instance of the class, a keyed service, and a hosted service per name. *Why:* registering an unnamed singleton makes a second agent silently run the
first one's registration.

### Each layer owns its log and telemetry

Each layer has a `{Layer}Log` of `[LoggerMessage]` events in an id block recorded on `ZabbixTelemetryNames`, and a
`{Layer}Telemetry` whose one `Start`/`Finish` pair writes the span and the duration together. *Why:* a central catalogue
of events nobody emits is not logging; a conformance test checks that every catalogued event is emitted. A layer logs
under the category of its public type, never an internal class's, so an operator's filter survives an internal rename:
the API under `ZabbixClient`, the tree under `ZabbixNode`, the wire under `ZabbixWireClient` (ADR 0010).

Three rules hold the signals to what a consumer can use. A duration histogram carries `InstrumentAdvice` bucket
boundaries in seconds (5 ms to 60 s, the OpenTelemetry request set plus the wire's 30 s deadline): without them an
OpenTelemetry SDK applies its millisecond defaults and every sub-five-second duration lands in one bucket ([advice for
histograms](https://learn.microsoft.com/dotnet/core/diagnostics/metrics-instrumentation#using-advice-to-customize-histogram-instruments)).
One rule sets a failure's level ([log
level](https://learn.microsoft.com/dotnet/core/extensions/logging/overview#log-level)): a failure whose exception is handed
back to the caller is Debug, because the caller decides what it means and logs it once; a refusal is Warning; a failure a
loop swallows is Warning when the loop's next turn retries the same work, so nothing is lost, and Error when the failure
loses work for good (a value, a record or a result it carried is dropped) or stops a component. A drop that a store's or
a queue's own policy chose (2100, 3006, 3106, 5009, 7019) is Warning: the policy chose the loss, and a counter counts it.
`DesignConformanceTests.EventIds` lists the Error events. A peer's free text (an API error's `data`, a trapper's, server's or agent's `info`) echoes the request's
values, so it is classified `ZabbixDataClassifications.PeerText` and written as `[redacted]` (`ZabbixPeerTextRedactor`;
erased by the fallback when no policy names it). A refusal's `Message` keeps the same words, which its caller needs, so an
event a refusal may reach (the SDK's 4003, 4007 and 5003, the send loop's 3100, 3103, 3107 and 3108, the passive proxy's
7031, and every event that takes a failure from a caller's own code: a source, a poll's cycle, an observable instrument and
an item handler, 3002, 3005, 3019 and 3211, a listener's handler, 6005 and 6007, and a proxy's callbacks, 7017, 7018, 7033
and 7034) writes it, bare or inside another failure (any of an aggregate's), as that classified detail and leaves the
exception object out, which a sink would render whole; the server's `info` an event takes as text (3201, 3203, 7012,
7031) is that detail too (`DesignConformanceTests.A_refusal_reaches_the_sdk_s_logs_only_as_a_classified_detail`). A
failed span's status says the error type, never the message: a span is exported unredacted ([data
redaction](https://learn.microsoft.com/dotnet/core/extensions/data-redaction)). An item key's parse failure names the rule
and the position, never the text.

### A credential never crosses the network in clear

A credential given to a server (an `ApiToken`, a `ZabbixCredential` given to the builder or the constructor) and a
plain `http` endpoint on another host fail validation unless `ZabbixClientOptions.AllowUnencryptedCredentials` is set; a
loopback endpoint is allowed, as the W3C Secure Contexts specification treats it as trustworthy, and an anonymous client
may use `http`. The wire's token, its `sid`, is held to the same rule: a `ZabbixWireClient` with a `Token` refuses its
first request to the server, before anything is written, when the link it builds is unencrypted and a node isn't a loopback
host, unless `ZabbixWireClientOptions.AllowUnencryptedCredentials` is set (a client built on an exchange isn't checked,
since the exchange decides how it connects). The module's server-wire commands (`Get-ZbxQueue`, `Get-ZbxServerStatus`,
`Test-ZbxItem`, `Test-ZbxExpression`, `Test-ZbxMediaType`) refuse it the same way, unless the trapper has TLS or the
connection was made with `-AllowUnencryptedCredential`. A loopback node is an address in 127.0.0.0/8 or `::1`, or the name
`localhost`: the wire resolves a name as written, so a name `Uri` reads as localhost (`loopback`) isn't one. *Why:* the token
or the `user.login` password would cross the network in clear on every call; the Azure SDK's bearer policy refuses the
same. Zabbix's own frontend sends its `sid` to the trapper in clear, but the 7.0 trapper accepts TLS, so the SDK can
protect what the frontend can't. One credential per client: options that carry an `ApiToken` beside a credential given in
code fail, rather than one of the two being dropped.

### Each package owns a block of event ids

An operator filters logs by event id, so an id says which package wrote it and a new event lands beside its package's
others. *Why:* blocks assigned by layer interleave packages (the send loop's events would sit inside the wire's block), so
no range could be filtered to one package. The logging generator requires an id to be unique
within its assembly ([SYSLIB1006](https://learn.microsoft.com/dotnet/fundamentals/syslib-diagnostics/syslib1006)); the
blocks extend that to the family, and an id, once released, keeps its meaning.

| Package | Block | Classes |
| --- | --- | --- |
| `Zabbix.Wire` | 1000–1999 | `WireLog`: 10xx sends, 11xx the exchange, 12xx reads from an agent, 13xx the server's requests |
| `Zabbix.Agent` | 2000–3999 | `StoreLog` 20xx–21xx; `AgentLog` 30xx–33xx (33xx `ZabbixComponent`, the lifecycle of an agent or proxy) |
| `Zabbix.Sdk` | 4000–5999 | `ApiLog` 40xx; `TreeLog` 50xx |
| `Zabbix.Proxy` | 6000–7999 | `ListenerLog` 60xx–63xx; `ProxyLog` 70xx |
| `Zabbix.Agent.DotNet` | 8000–8999 | `DotNetLog`: 80xx finding and naming applications, 81xx their sessions, 82xx their instruments |
| the PowerShell modules | 14000–14999 | `ZabbixPowerShellLog` |

An event on a hot path (every request, batch or tick) is `Debug`, never `Information`: its counts are a meter's. The
`Information` events of the client packages are the rare ones, an API version read, a session renewed, a redirect
followed, a watcher stopped. A failure is logged once, by the façade that made the exchange, at Debug as it hands the
failure back (1003, 1008, 1009, 1201, 1302); the node list's own account of it (1106, and 1111 for a redirect it did not
follow) is `Debug` too. *Consequence:* `DesignConformanceTests` holds every event in its package's
block and the client packages' `Information` events to that list. The send loop's outcomes are 3100–3106, the active
agent's conversation 32xx and the connector endpoint's 63xx.

An event's name is its method's name (`LoggerMessageAttribute.EventName` defaults to it), and the catalogue an operator
filters by, each event's id, package, level and name, is `tests/Zabbix.Tests/events.txt`.
`DesignConformanceTests.The_event_catalogue_matches_its_snapshot` compares it with the assemblies and
`Logger_message_event_ids_are_unique_across_the_assemblies` holds the ids unique across the family, so a renamed method,
a moved id or a changed level is a reviewed edit of that file, never a silent change
([logging guidance for library authors](https://learn.microsoft.com/dotnet/core/extensions/logging/library-guidance)).

### A classified log parameter needs the extended generator, in every package

`[ZabbixSecret]`, `[ZabbixPersonal]` and `[ZabbixItemKeyData]` on a `[LoggerMessage]` parameter are honoured only by the
generator in `Microsoft.Extensions.Telemetry.Abstractions`; the shared framework's generator compiles the same
declaration without a diagnostic and logs the value. So every library that declares a classified parameter references
the package, and a conformance test invokes each classified event through an unredacted `FakeLogger` and requires the
value to be absent from the message and the state. *Why:* a library that lacks the package logs the value in clear text
and nothing reports it. *Consequence:* the guarantee holds with no redaction registered (a
plain logger drops the value), and `SetZabbixRedactors` only chooses what each of the SDK's classes becomes: `Secret`
erased, `ItemKey` masked to its name by `ZabbixItemKeyRedactor` (`web.page.get[***]`), `PeerText` marked `[redacted]`
by `ZabbixPeerTextRedactor`.

### The SDK sets its redactors and nothing else

`SetZabbixRedactors` is an extension of `IRedactionBuilder` that sets a redactor for each of the SDK's own classes.
Turning redaction on (`EnableRedaction`), the logger's options and the fallback redactor stay the application's, as
[data redaction](https://learn.microsoft.com/dotnet/core/extensions/data-redaction) divides them. *Why:* the fallback
and the logger's discriminator apply to every library's data; a library that set them would decide how another
library's classes are redacted. *Consequence:* the item-key and peer-text redactors read a value with the logger's
discriminator (`system.uptime:key`) as well as without it: a key name can't hold a colon, so a name, a colon and a
tag's name is the bare key. The application keeps the logger's default.

The extension is in `Zabbix.Abstractions`, beside the redactors: `IRedactionBuilder` is in
`Microsoft.Extensions.Compliance.Abstractions`, and the `Secret` class is erased by the SDK's own redactor rather than
the implementation package's `ErasingRedactor`. So an application that takes only the wire, the agents or the proxies
sets the same redactors as one that takes the API client, and no library takes an implementation package for it.

### A record with a frontend page says what its page needs

The API records the frontend has a page for implement `IZabbixFrontendPage`, whose `ToPageTarget` gives the kind, the
id and what the routes read besides, and `ZabbixFrontend.UriFor` takes the interface. *Why:* conversions to
`ZabbixPageTarget` take an operator and a named method per record, and the target has to know every record; the
interface keeps each record's reading beside the record, and a record that gains a page needs no new overload. The
records are generated and partial, so each implementation is a hand-written part in `Zabbix.Api`, and a conformance
test holds every kind of page to the record of its API object.

### The listener keeps its own accept loop

`ZabbixListener` runs its own accept loop over Kestrel's `IConnectionListenerFactory` and publishes the connection
instruments itself. *Why:* Kestrel's `ConnectionHandler` pipeline needs `KestrelServer`, composed by a web host; every
trapper, passive agent and passive proxy would then host ASP.NET Core's server. Re-open if Kestrel is shown to run in a
worker host without one.

### Every listener fails closed

`AllowedPeers` is required on every SDK listener, the trapper included, and an empty list fails validation; "everyone"
is written out. This deliberately deviates from the upstream server's trapper, which has no peer list. *Why:* a
listener that accepts values is always told who may send them; upstream's agent and proxy already refuse an empty
`Server=`. The PowerShell listener cmdlets make `-AllowedPeer` mandatory for the same reason, `Start-ZbxPassiveAgent`
as `Start-ZbxPassiveProxy`: Zabbix's agent doesn't start without `Server=`, so the cmdlet has no loopback default. The
connector endpoint (`MapZabbixConnector`) takes a `ZabbixConnectorOptions` that names a bearer token (the connector
object's `authtype` bearer, compared in constant time), a peer list, or `AllowAnonymous` for an endpoint the
application's own authorization guards; naming none refuses the mapping.

The listeners' transport is Kestrel's socket transport registered under the key `ZabbixListener.TransportKey`
(`AddZabbixSocketTransport`), not the unkeyed `IConnectionListenerFactory`. *Why:* in a web application that unkeyed
service and its `SocketTransportOptions` are Kestrel's own; a library that registered them would serve the web
endpoints with its own choice, or be handed a named-pipe or QUIC factory
([keyed services](https://learn.microsoft.com/dotnet/core/extensions/dependency-injection#keyed-services)).

### Durability means "kept until the destination's success"

A durable store keeps a leased batch until the destination acknowledges it and leases it again after a crash with the
same sequences. The send loop reads a store through that acknowledged face (`ZabbixSendLoop.RunAsync(ZabbixStore<T>, …)`,
`ZabbixWireClient.DrainAsync(ZabbixStore<ZabbixValue>, …)`): it leases a batch, acknowledges it once delivered or rejected,
and releases it back to the store when the drain window closes on it. A value the server acknowledged and then lost (a demoted HA node) is not kept. *Why:* `success` is the
only acknowledgement Zabbix sends. A replay window after a node switch is not built.

### Only a token's owner decides that a cancellation is a stop

A library catch that treats an `OperationCanceledException` as "stopped" tests the token it owns
(`IsCancellationRequested`); any other cancellation is the callee's failure. *Why:* an `HttpClient` timeout, or any
callee's own deadline, throws `TaskCanceledException`; taken as a stop, it ends a poll's cadence or a send loop
silently while the health check stays Healthy
([cancellation in managed threads](https://learn.microsoft.com/dotnet/standard/threading/cancellation-in-managed-threads)).
`DesignConformanceTests.Every_cancellation_catch_asks_whose_cancellation_it_is` holds the rule.

### Async meets a synchronous contract at three places, and they stay

`Task.Run` and `BlockingCollection<T>` are banned in every library (`BannedSymbols.txt`, RS0030), and three places use
them, each where a synchronous contract meets the asynchronous SDK. Each carries a `[SuppressMessage]` that names this
decision, and no fourth is added.

1. `ZabbixCmdlet.Start`. PowerShell's cmdlet contract is synchronous: `ProcessRecord` returns `void` and may write only
   from the pipeline thread. The operation starts with `Task.Run`, which gives it an execution context of its own, so
   the ambient `ZabbixPipeline` it enters (an `AsyncLocal`) never leaks onto the pipeline thread and a synchronous
   prefix of the operation never runs there. The pipeline thread drains the operation's writes from a
   `BlockingCollection<T>` with the stop token: a thread that must block until items or completion is exactly
   `GetConsumingEnumerable(CancellationToken)`, where a `Channel<T>`'s reader is asynchronous only and would need the
   sync-over-async wait the banned-API list forbids.
2. `ZabbixNameCompleter`. An argument completer returns its results synchronously; the fetch starts with `Task.Run`
   for the same reason as the cmdlet's.
3. `ZabbixSessionCredential`'s login. The password provider and the login request are caller-supplied code, so the
   login starts on the pool and the caller that started it waits on its own token, as every later caller does, instead
   of running a synchronous prefix of unknown code under its own cancellation.

*Why not await:* there is no asynchronous cmdlet base or completer in PowerShell, and a shared login cannot run under
the first caller's token; each bridge is where its contract meets the SDK, and one bridge per contract keeps every
other line asynchronous. `DesignConformanceTests.Only_the_recorded_bridges_start_work_on_the_pool` holds the list.

A thread of its own isn't a bridge to the pool. TraceEvent's `EventPipeEventSource.Process` is a synchronous contract too:
it blocks until the session's stream ends. `ZabbixDotNetEventPipeSessions` runs it on one `LongRunning` task per session,
as dotnet-monitor runs it: a dedicated thread, never one of the pool's, which the session's end awaits. Every overload of
`TaskFactory.StartNew` is banned, the state-taking ones included, and that one call carries a `[SuppressMessage]` that names
this decision. `DecisionCitationTests.Every_StartNew_overload_is_banned_and_only_the_recorded_thread_uses_one` holds both.

### Platform-specific code is annotated, guarded and answered

Microsoft's [platform compatibility analyzer](https://learn.microsoft.com/dotnet/standard/analyzers/platform-compat-analyzer)
and its design ([Annotating platform-specific APIs](https://github.com/dotnet/designs/blob/main/accepted/2020/platform-checks/platform-checks.md))
are applied as they are written. CA1416, CA1418 and CA1422 are errors (`.editorconfig`), and nothing suppresses them: a
call to an API that only some systems have is guarded (`OperatingSystem.Is…()`, or a custom guard that carries
`[SupportedOSPlatformGuard]`) or made from code that carries the same platform.

- An item provider is portable, as the design leaves a partially portable API to capability checks: it lists its keys
  on every system and answers a key, parameter or mode the system lacks as not supported, with the systems that answer it
  and the one the agent runs on ("Answered on Linux only; this agent runs on Windows (x64)."), never a kernel build string.
  That is Zabbix's status for a key an agent lacks, in the SDK's own words.
- A public member that can do nothing on other systems carries `[SupportedOSPlatform]` or `[UnsupportedOSPlatform]`,
  and throws `PlatformNotSupportedException` ("… is Windows only; this process runs on Linux (x64).") if it is reached
  anyway, as the framework's own Windows-only packages do. None does today.
- A P/Invoke sits in a type that names its platforms; `ZabbixUnixCalls` names Linux and macOS, the two layouts it reads.
- An assembly that cannot run on a platform says so with a deny list, never an allow list of the systems the SDK runs on,
  which would warn every portable caller: the seven that need sockets, listeners, files or processes carry
  `[assembly: UnsupportedOSPlatform("browser")]`.
- The modules keep one build for every system. A cmdlet limited to some systems would be exported everywhere and refuse
  elsewhere with a terminating error wrapping `PlatformNotSupportedException` (`ErrorCategory.NotImplemented`), as
  PowerShell's own `Unblock-File` does; pwsh doesn't read platform attributes.

`DesignConformanceTests.Platforms` holds the P/Invokes, the public platform attributes (`Conformance/platform-surface.txt`)
and the absence of suppressions; the analyzers probe holds that CA1416 fails a library's build; `BundledItemsPlatformTests`
holds the bundled items page's platform columns against what each key answers, on each system.

### Tests touch nothing external by default

Live tests are opt-in through environment variables; unset, the suite touches no external system. The EF Core tests run
on their own database (`ZABBIX_TEST_POSTGRES`), never a Zabbix database, and on SQLite otherwise. A test double counts
as evidence only when it is shaped by the Zabbix source it stands in for.

### Records compare their collections by value

A record's synthesized equality compares an `IReadOnlyList<T>`, an `IReadOnlyDictionary<TKey, TValue>`, the
`AdditionalFields` bag and a `JsonElement` by reference, so two records read from equal replies, or built from equal
values, would be unequal (337 generated records and seven hand-written ones have such a member). Every record with such a member writes its own
`Equals(T?)` and `GetHashCode()` over `ZabbixValueEquality`: a list element by element in order, a dictionary key by key,
JSON by `JsonElement.DeepEquals`; absent is not empty. The generator emits them; the compiler's `==`, `!=` and
`Equals(object)` call them. *Why not a value-list type* (`ZabbixValueList<T>` with value equality, assigned through each
`init`): the property would still be typed `IReadOnlyList<T>`, so a caller's own list (a collection expression, an array)
would keep reference equality unless every `init` copied it into the wrapper, which costs an allocation per member and
leaks a library type through `GetType()`; equality written beside the record keeps the caller's list as given and is the
shape `ZabbixOutput<TRecord>` and `ZabbixFieldValue` have. *Consequence:* `DesignConformanceTests` builds every public
record twice from equal, separately allocated values and requires them equal with equal hashes, and `GeneratedApiTests`
requires the emitted equality on every record with such a member.

### Generated code meets the same analyzers

Generated code is held to the same rules as hand-written code, including the PublicAPI baseline and the culture rules.
Where a generated shape cannot satisfy a rule, the suppression is a `[SuppressMessage]` with its justification, never a
blanket `#pragma` or an `.editorconfig` severity: per symbol where the reason is the symbol's own (an enum Zabbix numbers
without zero, CA1008; a URL member that holds macros, CA1056; a Zabbix type word, CA1720), and in one counted,
assembly-level file where one reason covers a family (`ZabbixApiSuppressions.g.cs`: CA2227 on every sendable record's
`AdditionalFields`, the settable extension-data bag System.Text.Json requires, as `ProblemDetails.Extensions` is).
`GeneratedApiTests` requires a reason on every one and pins the family's count to what reflection finds. `PublicAPI.Shipped.txt` holds every library's
released surface and `PublicAPI.Unshipped.txt` what changed since, and a conformance test holds that. *Hence no generated-code markers:*
an emitted file starts with a plain `// Emitted by Zabbix.Generator … Do not edit.` header, never `// <auto-generated/>`,
and no type carries `[GeneratedCode]`, and `.editorconfig` sets `generated_code = false` on the generator's output. Each
marker tells the analyzers the code is generated and switches most of them off, which would exempt the larger part of
the public surface from the rules above; `GeneratedApiTests` holds every emitted file to the plain header.

### The generated surface keeps SemVer after 1.0

Most of the public surface is generated from `schema/zabbix-api.json`, `schema/words.json` and `schema/overlay.json`,
so routine model maintenance changes it. Each kind of change costs the SemVer component
[the .NET breaking-change rules](https://github.com/dotnet/runtime/blob/main/docs/coding-guidelines/breaking-change-rules.md)
assign it, and the Azure SDK's rule applies: a member is never removed in a MINOR, it is marked `[Obsolete]` first.

- **Adding a Zabbix version** (8.2) is a MINOR: its new members carry `ZabbixSupportedAttribute`, and a call the
  connected server does not support still throws `ZabbixVersionException`.
- **A field or method a newer Zabbix removed** stays in the model, version-gated, for as long as any supported version
  has it; it is not a removal from the .NET surface. The gate holds a method on both edges, a get's option on both edges
  (the extractor reads the options each version's get accepts, and a get that lets an unknown option through drops it,
  which widens a filtered read), and a request's field only where a version refuses it (`refused`): a request field
  missing from a version's rules proves nothing, since 7.0 validates `map.create`'s `links` by hand (`CMap.php`
  7.0:582-603). `ZabbixClient.SendAsync` gates nothing.
- **Dropping a Zabbix version** (7.0) is a MAJOR: members only that version had leave the surface.
- **A rename through `words.json` or the overlay** adds the new name in a MINOR and keeps the old one as an
  `[Obsolete]` forwarder until the next MAJOR.
- **An enum gaining members** (an upstream value set grows) is a MINOR; a removed value follows the field rule above.
- **A field moving into or out of an object's `notFields`** changes a record's shape and is a MAJOR unless the old
  member stays as an `[Obsolete]` forwarder.

`PublicAPI.Unshipped.txt` and RS0016/RS0017 show every such change in review; the package-validation baseline (below)
fails the build on a binary break against the last release on nuget.org.

### Assembly identity: a major-only version, no strong name

`AssemblyVersion` is `<major>.0.0.0` (`Directory.Build.props`), as the Microsoft.Extensions packages ship (10.0.0.0 for
every 10.0.x) and as [the versioning
guidance](https://learn.microsoft.com/dotnet/standard/library-guidance/versioning#assembly-version) considers: one
PowerShell session loads one copy of each assembly into the default context, and a module compiled against 1.1.0.0 would
otherwise fail to bind the 1.0.0.0 another module already loaded. [The NuGet package compatibility
rules](https://learn.microsoft.com/dotnet/standard/library-guidance/nuget-package-compatibility-rules#assembly-versioning)
say the opposite for a package outside the shared framework: change the assembly version with each release, so a patched
binary is always loaded. Their reason is .NET Framework's GAC and binding redirects, which a library built for .NET 10 and
.NET 11 only never meets, so the major-only version stays; the one-copy-per-session reason holds, and the version still never decreases.
What a changing version would give is carried by `FileVersion` instead: `VersionPrefix` and a fourth part that rises
within it (alpha.N is N, beta.N is 1000+N, rc.N is 2000+N, the release is 9999), derived from the suffix so a rebuild
gives the same number. Two builds of one prefix are told apart by it, which is how the modules decide which of two copies
under one assembly version is newer (`ZabbixModuleDependencies`). `tools/Test-ZbxReleaseVersion.ps1` and
`DesignConformanceTests` hold the mapping. The assemblies are not strong-named. [The strong-naming
guidance](https://learn.microsoft.com/dotnet/standard/library-guidance/strong-naming) is a CONSIDER aimed at .NET
Framework consumers; these libraries target net10.0 and net11.0 only, where the runtime neither validates nor uses the
signature.
*The trigger to revisit:* a .NET Framework or .NET Standard target. If a key is ever added it never changes.

### Package identity: an unreserved prefix, and nuget.org's signature with provenance

The `Community.Zabbix` id prefix is not reserved on nuget.org. [ID prefix
reservation](https://learn.microsoft.com/nuget/nuget-org/id-prefix-reservation) is granted by nuget.org on request to an
owner it can identify, and this project has not asked for it; until it does, a package id that starts `Community.Zabbix`
says nothing about who published it, and the owner on nuget.org does.

The packages are not author-signed. nuget.org adds its [repository
signature](https://learn.microsoft.com/nuget/reference/signed-packages-reference) to every package it accepts, so a
consumer's [trust policy](https://learn.microsoft.com/nuget/consume-packages/installing-signed-packages) can require the
nuget.org repository and this project's owner (`trustedSigners`, a `repository` with `owners`). What an author signature
would add, a statement from the publisher that survives a copy to another feed, the release gives as a build-provenance
attestation instead: every package, SBOM, module zip and template of a release is attested by the workflow that built it
(`release.yml`, `actions/attest-build-provenance`), and `gh attestation verify <file> --repo <owner>/community-zabbix`
checks it. [Trusted Publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing) means no long-lived key
can publish in the project's name. *The trigger to revisit:* a code-signing certificate the project can hold, a consumer
that requires author signatures, or the prefix reservation, asked for before the first stable release if nuget.org grants it
to a project of this kind. `tools/Test-ZbxReleaseVersion.ps1` refuses a release whose decisions lack this section.

### Internals shared across the family are pinned, not tracked

Twelve `InternalsVisibleTo` pairs cross packages (`Zabbix.Abstractions` to `Zabbix.Api`, `Zabbix.Sdk`, `Zabbix.Wire`,
`Zabbix.Agent`, `Zabbix.Proxy`, `Zabbix.Agent.Storage.EntityFrameworkCore` and `Zabbix.Agent.DotNet`; `Zabbix.Api` to
`Zabbix.Sdk`; `Zabbix.Wire` to `Zabbix.Agent` and `Zabbix.Proxy`; `Zabbix.Agent` to `Zabbix.Proxy` and
`Zabbix.Agent.DotNet`), and 1.0 keeps them. An internal member seen through `InternalsVisibleTo` "can introduce breaking
changes" ([version and update
considerations](https://learn.microsoft.com/dotnet/csharp/whats-new/version-update-considerations#introducing-breaking-changes-in-your-libraries))
when the two assemblies can be mixed across versions. Here they can't: the `ZabbixExactFamilyVersions` target in
`Directory.Build.targets` writes every `ProjectReference` dependency as `[version]`, so NuGet resolves one release of the
whole family or fails, and the PowerShell modules ship the family they were built with. An internal change therefore only
ever meets the assemblies built with it, which is what the guidance protects. `InternalAPI.*.txt` files (RS0051 to RS0061)
would list every internal member of the granting assemblies for review, and are not added: the pin is the contract, and the
list would review what no consumer can see. *The trigger to revisit:* a package that must version apart from the family (a
consumer asking for `Community.Zabbix.Wire` without the matching `Community.Zabbix.Abstractions`); the pairs it reaches are
then made public API or shared source first, as the clock's exact form (`ZabbixClock`) would be. `Zabbix.Api` to
`Zabbix.Sdk` can't become shared source: the SDK's System.Text.Json context instantiates the converters the API's records
name, and a second copy is a second type of the same name (`CS0436`).

### Two target frameworks: the newest LTS and the newest STS

Every package builds for `net10.0` and `net11.0`, the newest LTS and the newest STS release of .NET, with one public API
and one source; a .NET 11 API is used under `#if NET11_0_OR_GREATER` only where it does the same work better, and the
record lists each. The targets follow .NET's support: a release builds for every .NET release in support on its day, a
new .NET's target joins in the next release, and a target leaves in the first release after its .NET's end of support,
a minor version, since no supported application loses its build; `tools/Test-ZbxReleaseVersion.ps1` holds the dates. The
modules, the samples and the help task build for the runtime of the oldest PowerShell in support
(`ZabbixModuleTargetFramework`), PowerShell 7.6's .NET 10, which PowerShell 7.7 loads too; both suites run on both
targets, the module suite hosting PowerShell 7.6 on one and 7.7 on the other. The language stays the lowest target's
default, C# 14. *Why, and the comparison of the two releases:* [ADR 0029](../adr/0029-target-frameworks.md).

### Dependency floors move for a reason

A package's dependency versions are the floor every consumer inherits. A package reference's version is its minimum,
with no maximum, and NuGet resolves the lowest applicable version because "the lowest will have the least compatibility
issues" ([Dependencies and .NET libraries](https://learn.microsoft.com/dotnet/standard/library-guidance/dependencies)).
When packages in one graph ask for the same dependency, NuGet takes the lowest version that satisfies every request, and
a project's own reference wins over the rest of the graph, with a downgrade warning (NU1605) when it is the lower one
([NuGet package dependency resolution](https://learn.microsoft.com/nuget/concepts/dependency-resolution)). A floor
above what the code needs therefore raises every consumer's graph, and turns a consumer's lower pin into a downgrade. So
a floor in the root `Directory.Packages.props` is the lowest release that restores with no advisory at the audit level
(`NuGetAudit`, every package, low), builds the solution with `-warnaserror` and passes both suites, or a higher one kept
for the reason measured below. It moves only for a fix the SDK needs (an advisory `NuGetAudit` reports included) or an
API the code starts to use, never only because a newer patch shipped.

The runtime's Microsoft.Extensions 10.0.x, ASP.NET Core's health checks, dotnet/extensions' 10.x (Resilience,
Telemetry, Compliance) and EF Core's 10.0.x move together: each dotnet/extensions release asks for the 10.0.x released
with it (10.0.0 asks for 10.0.0, 10.10.0 for 10.0.12). Their packages that only the tests and samples take move with
them, since a test package that asks for a later release than the test project's own reference is a downgrade (NU1605).

The PowerShell modules are the other side: they carry their dependencies' assemblies in their own folders, so they ship
the current release of each that loads in every PowerShell they support, from `src/Zabbix.PowerShell/Directory.Packages.props`, which the sibling modules and the
module suite import and which pins, by transitive pinning, what the modules take through the libraries. Servicing
releases "carry both security and non-security bug fixes", and only the latest is supported ([.NET releases, patches,
and support](https://learn.microsoft.com/dotnet/core/releases-and-support)); NuGet audit checks a graph only against the
advisories published so far ([Auditing package
dependencies](https://learn.microsoft.com/nuget/concepts/auditing-packages)). A floor with no known advisory is the
lowest release that works, not the one to ship. The modules are built for .NET 10, so of the packages released with .NET
they carry the newest release of the .NET 10 line, as PowerShell 7.6 itself does (the runtime's Microsoft.Extensions
10.0.x, and dotnet/extensions' newest release, whose `net10.0` build asks for exactly that 10.0.x), and a release whose
`net10.0` build binds a .NET 11 framework assembly can't be carried: OpenTelemetry 1.21.0's asks for
System.Diagnostics.DiagnosticSource 11.0.0.0, which PowerShell 7.6 can't load beside its own 10.0.0.0, so the modules carry
1.20.0 ([ADR 0029](../adr/0029-target-frameworks.md)). `ModuleDependencyVersionTests` holds each module folder to the
modules' versions and each of those to at least the floor.

| Packages | Floor | One release lower |
| --- | --- | --- |
| The runtime's Microsoft.Extensions 10.0.x, Microsoft.Extensions.Diagnostics.HealthChecks, Microsoft.EntityFrameworkCore.Relational, and dotnet/extensions' Microsoft.Extensions 10.x | 10.0.0 | The family's last 9.x releases (9.0.23, 9.10.0): `Zabbix.Sdk` and `Zabbix.Wire` don't build, IL2026 and IL3050 at their calls to `OptionsBuilderConfigurationExtensions.Bind` and `BindConfiguration` (`ZabbixClientBuilderExtensions.cs` and three more files) |
| Polly.Core, Polly.Extensions | 8.4.2 | 8.4.1 has no suite to run on: Microsoft.Extensions.Resilience 10.0.0, which `Zabbix.Sdk` takes, asks for 8.4.2, and both test projects resolve 8.4.2 ([ADR 0014](../adr/0014-connection-resilience.md), section 9) |
| BouncyCastle.Cryptography | 2.3.1 | 2.3.1 restores, builds and passes both suites: the modules carry their own release (2.7.0), so the module suite's refusal test no longer needs an older one loaded first. 2.3.0 and older: GHSA-8xfc-gm6g-vgpv, GHSA-m44j-cfrm-g8qc, GHSA-v435-xc8x-wvr9 (NU1902) |
| Microsoft.Diagnostics.Tracing.TraceEvent | 4.0.0 | 3.2.8: `Zabbix.Tests` doesn't build (CS0246, `DiagnosticsClientConnector` in `DotNetAttachTests`), since 3.x brings Microsoft.Diagnostics.NETCore.Client 0.2.510501, which lacks it |
| System.Management.Automation, Microsoft.PowerShell.Commands.Utility (the modules compile against them; pwsh supplies them, so they stay at the floor in the modules' file) | 7.6.8 | 7.6.7 brings System.Security.Cryptography.Pkcs 10.0.5: GHSA-846f-f764-76mx, GHSA-2fmv-rv2c-59x7 (NU1903, NU1902) |

The packages only the modules take have no floor, and their lowest release that builds was measured as a bound on the
modules' versions: OpenTelemetry 1.17.0 (1.16.0: `Zabbix.PowerShell` doesn't build, CS1061 on `AddEnvironmentVariables`
in `ZabbixModuleTelemetry`, since Microsoft.Extensions.Configuration.EnvironmentVariables comes with OpenTelemetry from
1.17.0; 1.15.2 and older have advisories, GHSA-g94r-2vxg-569j on OpenTelemetry.Api and on 1.15.2 also
GHSA-4625-4j76-fww9 and GHSA-mr8r-92fq-pj8p) and System.Threading.RateLimiting 10.0.0 (9.0.23 is assembly version
9.0.0.0, and the listener modules don't build, MSB3277, since `Zabbix.Proxy` is compiled against the ASP.NET Core shared
framework's 10.0.0.0).

What the suites run is not always the floor. Both test hosts run on the ASP.NET Core shared framework, which
`Zabbix.Proxy` takes, and it supplies the runtime's Microsoft.Extensions assemblies whatever the floor: the build holds
those floors, and the module suite passed with the modules carrying them, process-hosted tests included, before the
modules took versions of their own. The floors run in the package smoke instead (`tools/Test-ZbxPackages.ps1`): from the
packed packages it builds a console application that takes `Community.Zabbix.Sdk` and `Community.Zabbix.Testing`, and a
worker service that takes `Community.Zabbix.Agent` with the generic host at 10.0.0, each on .NET's shared framework
alone. It refuses a graph in which a package another package asks for isn't at the version asked for, and runs both
applications on each target: on `net10.0` every Microsoft.Extensions assembly is the package at its floor, and on
`net11.0` the nine libraries .NET 11 carries come from the runtime and the rest from their packages at the floors. `Zabbix.Tests` waits on `FakeLogCollector.GetLogsAsync`, which
Microsoft.Extensions.Diagnostics.Testing has without `[Experimental]` from 10.4.0, so it takes that release through
`VersionOverride`, with the three packages it asks for that the project also references (Telemetry.Abstractions 10.4.0,
DependencyInjection and Options 10.0.4). Its PostgreSQL provider, Npgsql's 10.0.3, asks for EF Core 10.0.4. So that
suite runs EF Core, Telemetry.Abstractions and Compliance.Abstractions above their floors, and a run with Npgsql's
provider at 10.0.0 passed it on EF Core 10.0.0, the SQLite store's tests included. Its `net11.0` run takes the providers'
11.0 releases, since EF Core 11 ships `net11.0` only and an application on .NET 11 that takes it anywhere binds the store's
`net11.0` build to it: there the store's tests run on EF Core 11.0.1, with the Microsoft.Extensions 11.0.1 implementations
and SQLitePCLRaw 3.0.5 it asks for, while the store's floor stays EF Core 10.0.0 on both targets. EF Core's SQLite provider at its
floor brings SQLitePCLRaw 2.1.11 (GHSA-2m69-gcr7-jv3q), which `Zabbix.Tests` lifts (below). The module suite runs the
modules' versions and hosts in-process, on `net10.0`, the PowerShell they compile against, 7.6.8 (a pinned
System.Management.Automation can't sit below the one the SDK asks for, NU1109), and on `net11.0` PowerShell 7.7.0, the first
release on .NET 11; its process-hosted tests run the installed pwsh. On `net11.0` the nine Microsoft.Extensions libraries
.NET 11 carries in its shared framework come from the runtime whatever the floor, and the packages' `net11.0` dependency
groups leave them out; the package smoke's applications run that graph at the floors.

Not floors: the modules' versions, the ASP.NET Core runtime packs the listener modules carry among them
(`ZabbixAspNetCoreRuntimePackVersion`, a `PackageDownload`, which NuGet doesn't audit); the build-time packages (Roslyn,
MSBuild, the SBOM task, the generator's `System.Text.Json`); the test frameworks; and the samples' Windows packages,
which only the samples, as applications, take.

### Transitive packages are locked, not pinned

`CentralPackageTransitivePinningEnabled` stays off for the libraries. Pinning a transitive package to its central
version makes NuGet write it into the nuspec as a direct dependency at that version (Learn, "Central Package
Management", transitive pinning), so `Zabbix.Wire` would declare `Microsoft.Extensions.Options` 10.0.0 where it inherits
whatever `Microsoft.Extensions.Telemetry.Abstractions` asks for: every package would gain dependencies it does not use
and raise floors the policy above keeps low. The reproducibility pinning would buy is already there: every project
restores into a committed `packages.lock.json`, CI restores in locked mode, and NuGet audit covers the transitive graph.
A transitive package with an advisory is lifted by a direct `PackageReference` in the one project that needs it, with
its reason, as `Zabbix.Tests` lifts SQLitePCLRaw. Each package's SPDX SBOM (`Microsoft.Sbom.Targets`, packed with
`ZabbixSbom=true`) lists the resolved graph. The modules' file turns pinning on: the modules are not packed, so no
nuspec gains a dependency, and it is how their folders carry the current release of what they take through the
libraries.

### PowerShell: only the OTLP export loads in a context of the module's own

The modules apply Learn's pattern for a module's dependencies ("Resolving PowerShell module assembly dependency
conflicts") where it can isolate one: the OTLP export is an assembly of its own (`Community.Zabbix.PowerShell.Otlp`),
and it and the OpenTelemetry SDK load from the module folder's `dependencies/` in a context of the module's own, so
another module's OpenTelemetry, older or newer under the one assembly version every 1.x release has, never meets them.
Everything else stays in the default context: a script's type names resolve there only, the SDK's types are what scripts
name and the commands take, and a reference is bound by the context of the assembly that makes it, so what the SDK's
assemblies reference (Microsoft.Extensions, Polly, BouncyCastle) is bound there with them. On .NET 11 the nine
Microsoft.Extensions libraries in its shared framework are the runtime's own, which ends the conflict on them for
PowerShell 7.7. `ModuleShapeTests` holds the folder to what only the export references. *Why not more:*
[ADR 0028](../adr/0028-module-load-context.md).

### PowerShell: secrets are `SecureString`

Every parameter that carries a token, password, PSK or private key (`-ApiToken`, `-Password`, `-Passwd`, `-TlsPsk`,
`-SPPrivateKey`, …) is `SecureString`, decoded only at the point of use. A PSK identity, a URL and the name of a key file
(an SSH check's `-PrivateKey`) are not secrets and are `string`. A user name and a password a request carries as two
fields are also one `PSCredential` with `[Credential]` (`-Credential`, `-IpmiCredential`, `-BindCredential`,
`-HttpCredential`, beside the pair, which stays for a change of one of the two and for a user name with no password),
never bound by property name; given beside either half of its pair it is refused. `Connect-ZbxServer` refuses a URL
carrying user info. *Why:* a `SecureString` parameter makes passing a literal secret impossible to write, not just
discouraged, and a credential is how PowerShell takes a user name and its password (Learn, "Advisory Development
Guidelines", AD03): it prompts for what is missing and takes `Get-Credential`'s object.

### PowerShell: `New-` returns the entity; `Set-` is a sink

`New-` cmdlets read the created objects back in one `.get` and write the entity, so `$g = New-ZbxHostGroup …; $g.GroupId`
works. `Set-` writes nothing unless `-PassThru` is given, then reads the changed objects back in one `.get` (Learn,
"Support the PassThru Parameter"). The read-back selects by the entity's own top-level `*ids` option, falling back to
`filter.<idfield>` only when there is none, because `template.get` with `filter.templateid` answers `[]` for a real id.

### PowerShell: confirmation is the engine's

`New`/`Set` cmdlets are `ConfirmImpact.Medium`. `High` is where a change deletes objects or data (every generated
`Remove-`, `Remove-ZbxHttpTest`, `Clear-ZbxHistory`, `Unpublish-ZbxAgentHost`); the link and tag removals
(`Remove-ZbxHostGroupMember`, `Remove-ZbxHostTemplate`, `Remove-ZbxTag`) and `Import-ZbxConfiguration` are `Medium`. All
confirm through plain `ShouldProcess`. A second `ShouldContinue` survives only on hand-written commands that fan out to
many objects, and on an import whose rules delete what the document does not name (`deleteMissing`), which asks it at any
`$ConfirmPreference`. Including an export's or a diff's plaintext secrets is not a third question: they're redacted,
with a warning, unless `-Unredacted` includes them. Every command that confirms has a `-Force`, which skips the prompt
but never `-WhatIf` or an explicit `-Confirm`; `$ConfirmPreference` is never rewritten. A host that cannot prompt gets one terminating error. *Why:* the engine already owns confirmation, and a
second layer fails a non-interactive host. Learn keeps `High`, which asks at the default `$ConfirmPreference`, for a
highly disruptive change ("Requesting Confirmation from Cmdlets"): a deleted object or its history is gone, while a
membership, a template link or a tag is put back by the `Add-` that pairs with its removal.

### PowerShell: one reference currency, no static state

`ZabbixReference<TEntity>` accepts an id, a name or a piped entity, and binds by property name too. Every piece of session
state lives on the per-runspace `ZabbixContext` (`ConditionalWeakTable<Runspace, ZabbixContext>`), never a static, so two
runspaces never share a client.

### PowerShell: a `Set-` or `Remove-` is told which objects as `Get-` is

A `Set-` or `Remove-`, and every hand-written command that acts on the objects it is given (`Disable-ZbxHost`,
`Unblock-ZbxUser`, `Set-ZbxHttpTest`, …: `ZabbixTargetCmdlet<TEntity>`), takes its objects by `-Name` (position 0; exact, as
Zabbix stores the name, one object per name), by `-Id` (`ulong[]`, `Get-`'s type) or from the pipeline, each its own parameter
set, `Pipeline` the default; the pipeline goes through a hidden `-InputObject` in every set that routes objects, ids and
names through `ZabbixReference<T>.TryFrom`. One of the three: a pipeline beside `-Name` or `-Id` is one terminating
error, and so is a command given none. `-Name` refuses a number or an object at binding, on `Get-` too. A `Set-`'s own
name field is `-NewName`, named only. Where no name identifies the object (a host interface, a frontend module, a
problem), `-Id` takes position 0 and there is no `-Name`. A relationship command, whose noun is not the object it is
given, names that object for what it is (`Add-ZbxHostGroupMember -Member`, `Add-ZbxHostTemplate -Host`, `Add-ZbxTag
-Host`, by value, `Add-LocalGroupMember -Member`'s shape) and takes nothing by property name. A piped object that selects
nothing is refused as the binder refuses an object no parameter takes (`InputObjectNotBound`, one non-terminating error
each), on `Get-` as on `Set-` and `Remove-`: a `$null`, an id of 0 (Zabbix's id for none, a host's `ProxyId` when the
server monitors it), or a record whose ids are all 0 and that binds no reference filter of its own. A record that binds
nothing is read by its `Name` only when it is not a Zabbix record (an `Import-Csv` row), since a Zabbix record's `Name` is
its own object's. An `-Id` of zeros alone reads nothing, and each record's bound parameters are its own
(`ZabbixPipedRecord.Forget`). *Why:* Learn's "Support Parameter Sets" asks for every representation of the
target, one parameter per set taking the pipeline by value, and standard names (`-Name` the resource's name, `-Id` its
identifier, one type each on every command); the any-spelling `-InputObject` with an `-Id` alias that took names, a
second positional argument that renamed, and `-Name` that selected on `Get-` and renamed on `Set-` were each a way to
change the wrong object (`… | Set-ZbxHostGroup -Name x` renamed every piped group). A `Get-` that read a piped object
selecting nothing as every object fed every object to the next command (`Get-ZbxHost web-01 | Get-ZbxProxy` read every
proxy for a host the server monitors, for a `Remove-ZbxProxy -Force` after it to delete), and the engine leaves in
`BoundParameters` a key an earlier record bound, so a row that bound nothing read as if it had. The pipeline parameter is
not typed as the object: PowerShell would make a read record of any row, and a row's columns could no longer be told from
a record's own fields (`ZabbixPipedRecord`).

### PowerShell: a name is matched as Zabbix stores it

One rule for a name, everywhere: exact, as Zabbix stores it. A `Get-`'s `-Name` without a wildcard, a reference given by
name (`-Group`, `-Proxy`, a piped name), a `Set-` or `Remove-`'s `-Name`, `Wait-ZbxHost` and the SDK's tree all select it
with the API's `filter`, and a name the module compares itself (resolving several at once, narrowing a reply) is compared
ordinally. A pattern with `*` or `?` is Zabbix's `search`, which ignores case, and so does tab completion, which offers
names as the user types them. *Why:* the SDK's tree selects a name with `filter`, the database's own comparison, which
is case-sensitive on the collations Zabbix supports; the module searched instead, ignoring case, so one name found an
object through one door and nothing through the other (`Wait-ZbxHost 'ZABBIX SERVER'` against `Get-ZbxHost`).

### PowerShell: binding through PowerShell's own seams

Input binds through one `PSTypeConverter` registered per record by a generated `types.ps1xml`, on the SDK's own
System.Text.Json contract; unmodelled output fields surface through one `PSPropertyAdapter`; a generated `New-`/`Set-` takes every field parameter by
property name (secrets aside), so a CSV row or a `[pscustomobject]` creates or changes one object per row, and unbinds what
a piped Zabbix record bound that is not its own (`ZabbixPipedRecord`: its own object's references and its own id stay, so
`Get-ZbxHost | New-ZbxItem` takes the host's id and never its description); `-Filter` is the typed
parameters record, not a scriptblock language. [PowerShell binding](powershell-binding.md) has the survey and the
measurements. `-AdditionalProperty` is the last word over named parameters, and two of its keys that resolve to one wire field
with different values are refused. A field the API requires unconditionally is `Mandatory` in a generated `New-`'s default
set (`Fields`), so PowerShell asks for it; `-AdditionalProperty` is its own set, mandatory there, in which every field is
optional and the command checks the requirement after the merge, naming the missing field, so the
`-AdditionalProperty`-only idiom works. An id field of an object a name identifies on the whole server is a reference to
that one object (`-Proxy`, `-Role`), its id's name the alias a piped record binds (`-ProxyId`); ids of objects whose names
repeat across hosts and a builder's ids stay ids. A `New-`'s owner is `-Host` or `-Template`, each a name, an id or the
object, as `New-ZbxHttpTest -Host` is (`-HostId` and `-TemplateId` their aliases).

### PowerShell: help is user text built from source

MAML help and one reference page per command are generated at build time from the cmdlets' XML doc comments
(`Zabbix.PowerShell.HelpGen`), with one syntax entry per parameter set; a parameter hidden in every set (`DontShow`) is
documented nowhere. Maintainers' notes live in `<remarks>`. A
hand-written command's examples, and optionally its synopsis and description, are a help script under
`src/Zabbix.PowerShell*/Examples/`, PowerShell's own comment-based help block plus `#region` examples, which a tool runs
against a live server. A generated command's synopsis, description and examples are composed by the generator from the
API object's help words in `schema/overlay.json` (`objects.<object>.help`) and written as its doc comment, so they are
data reviewed once per object, never a template filled from the parameter list. *Why not PlatyPS:* it reads `Get-Help`
from the built module, which has no help yet, so it never sees a doc comment. *Why not synthesize examples from the
syntax:* a parameter list knows neither the object's domain nor what the server requires, so its examples
carry placeholders (`'<name>'`, `value1`); a command with no example from either seam fails the build instead.

### PowerShell: console views without a TUI framework

`Show-ZbxWatch` renders with `PSStyle` (plain ANSI); there is no console graph or dashboard view, because the frontend draws them (ADR 0006). *Why:* Terminal.Gui's
current release is `net10.0`-only with many transitive `Microsoft.Extensions.*` and parser dependencies, which would
collide with the host's assemblies in a PowerShell session, for a view that needs a scrolling table, not windows.

### Zabbix's trademark and licences

The project uses Zabbix's name, reads Zabbix's AGPL-3.0 sources and describes an API that Zabbix documents under a
proprietary licence. Each of the three is governed by a different text, and the project follows each as written. This is
the project's reading of those texts, not legal advice.

**What Zabbix's trademark policy allows without a licence** (<https://www.zabbix.com/trademark>, version 1.1):

- an open-source package that exists to support the use of Zabbix (the policy's own example is an open-source plugin
  "... for Zabbix"), as long as nothing suggests an official link to Zabbix;
- "nominative fair use": text that names Zabbix to say what it talks about, and "zabbix" inside source-code identifiers
  (namespaces, type names, cmdlet nouns);
- the unaltered logo, standalone, for non-commercial use with no implied official link.

**What needs a licence:** a use that suggests an official link or endorsement; "Zabbix" combined with one of the
policy's listed words ("agent", "proxy", "server", "services", "solution", "support", "development", and others) in a
name; "Zabbix" shortened or made into an acronym; "Zabbix" in a domain name; the logo altered, inside another logo, or
on product packaging (a package icon is packaging); and any case where the policy's reading is in doubt. Requests go
through <https://www.zabbix.com/forms/legal_request>.

**How the project complies:**

- *The notice.* The policy asks every use of the mark to carry its sentence. Every artefact that ships or is shown to
  users carries "This project is not affiliated with, endorsed by or sponsored by Zabbix LLC. Zabbix is a registered trademark of Zabbix LLC." word for word: each package's README and description (one source, `ZabbixTrademarkNotice` in
  `Directory.Build.props`), each module manifest's description, `about_Community.Zabbix`, the README, CONTRIBUTING, SECURITY,
  THIRD-PARTY-NOTICES and the documentation site's footer. `DesignConformanceTrademarkTests` fails an artefact that
  lacks it or a tracked document that words either sentence differently. The policy names Zabbix LLC; the US
  registrations name Zabbix SIA, the Latvian parent. The notice uses the policy's own sentence; which entity it should
  name is the open question below.
- *The wording.* Nothing calls the project official, certified, approved or endorsed. The repository description and the
  documentation site call it unofficial.
- *The logo.* The README shows the Zabbix logo unaltered and standalone, 200 pixels wide (the policy's floor is 70),
  beside "works with Zabbix 7.0, 7.4 and 8.0" and above the notice, which the policy allows for non-commercial use with
  no implied official link (`assets/third-party/README.md` records its source). It is never a package or module icon:
  the package icon is the project's own, not the logo.
- *The sources* (AGPL-3.0 from 7.0). Reading them at development time is unrestricted, and the project ships none of
  them: `tools/fetch-zabbix-sources.sh` fetches the pinned commits into an ignored folder. What reaches the repository
  and the packages is facts (names, types, required flags, lengths, defaults, enumeration values, versions, wire
  formats), each with the file and line it was read from. A `_source` note, a source comment or a field sentence
  cites a Zabbix file and line and says what the code does in the project's own words. It never pastes PHP or C code,
  a comment or a message (CONTRIBUTING, "Design standard").
- *The documentation* (proprietary, all rights reserved; reuse "in whole or in part" needs Zabbix's written consent).
  The XML documentation, the PowerShell help and the reference pages are written in the project's own words; facts
  are taken from the sources and the public API reference, and no documentation text is reproduced.
- *The credits.* [THIRD-PARTY-NOTICES.md](../../THIRD-PARTY-NOTICES.md) credits the Zabbix sources and reproduces the
  licences of the components the modules redistribute (BouncyCastle and the Microsoft libraries under MIT, OpenTelemetry
  under Apache-2.0, Polly under BSD-3-Clause). It also credits dotnet/diagnostics and TraceEvent (MIT), which
  `Community.Zabbix.Agent.DotNet` references, and whose protocol document and event parsing its own code follows. Every
  package and every module folder carries it.

**The names, the identifiers and the icon:**

- *Names.* The package ids and the module names lead with `Community.`: the packages `Community.Zabbix.Abstractions`,
  `Community.Zabbix.Api`, `Community.Zabbix.Sdk`, `Community.Zabbix.Wire`, `Community.Zabbix.Agent`,
  `Community.Zabbix.Proxy`, `Community.Zabbix.Agent.Storage.EntityFrameworkCore`, `Community.Zabbix.Agent.Plugins` and
  `Community.Zabbix.Agent.DotNet` ([ADR 0002](../adr/0002-package-ids.md), amendment), the modules `Community.Zabbix`, `Community.Zabbix.Agent` and
  `Community.Zabbix.Proxy` ([ADR 0003](../adr/0003-powershell-module-split.md), amendment). `Community` means community
  software for Zabbix, in the sense of Ansible's `community.zabbix` collection: free, nothing for sale, one maintainer, no
  company behind it (a description of the project, not of its users: the MPL-2.0 allows commercial use). It is not a product or company name, and the `Community.` prefix is not reserved on NuGet (other
  owners publish under it); the project accepts that. No request goes to Zabbix: the names stay inside what the policy
  allows without a licence.
- *Type names keep `Zabbix`.* The `Zabbix`-prefixed type names (`ZabbixClient`, `ZabbixHost`) and the `Zbx` cmdlet
  noun prefix (`Get-ZbxHost`) stay: the policy names identifiers of the `Get-ZabbixHost` kind as nominative fair use, and
  `Zbx` is the short noun prefix shell users already know (vocabulary above). Everything a user installs, loads or
  imports carries the full word after `Community.`: the package and module names, each assembly, named after its package
  (`Community.Zabbix.Sdk.dll`, the modules' `Community.Zabbix.PowerShell.dll`), the root namespace
  (`using Community.Zabbix;`) and the telemetry names (`Community.Zabbix.*`; [ADR 0002](../adr/0002-package-ids.md),
  amendments).
- *The icon.* Every package carries the project's own picture, a white "C" ring with a green node on navy
  (`assets/icon.png`; [ADR 0004](../adr/0004-conventions.md), amendment). It has no "Z" and does not use Zabbix's
  colours. The Zabbix logo appears only in the README, unaltered and standalone ("The logo" above).

**The documentation, and one open question:**

- *The documentation stays independent.* Every field sentence states the facts in the project's own words; no
  consent is sought. `tools/check-doc-wording.py`, a step of the weekly `schema-drift` workflow, compares every
  `summary` in `schema/overlay.json` with the API reference of each supported version (object, `get` and commentary
  pages, fetched into a cache outside the repository; Zabbix's text is never committed). It fails on any sentence or
  clause of six words or more that equals the documentation's wording or comes within a difflib ratio of 0.85 of it.
  It allows short factual statements of five words or fewer ("ID of the host."), which can be put only a few ways,
  and the units `tools/doc-wording-allow.txt` lists with a reason (the list is empty).
- *The entity (open).* Which entity the notice names (Zabbix LLC, as the policy says, or Zabbix SIA, as the registrations say).

## Rejected shapes

Shapes that do not fit this SDK, each with the reason and what is used instead, so they are not proposed again.

| Shape rejected | Why | Instead |
| --- | --- | --- |
| an own logger façade (`IZabbixLogger` with console, null and ring-buffer implementations) | a third-party façade in a library; strings, not structure; no event ids | `ILogger<T>` + `[LoggerMessage]` per layer; one `ILoggerProvider` in the module |
| sync twins on every service; `Dispose()` doing a network logout | a second body per verb; a blocking dispose | async only; one bridge in the cmdlet base; `LogOffAsync` ends a login session in view, `DisposeAsync` ends it as a best effort, `Dispose` leaves it to expire |
| a hand-composed `HttpClient` with own retry and auth handlers | `Microsoft.Extensions.Http.Resilience` answers this exact chain | `AddHttpClient` + `SetHandlerLifetime(Infinite)` + `AddStandardResilienceHandler` |
| configuration mutated by a builder's `With*` and validated at `Build()`; positional DI overloads | configuration a file binds belongs to the options pattern: a builder's state is not bindable, reloadable or named ([options pattern](https://learn.microsoft.com/dotnet/core/extensions/options)) | one options graph, `[OptionsValidator]`, `ValidateOnStart`, named options. A builder whose product is an **object** stays a Microsoft shape: `ChatClientBuilder.Use(...).Build()`, `HostApplicationBuilder.Build()`, and the DI registration builder's `WithName`/`WithCredential` in `Microsoft.Extensions.Azure` ([`ChatClientBuilder`](https://learn.microsoft.com/dotnet/api/microsoft.extensions.ai.chatclientbuilder), [`WithName`](https://learn.microsoft.com/dotnet/api/microsoft.extensions.azure.azureclientbuilderextensions.withname)); a store is built by its constructor from the policy record and the services |
| mutable model classes with public `List<>`/`Dictionary<>` properties and an active-record back-reference | a mutation surface on a read model | records, `IReadOnlyList<T>`, no back-reference |
| an `I*Service` interface per API object | the contract is authored by Zabbix; an interface duplicates it | the Azure shape: one generated client per API object whose service methods are virtual ("DO make all service methods virtual", `dotnet-mocking-virtual-method`, [Azure SDK .NET guidelines](https://azure.github.io/azure-sdk/dotnet_introduction.html)). The root `ZabbixClient`, the tree's nodes and every generated client have protected parameterless constructors and virtual members, a shorter overload calling through to the longest, which is virtual ("DO make only the longest overload virtual", [member overloading](https://learn.microsoft.com/dotnet/standard/design-guidelines/member-overloading)); a read record's `init` members are its model factory (`dotnet-mocking-factory-builder`) |
| CRTP builders with one-line setters, `Build()` returning a builder, sync-over-async inside | `record` + `init` + `with` are the builder; `Build` is terminal | request records whose `required` members the constructor takes and whose other members a lambda sets ([ADR 0013](../adr/0013-builders-verbs-and-typed-values.md), section 4) |
| reflective string-to-number and string-to-enum converters | System.Text.Json's number handling covers numbers; reflection is not AOT-safe | the source-generated context; one generic enum converter |
| process-global static id generator, static `Meter`/`ActivitySource`, a reflection cache under `lock` | static state is wrong in a DI-aware library | per-client counter with an echo check; `IMeterFactory` |
| error classification by English substring in each caller | loose and repeated | one classification from the code and the `data` prefix |
| six copies of connect → TLS → write → read, six failover loops, several PEM loaders and accept loops | one transport written six times | one framed-TCP transport on `System.IO.Pipelines`; façades over it |
| `while (!ct) { … await Task.Delay }` with wall-clock scheduling and backoff inside the tick | untestable time; a retry inside a scheduled tick | `PeriodicTimer` over `TimeProvider`; fail the tick, count it, keep the cadence |
| a connection limiter on `SemaphoreSlim`, unlimited by default | PSK handshakes each pin a thread | `ConcurrencyLimiter` + leases |
| `event EventHandler<>` hooks and settable `Func<…>` properties on agents and proxies | not a callback list, not events | the component *is* the stream; faults are completion; counts are the meter |
| hand-trimmed `ConcurrentQueue`s, `List<T>` + `lock` buffers, `InMemory`/`File`/`Sqlite` stores with own locks; Dataflow storage blocks | hand-rolled bounded queues; three durabilities for one concept | one `ZabbixStore<T>`; `ZabbixEntityFrameworkStore<T>` for durability |
| TLS modes as `string` on many option types | a fixed vocabulary is an enum | `ZabbixTlsConnectMode`, `ZabbixTlsAcceptModes` |
| a process-wide static PowerShell session, watcher registry and graph host | two runspaces share one client | a per-runspace context |
| cancellable runs as `Task.Run(sync)` + `Wait(token)` over a path passing `CancellationToken.None` | Ctrl+C abandons an in-flight write | the async API with the stop token |
| `[ValidatePattern('^\d+$')]` on every id and `-GroupIds`/`-HostGroups` twins merged by hand | a parsed value is its own type | `ulong : IParsable<ulong>`; `ZabbixReference<T>` |
| hand-written hashtable coercion in the module | a second copy of the wire contract, which drifts from it at every nesting level | `ZabbixRecordConverter` over the SDK's contract |
| builder commands (`New-ZbxActionCondition` and the others generated from the overlay's `cmdlets.builders`) writing typed records instead of hashtables | a hashtable keyed by the wire names goes as it is into an `Invoke-ZbxApi` body and binds onto any record of the same shape through `ZabbixRecordConverter`; a typed record would need a conversion for each and lose the raw call | builders keep writing wire-keyed hashtables; the typed record is what the converter makes of one where a parameter is typed |
| JSON manifests restating the parameter types; three generators, none at build time | every list rots | one Roslyn generator over the API description |
| proxy config deltas replacing the snapshot | a delta erases every host it does not name | merge by id, `del_hostids`, a frozen snapshot per revision |
| `InvariantGlobalization=true` on a library | an application runtime switch; on a library it silences the culture analyzers | not set; culture rules at error |

## Measured facts

Re-measure a fact when .NET or Zabbix changes.

### Platform

| Fact | Consequence |
| --- | --- |
| .NET 10 has no TLS-PSK API (PSK appears only in `TlsCipherSuite` names) | BouncyCastle for PSK |
| on Linux, `X500DistinguishedName.Name` and `EnumerateRelativeDistinguishedNames(true)` are in OpenSSL's order and `Format(false)` in DER order; none equals upstream's `XN_FLAG_RFC2253` string | `ZabbixCertificateName` |
| BouncyCastle's blocking `TlsClientProtocol` reads synchronously; a token cannot abort a blocked read | the PSK client drives BouncyCastle's non-blocking mode over the socket (`ZabbixPskClientStream`), so the token cancels the read |
| BouncyCastle fails a retried hello carrying an external PSK; Zabbix servers allow only P-256 | the PSK client offers P-256 only |
| OpenSSL has no ECDHE-PSK GCM suite; upstream's TLS 1.2 string expands to CBC, GCM (plain PSK) and CCM suites | six TLS 1.2 suites offered |
| the shared framework has no `Stream` over an `IBufferWriter<byte>` | `BufferWriterStream` stays |
| `System.Version` rejects `"+7.-4.1"` and `"8.0.0rc1"` | the internal `ZabbixComponentVersion` parses upstream's form into a `System.Version` |
| `JsonNumberEnumConverter<T>` refuses `"3"` even with `AllowReadingFromString`; `JsonStringEnumConverter<T>` writes names | an owned enum converter |
| System.Text.Json ignores unmapped members silently | read records carry an `AdditionalFields` bag |
| standard resilience timeouts end at the response headers | `ZabbixResponseBufferingHandler` buffers the body inside the deadline |
| `ReadAllAsync` disposed with a pending `MoveNext` throws `NotSupportedException` | the send loop owns its enumerator |
| OpenTelemetry `AddMeter("X.*")`/`AddSource("X.*")` match nested names and nothing else | `ZabbixTelemetryNames.Subscription` |
| PowerShell: `LanguagePrimitives` fails on an `IReadOnlyList<T>` property; a `[pscustomobject]` does not convert to `Hashtable`; `ConvertTo-Json` is Newtonsoft and ignores `JsonPropertyName`; a `<TypeAdapter>` resolves its type eagerly | see [PowerShell binding](powershell-binding.md) |

### Zabbix

| Fact | Consequence |
| --- | --- |
| API error text is always English (`initLocales('en_us')`, `ZBase.php`) | prefix classification is exact |
| a proxy's `history data` row whose id is at or below the session's last id is dropped, and the reply is still `success`; the last id becomes the message's last row's id (`process_history_data_by_itemids`, `src/libs/zbxdbwrap/proxy.c` 7.0:1247, 1269, 1280-1293; 8.0:1304, 1326, 1337-1350) | a proxy session's ids rise whatever a data provider gives (`ZabbixProxyHistoryIds`); a page sent again before one is taken keeps its ids |
| a check-now task has no result in the proxy protocol; a remote command's result is `ZBX_TM_TASK_REMOTE_COMMAND_RESULT` (`src/zabbix_proxy/taskmanager/taskmanager_proxy.c` 7.0:64-89, 194) | `OnTask` may answer `null`, and a failed check-now is logged only |
| "No permissions for system access." is -32602; the other login failures are -32500 (`CUser.php`) | login texts matched under either code |
| enums sent as JSON numbers are accepted by 7.0 and 8.0 | the SDK writes numbers |
| boolean `filter` values: 8.0 rejects them; 7.0 rejects some fields and silently returns `[]` for others | never emit JSON `true` in a filter |
| `searchByAny` applies to `filter` as well as `search`; `search` takes a list of patterns per field | the query's OR structure |
| `searchWildcardsEnabled: true` makes `search` a pattern that must contain `*`; without one it matches only the exact value | `-Name` sets the flag only when the name contains `*` |
| `template.get` with `filter.templateid` answers `[]` for a real id; `templateids` selects it | selection by the top-level `*ids` option |
| `history.get` `time_from` is inclusive by second; `clock,ns` sort is accepted | a saturated second is read whole |
| 8.0 `history.get` truncates types 5/6 at 64 KiB unless `maxValueSize: null`; 7.x rejects the parameter (`CHistory.php`) | `MaxValueSize` is a `ZabbixOptional<int>`, gated by version: the generated field table refuses it before sending to 7.x, and the tree asks that table |
| 8.0 `trend.get` rejects `sortfield`/`filter`/`search`; `task.get` accepts only `taskids`/`output`/`preservekeys` | the generated parameters carry only what is accepted |
| `queue.get`/`status.get` take `type`/`limit` at the root; failures arrive in `info` (`trapper.c`) | `ZabbixWireClient` |
| a successful `active check heartbeat` gets no reply (`trapper.c`) | the heartbeat is a notification |
| 7.0 and 8.0 refuse config to a proxy of another major.minor; the refusal carries the server's version | the proxy adopts the announced version |
| 8.0 `item.create` defaults `trapper_hosts` to `{$TRAPPER.ALLOWED_HOSTS}`; `""` means deny-all on 8.0 and skip-the-check on 7.x | admission by version |
| a standby HA node resets every trapper connection; `hanode.get` reports the container's internal port | live tests target a node list, not a port; a failed exchange with the server carries the endpoint and the request in its `Data` |
| the Zabbix API has no machine-readable schema; `ACCESS_RULES` + `CApiServiceFactory` determine per-version availability | the model is extracted from the source |

## Documented divergences, to be closed

Each line is a place where the code differs from a document corrected to Microsoft's guidance. A change that closes
one deletes its line in the same commit, and follows the compatibility rules above.

| Divergence | The guidance | The change it needs |
| --- | --- | --- |
| the lab's images are pinned by digest and each pod names its `tools/zabbix-sources.lock` release (`SourceConformanceTests`), but nothing asks the running server for its version | "the model's provenance is a file in the repository" ([ADR 0006](../adr/0006-protocol-split.md), section 6); a test that claims a version should observe it ([integration tests](https://learn.microsoft.com/dotnet/core/testing/#integration-tests)) | `lab.sh status` or the first live test compares `apiinfo.version` and the server's reported build with the lock line for its pod |
| the property tests (`PropertyTests`, CsCheck) cover the item key, the frame reader, the server-active list, the update interval, the clock, the record converter and the PSK; the allowed-peer list, `ZabbixProxyConfiguration.Merge` against an oracle, the item-key redactor and the node and component-version formats have examples only, and no parser is fuzzed coverage-guided | "write tests that cover the input space, not one example" ([unit testing best practices](https://learn.microsoft.com/dotnet/core/testing/unit-testing-best-practices)); property-based tests ([CsCheck](https://github.com/AnthonyLloyd/CsCheck)) and coverage-guided fuzzing ([SharpFuzz](https://github.com/Metalnem/sharpfuzz)) | a CsCheck property each for `ZabbixAllowedPeers` (`Parse(x.ToString())` equals `x`, `Contains` agrees with `IPNetwork.Contains`), `ZabbixProxyConfiguration.Merge` (a full snapshot then a delta equals the delta applied by id), the redactor (the name kept, no parameter character leaks) and the node and version formats (format then parse is identity; the span and UTF-8 formatters agree); a nightly SharpFuzz job over `ZabbixHeader.TryRead`, `ZabbixRedirect.TryParse`, the trapper row reader, the connector NDJSON reader, `ZabbixItemKey.TryParse` and `ZabbixAllowedPeers.TryParse`, seeded from the live captures |
| no mutation score: Stryker.NET cannot analyse the solution, because its Microsoft.Testing.Platform runner is a preview that misreports, its VSTest runner finds no MTP tests (stryker-net issue 3094), and `Zabbix.Tests` reaches `Zabbix.Abstractions` only transitively | test strength is measured, not assumed: a surviving mutant is an untested decision ([Stryker.NET](https://stryker-mutator.io/docs/stryker-net/introduction/); [unit testing best practices](https://learn.microsoft.com/dotnet/core/testing/unit-testing-best-practices)) | a mutation job on `Zabbix.Abstractions`, `Zabbix.Wire` and `Zabbix.Agent` once Stryker's MTP runner is stable, with a direct `ProjectReference` from the test project to each mutated library; the score and the survivors in decision code are recorded here |
| the fakes (`FakeZabbixServer`, `MockTrapper`, `ScriptedApi`, the PowerShell `FakeZabbix`) are shaped by reading the Zabbix source, but nothing compares their replies with a real server's, and the SDK's listeners are never driven by upstream `zabbix_sender`, `zabbix_get` or agent2 | a test double stands in for the real dependency only as far as it is checked against it ([integration tests](https://learn.microsoft.com/dotnet/core/testing/#integration-tests)) | the live job records request and reply frames per version under `tests/Zabbix.Tests/Fixtures/<version>/`, a unit test replays them against each fake (JSON-equal modulo clocks) and the nightly run fails on drift; the lab adds the agent2 image with `zabbix_sender` and `zabbix_get`, and a live class drives the trapper, passive agent and active proxy with them in unencrypted, PSK and certificate modes |
| no performance regression test: the store and send figures in "A store is a channel, not a Dataflow block" are a single measurement, and the only bounds are wall-clock smoke checks in `AdversarialPipelineTests` | measure with BenchmarkDotNet and compare against a baseline ([BenchmarkDotNet](https://benchmarkdotnet.org/articles/overview.html); the .NET team's [ResultsComparer](https://github.com/dotnet/performance/tree/main/src/tools/ResultsComparer)) | a `tests/Zabbix.Benchmarks` project with `[MemoryDiagnoser]` over frame encode and decode, the sender frame, the JSON-RPC envelope, the store write, lease and acknowledge, and `ZabbixRecordConverter`; a weekly job keeps the JSON results and fails on a time regression over 10 % or any new allocation against the last main baseline |
| 31 `Adversarial*.cs` files in `tests/Zabbix.Tests` are grouped by kind of test rather than by subject, so one subject spans two or three files, and the default `Zabbix.Tests` floor counts the PostgreSQL store tests, so a fresh clone without PostgreSQL fails its floor | name and arrange tests by the unit of work ([unit testing best practices](https://learn.microsoft.com/dotnet/core/testing/unit-testing-best-practices)); "Tests touch nothing external by default" (this document) | fold each `Adversarial*` file into its subject's test class (a `<Subject>Tests.Adversarial.cs` partial where it is long); move the PostgreSQL tests into a `Zabbix.Tests.Postgres` project or behind an xunit trait the default run excludes, with a floor of its own |
| `Connect-ZbxServer` without `-Credential` or `-ApiToken` binds the `Anonymous` set, so `Connect-ZbxServer https://zbx` connects without asking for a credential and only the first authenticated call fails (`Not authorized`) | a cmdlet that needs credentials takes them through a `Credential` parameter that PowerShell prompts for when it is mandatory ([advisory development guidelines](https://learn.microsoft.com/powershell/scripting/developer/cmdlet/advisory-development-guidelines#handle-credentials-through-windows-powershell-ad03), AD03); `Invoke-RestMethod` connects unauthenticated by default | choose the default set: keep `Anonymous` (the methods Zabbix answers without a session, `apiinfo.version`, stay one parameter away) and say so in the help's first example, or make `Credential` the default set with a mandatory `-Credential` so a bare `Connect-ZbxServer -Uri` prompts, with `-Anonymous` as the explicit switch of the anonymous set |
| bit-set fields stay `int`: a maintenance period's `dayofweek` and `month` (`-DayOfWeek`, `-Month`), a user's `tokens_status`, and the widget and map fields the frontend validates as a bit range (`-Weekdays`, `-ItemValueType`, `-MarkElements`, `-ViewType`); Zabbix names no define per bit for most of them (the frontend checks a range such as 1 to 127), so no rule over the source yields a `[Flags]` family | "DO use an enum with `[Flags]` for a set of values that can be combined" ([enum design](https://learn.microsoft.com/dotnet/standard/design-guidelines/enum)); "use strongly-typed .NET types" for parameters ([strongly encouraged development guidelines](https://learn.microsoft.com/powershell/scripting/developer/cmdlet/strongly-encouraged-development-guidelines), SD03) | a hand-named `[Flags]` family in `schema/overlay.json` `enums` for each bit set Zabbix documents (Monday 1 to Sunday 64; January 1 to December 2048; the value types 1 to 16), referenced through `fieldEnums` as `PREFIX#flags`, so the API records, the `Get-` output and the `New-`/`Set-` parameters (through `ZabbixFlagsAttribute`) take the names; a regeneration and a `Zabbix.Api` public-API change in one commit |
| every generated `Get-` takes both `-Limit` (the API's `limit`) and `-First` (the engine's paging, `SupportsPaging`), two knobs for one cap: `-First` becomes the server's limit plus what `-Skip` passes over unless `-Limit` is given | one concept, one parameter, and the standard name where PowerShell has one: `-First`/`-Skip` are the paging parameters the engine adds ([`SupportsPaging`](https://learn.microsoft.com/dotnet/api/system.management.automation.cmdletcommonmetadataattribute.supportspaging); [standard cmdlet parameter names](https://learn.microsoft.com/powershell/scripting/developer/cmdlet/standard-cmdlet-parameter-names-and-types)) | remove `-Limit` from the generated `Get-` and `Get-ZbxTrend` (the emitter, `ZabbixGetCmdlet.Limit`, `ZabbixParameterSets`, the help generator's reading of it, about_Community.Zabbix_Filters and the examples), keeping `-First` as the one knob; the API's `limit` stays reachable through `-Filter`/`-Parameters` for a raw request. A rename users notice, so it lands with its own CHANGELOG entry and help examples |
| `Get-ZbxHttpTest` is hand-written with a shape no generated `Get-` has: an optional single `-Name` string, a positional `-Id`, no `-Filter`, `-Search` or `-Select*` | one command family, one shape: the same parameters for the same concept ([strongly encouraged development guidelines](https://learn.microsoft.com/powershell/scripting/developer/cmdlet/strongly-encouraged-development-guidelines), SD01 and SD02 "use standard naming", "use consistent parameter types") | generate `Get-ZbxHttpTest` from `httptest.get` like every other `Get-` (`ZabbixGetCmdlet`), keeping the hand-written step expansion as a partial of the generated class, so it takes `-Name` patterns, `-Id`, `-Host` as a reference, `-Filter`, `-Search` and the selections |
| a proxy session's scriptblocks have no `Unregister-`: the data providers `Register-ZbxActiveProxyDataProvider` and `Register-ZbxPassiveProxyDataProvider` add are anonymous entries of a list, and the configuration, statistics and task handlers `Register-ZbxPassiveProxyConfigHandler`, `Register-ZbxPassiveProxyStatsProvider` and `Register-ZbxActiveProxyTaskHandler` set are one slot each that a later registration replaces, so a running session keeps a provider until it stops, where `Unregister-ZbxAgentHandler` takes an agent's handler off by its key | `Register` pairs with `Unregister` ([approved verbs](https://learn.microsoft.com/powershell/scripting/developer/cmdlet/approved-verbs-for-windows-powershell-commands#lifecycle-verbs)); `Register-ObjectEvent -SourceIdentifier` names the subscription `Unregister-Event` removes | a `-Name` on each proxy `Register-` command, kept with the scriptblock on the session (a handler slot keeps the name of the one it holds), and an `Unregister-` for each kind of session that removes a provider or a handler by that name, with `-WhatIf`, `-Confirm` and `-Force` |
| `Set-ZbxHost -Status` completes and accepts `Template`, which `host.update` refuses (a template is not a host status the API lets a request set) | a parameter takes only the values the operation accepts, so completion offers no value that fails ([strongly encouraged development guidelines](https://learn.microsoft.com/powershell/scripting/developer/cmdlet/strongly-encouraged-development-guidelines), SD03 "parameters that take a list of options") | the request's own enum family (`ZabbixHostStatusRequest`: `Monitored`, `Unmonitored`) on `ZabbixHostUpdateRequest.Status` and `ZabbixHostCreateRequest.Status`, from an overlay `fieldEnums` entry listing the two defines, or a `[ValidateSet]` the cmdlet emitter derives from a request-side member list; both change generated code in `Zabbix.Api` |
| `-Search` keys do not complete: `-Search` is a hashtable, and an argument completer does not reach the keys of a hashtable literal | a parameter that takes one of a known set of values offers them to completion ([argument completion](https://learn.microsoft.com/powershell/scripting/learn/shell/tab-completion)) | a typed `-Search` record per object (the `*GetSearch` records already generated), whose properties complete as a hashtable cast to it does, or a completer on the hashtable's keys once PowerShell offers one; `-SortField` already completes the description's `sortable` fields |
| the name completer (`ZabbixNameCompleter`) ignores the other bound filters: `Get-ZbxItem -Host web01 -Name <Tab>` completes item names from every host | completion narrows by what is already bound (`IArgumentCompleter.CompleteArgument` receives `fakeBoundParameters` for this purpose, [argument completion](https://learn.microsoft.com/powershell/scripting/learn/shell/tab-completion)) | the completer reads the bound reference filters from `fakeBoundParameters` (`HostReference`, `HostGroup`, `Template`), resolves them as the command would, and adds their ids to its `.get`; a completion test with a fake server pins the narrowed request |
| the active agent ignores the remote commands Zabbix 7.0 and later sends an active agent in its `active checks` reply (`ZabbixActiveChecksResponse` has no `commands`), so a remote command reaches an SDK agent only as a passive `system.run` check | Zabbix's agents run a command an active check carries, from 7.0 ([remote commands](https://www.zabbix.com/documentation/8.0/en/manual/config/notifications/action/operation/remote_command)) | read `commands` in the active checks reply, run each through the agent's table as the passive path does (its `KeyRules` decide), and send each result in the next `agent data` |
| `-Debug` shows the SDK's JSON-RPC event (4000) as `template.get #4 →` without the request's parameters, so the request a user would attach to a bug report is not visible at any preference | a debug trace shows what was sent ([logging guidance for library authors](https://learn.microsoft.com/dotnet/core/extensions/logging/library-guidance): log enough to diagnose, with sensitive data redacted) | the SDK logs the request's `params` at `Trace` through the redaction it already applies to secrets (`ZabbixDataClassifications.Secret`), and the module maps `-Debug` to that level for its own connection; the event lives in `Zabbix.Sdk` |
