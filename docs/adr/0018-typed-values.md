<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 0018. Typed values that freeze at 1.0: one contract for text forms, `default` decided, facts as nominal records

- **Status:** Accepted
- **Date:** 2026-12-04
- **Amends:** [0013](0013-builders-verbs-and-typed-values.md) §5 (every typed value takes one shape, and two bit sets
  become flags); [decisions.md](../design/decisions.md), "A list read is one reply" (reopened on the ground it names: the API has a moving
  filter); decisions.md, "Single reads and reusable selections" (four more clients mint a resource by name)

## Amendment for direct reads and named navigation

The SDK separates a required record (`GetAsync(id)`), an optional record (`FindAsync(id)`) and a collection
(`ListAsync`). A host's technical name and a user's username use `GetByNameAsync` and `FindByNameAsync`.
A string overload of `FindAsync` would make `FindAsync(default)` ambiguous. The list overload taking a parameter
record has higher overload priority because `new() { Limit = 1 }` otherwise competes with the configuration
delegate and the cancellation token. Compiler tests cover both the one- and two-argument forms.

For one host, `ZabbixHostReadOptions` exposes only output, related objects and their limit. It follows the schema
so version and deprecation attributes travel with each field. A caller cannot replace the host, group or predicate
and no longer has to know which fields a scoped read would silently discard.

`ById`, `ByName` and `ByKey` expose navigation as methods. An item selected by id can use `itemids` in the
monitoring query and request its host with `selectHosts`. It can therefore share the history and watch code
without resolving its host when the handle is created. The named methods replace the navigation indexers.
The [Framework Design Guidelines](https://learn.microsoft.com/dotnet/standard/design-guidelines/property) advise against
offering an equivalent method and indexer. Zabbix sends filters to a JSON-RPC method, and a resource selection carries
those filters until an operation needs them. A named method makes the choice of id, name or key explicit.

## Context

[0013](0013-builders-verbs-and-typed-values.md) §5 gave the SDK types for what was text. A review of the public surface
before 1.0 found those types in three shapes, and other values that will be hard to change once shipped:

- `ZabbixItemKey` is a `readonly struct` with `IEquatable<T>`, `ISpanParsable<T>` and `ISpanFormattable`.
  `ZabbixPort`, `ZabbixDuration`, `ZabbixInterval` and `ZabbixPeer` are `readonly record struct`s with
  `ISpanParsable<T>` and no `TryFormat`. `ZabbixApiMethod.Parse(string)` has no `TryParse`, and
  `ZabbixEndPoint.Parse` has no span form.
- The record structs' synthesized `Equals(object)` are the only nullable-oblivious (`~`) lines in the
  `PublicAPI.Unshipped.txt` files: 22 of them.
- Nine of eighteen public structs say what `default` is. `ZabbixTokenRequestContext` holds three non-nullable
  references that are null at `default`, and so does `ZabbixPipelineKey`.
- Seven public records are positional: `ZabbixApiMethodInfo` and `ZabbixApiField` in `Zabbix.Api`, five in the
  modules. Each parameter is a property, a constructor parameter and a `Deconstruct` position, and none can grow
  without a break.
- `history.push` takes its value as a `JsonElement`: `new(JsonSerializer.SerializeToElement(42.5))`.
- Only hosts and host groups open by name. Linking a template is a `ListAsync`, `[0]` and `TemplateId!.Value`,
  written by the caller.
- Events, problems, alerts and the audit log are read in one reply, up to `MaxResponseContentBytes`, though their `get` has a moving
  filter.
- A maintenance period's `DayOfWeek` and `Month` and a report's `Weekdays` are `int?` bit masks.

## What the sources say

| Source | What it says | Used in |
| --- | --- | --- |
| [`IPAddress` class, .NET 10](https://learn.microsoft.com/dotnet/api/system.net.ipaddress?view=net-10.0) and its [`IUtf8SpanParsable<IPAddress>.Parse`](https://learn.microsoft.com/dotnet/api/system.net.ipaddress.system-iutf8spanparsable-system-net-ipaddress--parse?view=net-10.0) page | Declared `public class IPAddress : IParsable<IPAddress>, ISpanFormattable, ISpanParsable<IPAddress>, IUtf8SpanFormattable, IUtf8SpanParsable<IPAddress>`; the `IUtf8SpanParsable` members apply to .NET 10 and 11. The members that take a format or a provider are explicit interface implementations. The public members take neither: `Parse(ReadOnlySpan<byte>)`, `TryParse(ReadOnlySpan<byte>, out IPAddress)`, `TryFormat(Span<char>, out int)` and `TryFormat(Span<byte>, out int)`, beside the string and character-span forms | §1 |
| [Parsing and formatting interfaces](https://github.com/dotnet/runtime/blob/main/src/libraries/System.Private.CoreLib/src/System/ISpanFormattable.cs) (`IParsable.cs`, `ISpanParsable.cs`, `IUtf8SpanParsable.cs`, `IUtf8SpanFormattable.cs` beside it) | `ISpanFormattable : IFormattable` adds `TryFormat(Span<char>, out int, ReadOnlySpan<char>, IFormatProvider?)`; the UTF-8 pair does the same over bytes. `TryFormat` writes the same characters as `ToString(format, provider)` | §1 |
| [Generic math](https://learn.microsoft.com/dotnet/standard/generics/math) | Generic code reaches a type through these interfaces: `where T : IParsable<T>` | §1 |
| [Nullability guidelines](https://github.com/dotnet/runtime/blob/main/docs/coding-guidelines/api-guidelines/nullability.md) | `Equals(object? obj)` carries `[NotNullWhen(true)]`; a struct may declare `default(T)` an invalid use, and annotations then ignore it | §1, §2 |
| [PublicApiAnalyzers help](https://github.com/dotnet/roslyn/blob/main/src/RoslynAnalyzers/PublicApiAnalyzers/PublicApiAnalyzers.Help.md) | RS0041: a public API line with the oblivious marker `~` | §1 |
| [Struct design](https://learn.microsoft.com/dotnet/standard/design-guidelines/struct), [Choosing between class and struct](https://learn.microsoft.com/dotnet/standard/design-guidelines/choosing-between-class-and-struct) | The all-zero state must be valid, because arrays create it without a constructor. A struct is one logical value, under 16 bytes, immutable, rarely boxed | §2 |
| [Structure types](https://learn.microsoft.com/dotnet/csharp/language-reference/builtin-types/struct) | `default(T)` skips every constructor; a non-nullable reference field is then null with no warning; `required` and constructors don't prevent it | §2 |
| [Records](https://learn.microsoft.com/dotnet/csharp/language-reference/builtin-types/record) | A positional record gets public init properties, a primary constructor and a `Deconstruct` | §3 |
| [Breaking change rules](https://github.com/dotnet/runtime/blob/main/docs/coding-guidelines/breaking-change-rules.md) | Adding, removing or reordering parameters is a break | §3 |
| [Generated client design](https://github.com/Azure/azure-sdk-for-net/blob/main/doc/design/GeneratedClientDesign.md) | The .NET team discourages records in public APIs, so models are partial classes (no reason given) | §3, Rejected |
| [`history.push`](https://www.zabbix.com/documentation/current/en/manual/api/reference/history/push) | Each value is `itemid` or `host` and `key`, a `value` of type `mixed`, and optional `clock` and `ns`; the reply has a `data` entry per value, in order, with an `error` where one failed | §4 |
| [Common `get` parameters](https://www.zabbix.com/documentation/8.0/en/manual/api/reference_commentary) | There is no offset and no cursor: paging is `limit` plus a moving filter (`time_from`/`time_till`, `eventid_from`) | §6 |
| [Azure SDK guidelines, pagination](https://azure.github.io/azure-sdk/dotnet_introduction.html) (`dotnet-pagination-ienumerable`) | Collections return `AsyncPageable<T>`, an `IAsyncEnumerable<T>`; iterate items, not pages; never read every page into an array | §6 |
| [`File.ReadLinesAsync`](https://learn.microsoft.com/dotnet/api/system.io.file.readlinesasync?view=net-10.0), [`ChannelReader<T>.ReadAllAsync`](https://learn.microsoft.com/dotnet/api/system.threading.channels.channelreader-1.readallasync?view=net-10.0) | Both return `IAsyncEnumerable<T>` and carry the `Async` suffix: `IAsyncEnumerable<string> ReadLinesAsync(string path, CancellationToken cancellationToken = default)` and `virtual IAsyncEnumerable<T> ReadAllAsync(CancellationToken cancellationToken = default)` | §6 |
| [Property design](https://learn.microsoft.com/dotnet/standard/design-guidelines/property) | Keep indexers for logical collections and avoid equivalent methods and indexers | §5 |
| [Operator overloads, conversion operators](https://learn.microsoft.com/dotnet/standard/design-guidelines/operator-overloads) | "DO NOT provide an implicit conversion operator if the conversion is potentially lossy" and "DO NOT throw exceptions from implicit casts", because a caller may not see that a conversion takes place; where a conversion is outside a type's domain, "A constructor is preferred" | §5, Rejected |
| [Enum design](https://learn.microsoft.com/dotnet/standard/design-guidelines/enum) | A closed set is an enum. Flags: `[Flags]`, plural, powers of two, `None = 0` | §7 |

No Microsoft page says when a public API should use records.

## Decision

### 1. One contract for every value with a text form

`ZabbixPort`, `ZabbixDuration`, `ZabbixInterval`, `ZabbixPeer`, `ZabbixItemKey` and `ZabbixApiMethod` are each a
`readonly struct` (not a `record struct`). Each implements exactly the formatting and parsing interfaces that
`System.Net.IPAddress` implements in .NET 10, and `IEquatable<T>`, which each had before this record:

```csharp
public readonly struct ZabbixPort :
    IEquatable<ZabbixPort>, IParsable<ZabbixPort>, ISpanParsable<ZabbixPort>, ISpanFormattable,
    IUtf8SpanParsable<ZabbixPort>, IUtf8SpanFormattable
{
    public bool Equals(ZabbixPort other);
    public override bool Equals([NotNullWhen(true)] object? obj);
    public override int GetHashCode();
    public static bool operator ==(ZabbixPort left, ZabbixPort right);
    public static bool operator !=(ZabbixPort left, ZabbixPort right);
    public override string ToString();
    public bool TryFormat(Span<char> destination, out int charsWritten);
    public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten);
    public static ZabbixPort Parse(string s);
    public static ZabbixPort Parse(ReadOnlySpan<char> s);
    public static ZabbixPort Parse(ReadOnlySpan<byte> utf8Text);
    public static bool TryParse([NotNullWhen(true)] string? s, out ZabbixPort result);
    public static bool TryParse(ReadOnlySpan<char> s, out ZabbixPort result);
    public static bool TryParse(ReadOnlySpan<byte> utf8Text, out ZabbixPort result);
    // The members that take a format or a provider are explicit interface implementations, as
    // IPAddress has them.
}
```

- The public members take no format and no provider, as `IPAddress`'s don't. The interface members that take them
  are explicit: an empty format is the one format, any other throws `FormatException`, and the provider is ignored,
  since Zabbix's spelling doesn't depend on culture.
- `ZabbixItemKey`'s public `ToString(string?, IFormatProvider?)` and four-argument `TryFormat` become explicit.
- `TryFormat` writes what `ToString()` returns, and `Parse(x.ToString())` equals `x`. A macro and a reply's text that
  the grammar doesn't cover format as they were read.
- Equality stays what each type documented before this record: lengths are equal when written the same, as Zabbix stores them.
- `ZabbixApiMethod` gains `TryParse([NotNullWhen(true)] string? s, out ZabbixApiMethod result)` and the members above.
  Its UTF-8 pair reads and writes the JSON-RPC `method`.
- `ZabbixEndPoint` is a static class that returns the BCL's `DnsEndPoint`, which can't take an interface. Beside its
  string forms it gains `Parse(ReadOnlySpan<char> text)`, `Parse(ReadOnlySpan<char> text, int defaultPort)` and the two
  `TryParse` twins, in the shape its string forms have.
- The data structs (`ZabbixSample<T>`, `ZabbixStoreEntry<T>`, `ZabbixSendProgress`, `ZabbixRequest`,
  `ZabbixSort<TRecord>`, `ZabbixItemKey<T>`, `ZabbixFieldValue`, `ZabbixField<TRecord>`,
  `ZabbixProxyConfigurationVerdict`, `ZabbixPipelineKey`) stay `readonly record struct`s: they have no text form to
  parse. Their synthesized `Equals(object)` lines are the only `~` lines allowed, each listed by name in
  `Directory.Build.targets` beside RS0041.

### 2. `default` decided for every public struct

| Struct | `default` is |
| --- | --- |
| `ZabbixPort` | Port 0 |
| `ZabbixDuration`, `ZabbixInterval` | The zero length |
| `ZabbixPeer`, `ZabbixApiMethod`, `ZabbixField<TRecord>` | Empty. Sending it throws `ArgumentException`, as `ZabbixField<TRecord>` did before this record |
| `ZabbixItemKey` | Empty. It is written as empty text, which every server refuses: a request built from untyped properties passes the caller's text through for the server to judge |
| `ZabbixOptional<T>` | `Absent` |
| `ZabbixProxyConfigurationVerdict` | `Accepted` |
| `ZabbixSample<T>`, `ZabbixStoreEntry<T>`, `ZabbixSendProgress`, `ZabbixSort<TRecord>`, `ZabbixItemKey<T>`, `ZabbixFieldValue`, `ZabbixRequest` | A value of zeros: its summary says so, and a reference-typed member is annotated nullable where `default` leaves it null (`ZabbixStoreEntry<T>.Record` is `T`, which may be null for a reference `T`) |
| `ZabbixPipelineKey` | An invalid key. `Component` and `Name` are documented as null only at `default`; `ToString`, `Equals` and `GetHashCode` answer without throwing; the pipeline registration throws `ArgumentException` for it |
| `ZabbixTokenRequestContext` | Gone: it becomes a `sealed class` |

`ZabbixTokenRequestContext` holds three references, so it is over 16 bytes and has no valid zero state. It is built
once per token request, so a class costs one allocation there. Its constructor and its `init` accessors check their
values with `ArgumentNullException.ThrowIfNull`:

```csharp
public sealed class ZabbixTokenRequestContext
{
    public ZabbixTokenRequestContext(IZabbixTransport transport, string method, TimeProvider time);
    public IZabbixTransport Transport { get; init; }
    public string Method { get; init; }
    public TimeProvider Time { get; init; }
}
```

`Method` stays a `string`. The context, the credentials that read it and `IZabbixTransport` are in
`Zabbix.Abstractions`, beneath `Zabbix.Api`, where `ZabbixApiMethod` is declared with members the generator writes
into the same partial struct. `IZabbixTransport.SendAsync` and `ZabbixApiException.Method` take the method as a
`string` for the same reason.

### 3. Facts as nominal records

A record the SDK hands out, whose facts may grow, is nominal: its members are `required` `init` properties, and it
has no positional constructor and no `Deconstruct`.

```csharp
public sealed record ZabbixApiField
{
    public required ZabbixApiMethod Method { get; init; }
    public required string Field { get; init; }
    public required Version Since { get; init; }
    public Version? RemovedIn { get; init; }
    public string? Replacement { get; init; }
}
```

This covers `ZabbixApiMethodInfo`, `ZabbixApiField`, and in the modules `ZabbixApiInfo`, `ZabbixSessionLogEntry`,
`ZabbixAgentHostStatus`, `ZabbixAgentHostItemStatus` and `ZabbixAgentHandlerBinding`. A `Deconstruct` stays only
where the tuple is the point, and a conformance test lists each with its reason: `ZabbixSample<T>`
(`await foreach (var (time, value) in …)`) and the record structs that declared an explicit `Deconstruct` before this record.

### 4. `history.push` takes values

`ZabbixHistoryClient` gains two methods in a hand-written partial, `src/Zabbix.Sdk/ZabbixHistoryClient.Push.cs`,
beside the generated `PushAsync(ZabbixHistoryPushRequest)` and `PushAsync(IEnumerable<ZabbixHistoryPushRequest>)`:

```csharp
public virtual Task<ZabbixHistoryPushResult> PushAsync(
    IEnumerable<ZabbixValue> values,
    CancellationToken cancellationToken = default);

public virtual Task<ZabbixHistoryPushResult> PushAsync<T>(
    string hostName,
    ZabbixItemKey<T> key,
    T value,
    CancellationToken cancellationToken = default)
    where T : ISpanParsable<T>;
```

- A `ZabbixValue` is written as `host`, `key`, `value`, `clock` and `ns`. The value goes as its text, which the
  method's `mixed` type accepts, through the SDK's own JSON writer: no reflection-based serializer.
- The second form is `PushAsync([ZabbixValue.From(hostName, key, value, now)])`, with `now` from the client's
  `TimeProvider`, and so has the constraint `ZabbixValue.From<T>` has.
- One value type then feeds the wire sender and the API.
- The generated request stays for the raw case. Its `JsonElement` constructor stays, since a raw request is the place
  for JSON.
- A per-value error stays in `ZabbixHistoryPushResult.Values`, in the order sent. The method doesn't throw for it:
  0014 §4 already treats `history.push` as a write that is never sent twice.

### 5. A resource by name for every client whose object has a unique name

`Templates`, `Proxies`, `ProxyGroups` and `Users` expose `ByName(string name)`, generated from the field
`ZabbixCmdletEmitter.EntityNameField` already picks (`host` for a template, `name` for a proxy and a proxy group,
`username` for a user).

*Amended before 1.0:* the decision is every object Zabbix gives a unique name, and the first four were only some of them.
Actions, CEP rules, connectors, correlations, dashboards, discovery rules, icon maps, images, maintenances, maps, media
types, regular expressions, reports, roles, SLAs, template groups and user groups also have this method. The API refuses a
second one of the same name. Tokens, scripts, services and user directories don't, because one name can be several of
them, and neither do MFA methods, because `mfa.get` doesn't filter by name.

- `ByName` and `ById` return the same resource type. Neither method sends a request.
- `ZabbixObjectResource<T, TId>.Id` is `TId?`, as `ZabbixHostResource.Id` is, and the resource gains `string? Name`. One resource
  type serves a resource reached by id and one reached by name. A resource reached by name has no id until it is read;
  `UpdateAsync` and `DeleteAsync` read the id first, in one `get` filtered by name, then send.
- For a missing name, `GetAsync` throws `ZabbixNotFoundException`, `FindAsync` returns `null` and `ExistsAsync` returns `false`.
- A template and a host group link through a constructor of the request that takes the record, so a caller writes
  `h.Templates = [new(template)]` and needs no `!.Value`: `public ZabbixHostTemplateRequest(ZabbixTemplate template)`
  and `public ZabbixHostGroupRequest(ZabbixHostGroup group)`. The constructor throws `ArgumentException` when the
  record was read without its id. The conversions from `ulong` the requests have stay as they are.
- A host's proxy uses `ProxyId`, a `ZabbixProxyId?`: the request has no link record to convert to.

The tree keeps three tiers: "Groups, templates and proxies are selections, not rungs" stands.

### 6. `EnumerateAsync` where the API has a moving filter

The generated clients whose `get` has a moving filter, and a sort that makes it a cursor, gain:

```csharp
public virtual IAsyncEnumerable<ZabbixEvent> EnumerateAsync(
    Action<ZabbixEventGetParameters> configure,
    CancellationToken cancellationToken = default);
```

| Client | Cursor |
| --- | --- |
| `Events`, `Problems` | `eventid_from`, sorted by `eventid` ascending |
| `Alerts`, `AuditLogs` | `time_from`, sorted by `clock` ascending, through `ZabbixHistoryRead`'s pager, which handles equal clocks at a page edge |

- It reads 5,000 at a time, as history does, and yields items, not pages. A caller's `Limit` caps the total.
- The method sets `Sort`, and a caller who sets it throws `ArgumentException`, naming the member. A lower bound the
  caller sets on the cursor's field seeds the cursor, and an upper bound on it ends the enumeration.
- Cancellation between pages stops the next request.
- `ListAsync` stays one reply. The other clients keep the decision, and its remarks name `EnumerateAsync` where it
  exists.
- `Trends` keeps one reply: `trend.get` takes `time_from` and `limit` but no `sortfield`, so a page edge has no order
  to continue from.

`Enumerate` names the lazy twin of `List`, as `Directory.EnumerateFiles` names the twin of `GetFiles`. The `Async`
suffix stays, as on `EnumerateHistoryAsync` and `EnumerateItemsAsync` here and on the BCL's `File.ReadLinesAsync` and
`ChannelReader<T>.ReadAllAsync`, which return `IAsyncEnumerable<T>` too.

### 7. Weekday and month sets are flags

```csharp
[Flags]
public enum ZabbixWeekdays
{
    None = 0,
    Monday = 1,
    Tuesday = 2,
    Wednesday = 4,
    Thursday = 8,
    Friday = 16,
    Saturday = 32,
    Sunday = 64
}

[Flags]
public enum ZabbixMonths
{
    None = 0,
    January = 1,
    February = 2,
    // …
    November = 1024,
    December = 2048
}
```

They are two `flags: true` enums in `schema/zabbix-api.json`, as `TlsAcceptModes` is, and seven members take them:
`DayOfWeek` and `Month` on `ZabbixMaintenanceTimePeriodRequest` and `ZabbixMaintenanceRecordTimePeriod`, and
`Weekdays` on `ZabbixReport`, `ZabbixReportCreateRequest` and `ZabbixReportUpdateRequest`. `Every` and `Day` stay
numbers: their meaning depends on another field.

## Rejected

- **Keep `record struct` for the text values, declare `ToString()`, and list the 22 `~` lines.** Fewer changes, but
  the types would still differ from `ZabbixItemKey`, and the oblivious lines would hide a real one among them. The
  data structs keep this form, because they have no text contract to meet.
- **Leaving out the UTF-8 parsing pair, or adding interfaces `IPAddress` doesn't have.** `IPAddress` is the BCL's
  nearest value with one canonical text form, and in .NET 10 it implements both UTF-8 interfaces and no others.
- **Public format and provider members.** `IPAddress` keeps them explicit; here they would take arguments that change
  nothing.
- **A struct `ZabbixTokenRequestContext` that refuses `default`.** Its size already fails the struct rule, and a
  credential written by a user would meet the null members first.
- **`ZabbixApiMethod` for the context's `Method`.** It needs `ZabbixApiMethod` beneath `Zabbix.Api`, or the
  credentials above it; either moves more than this record decides.
- **Nominal records without `required`**, or output models with no public constructor, as the Azure SDK's models
  have. A test then needs a model factory for each record. `required` lets a test build one and the compiler check it.
- **Positional records kept, as the language allows.** The Azure SDK's design notes discourage records for models
  without a reason; the reason here is the break each new fact would be.
- **`Enumerate` without the `Async` suffix**, read as a suffix that belongs only to methods that return a task. The
  BCL's `File.ReadLinesAsync` and `ChannelReader<T>.ReadAllAsync` return `IAsyncEnumerable<T>` and carry it, and so
  do this SDK's `EnumerateHistoryAsync` and `EnumerateItemsAsync`.
- **`GetAllAsync`, or an `AsPages()` view** on the enumeration. `GetAll` reads as "into a list", which is what the
  decision avoids. A by-page view needs a continuation token, and the API's cursor is a filter value the caller
  can set without one.
- **`EnumerateAsync` on trends by time windows.** It would page without an order the server guarantees; a caller
  sets `time_from` and `time_till` per window.
- **An implicit conversion from a read template or host group to the request that links it.** The record may have
  been read without its id, so the conversion would lose the record's other facts and throw where the caller sees
  no call; the design guidelines on conversion operators forbid both for an implicit operator.
- **Explicit conversions to `ZabbixPort`, `ZabbixDuration` and `ZabbixInterval`.** The guideline quoted above says an
  implicit conversion doesn't throw, and these three do for a value no port or interval can be: `70000`, a negative
  `TimeSpan`, half a second. They stay implicit, as the BCL's own are: `Index` from a negative `int` and `DateTimeOffset`
  from a `DateTime` out of its range throw `ArgumentOutOfRangeException`. Nothing is lost silently, the mistake is in a
  literal more often than not, and `Delay = TimeSpan.FromSeconds(30)` is what the types are for.
- **A named resource type beside `ZabbixObjectResource<T>`.** Two resource types for one object is what decisions.md
  "Single reads and reusable selections" ended for hosts.

## Consequences

- Breaking: four value types change kind; `ZabbixItemKey`'s format-and-provider members become explicit;
  `ZabbixObjectResource<T, TId>.Id` is `TId?`; seven records lose their positional constructors and `Deconstruct`;
  `ZabbixTokenRequestContext` becomes a class; seven `int?` members become enums. Nothing has shipped.
- A generic method `where T : ISpanParsable<T>, ISpanFormattable` takes each typed value, and the JSON converters can
  write UTF-8 without a string.
- The module's `-DayOfWeek`, `-Month` and `-Weekdays` take names (`Monday,Friday`) through the existing
  `ZabbixFlagsAttribute<TEnum>`.
- The guides gain a section on reading events and the audit log with `EnumerateAsync`.
