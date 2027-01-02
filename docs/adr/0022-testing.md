<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 0022. Testing code that uses the SDK: a guide and a sample first, then `Community.Zabbix.Testing`

- **Status:** Accepted
- **Date:** 2026-12-04
- **Amends:** [0002](0002-package-ids.md) (the package `Community.Zabbix.Testing`); [0005](0005-documentation-set.md)
  (a testing guide and a test sample join the set)

## Context

This section describes the code as this record found it, before the decision.

The SDK has the seams a test needs:

- `Zabbix.Sdk` has 873 `virtual` members and protected parameterless constructors, so a test can subclass a client,
  a sub-client or a resource.
- `ZabbixWireClient`'s constructor that takes a
  `Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask<ReadOnlyMemory<byte>>>` answers each frame from a delegate.
- The client builder's `ConfigureHttpClientBuilder` verb can put a fake handler under the client.
- `ZabbixJson.TypeInfoResolver` and `ZabbixJson.Options` give the source-generated contract the SDK reads and writes
  the API with.

The fakes that use them are internal to the repository's tests: `FakeZabbixServer` (a loopback trapper, active
checks and proxy peer, on the public `ZabbixListener`), `MockTrapper`, `ScriptedApi` (a handler that answers JSON-RPC
by method) and `FakeHistory`. `docs/sdk/16-testing.md` and `samples/ClientTests` show three seams: a subclass, an HTTP
handler and a wire exchange. Nothing shows an agent against a loopback listener, a fake clock or the SDK's meters, and
a test of code that runs an agent or a proxy writes its fakes by hand.

Two exceptions can't be built with their data by a fake: `ZabbixVersionException`'s three data constructors and
`ZabbixNotFoundException(string objectType, ulong id)` are internal.

## What the sources say

| Source | What it says | Used in |
| --- | --- | --- |
| [Unit testing and mocking with the Azure SDK](https://learn.microsoft.com/dotnet/azure/sdk/unit-testing-mocking) | A client is mocked through a protected parameterless constructor and virtual members, with a mocking library or a subclass that overrides only what the code calls; result types have static factories | §1, §2 |
| [Azure SDK design guidelines for .NET](https://azure.github.io/azure-sdk/dotnet_introduction.html) (`dotnet-mocking-*`) | Everything a user's code calls is an instance member, since an extension method can't be mocked; output models have factories | §2 |
| [Azure SDK general guidelines, implementation](https://azure.github.io/azure-sdk/general_implementation.html), "Testing" (`general-testing-mocking`, `-11`, `-12`) | A client's methods can be mocked through standard mocking frameworks or other means; a user can create a model object and set all its properties; a user's tests can run network-mocked, with no network access | §2, §4 |
| [How to use source generation in System.Text.Json](https://learn.microsoft.com/dotnet/standard/serialization/system-text-json/source-generation) | A context is a partial class deriving from `JsonSerializerContext`, and the page's examples declare it `internal` or `public`. Code reaches the generated contract through a `JsonTypeInfo<T>`, a context, or a `JsonSerializerOptions` whose `TypeInfoResolver` is the context's `Default`. "Combine source generators": contracts from several contexts join in one options instance through `JsonTypeInfoResolver.Combine(ContextA.Default, ContextB.Default, …)`, and from .NET 8 through `TypeInfoResolverChain.Add` and `Insert`. The page has no section for library authors | §3 |
| [`Microsoft.Extensions.TimeProvider.Testing`](https://learn.microsoft.com/dotnet/core/extensions/timeprovider-testing) | `FakeTimeProvider` with `Advance` and `SetUtcNow`: a clock a test moves | §1 |
| [dotnet/extensions libraries](https://github.com/dotnet/extensions/tree/main/src/Libraries) (`Microsoft.Extensions.Diagnostics.Testing`) | `AddFakeLogging(this ILoggingBuilder)` and `MetricCollector<T>`: a fake installs with the real thing's verbs | §1, §3 |
| [`WebApplicationFactory<TEntryPoint>`](https://github.com/dotnet/aspnetcore/blob/main/src/Mvc/Mvc.Testing/src/WebApplicationFactory.cs) | `WithWebHostBuilder(Action<IWebHostBuilder> configuration)` returns a new factory whose `IWebHostBuilder` the action customizes further: a test host is configured through the real host's builder | §3 |
| [Azure SDK guidelines, samples](https://azure.github.io/azure-sdk/dotnet_introduction.html) (`dotnet-samples-*`) | Samples are built and run in CI, and readme snippets come from compiled code | §1 |

## Decision

### 1. First, a guide and a sample

- `docs/sdk/16-testing.md`, "Test code that uses the SDK", in three parts:
  - **Replace a client.** A subclass of `ZabbixClient` that overrides `Hosts`, and a subclass of `ZabbixHostClient`
    that overrides `ListAsync`.
  - **Fake the server.** The API client over a fake handler, through `ConfigureHttpClientBuilder`; a wire client over
    its exchange-delegate constructor; an agent sending to a loopback listener.
  - **Control time and read telemetry.** `UseTimeProvider(new FakeTimeProvider())` for the send loop and heartbeats,
    `AddFakeLogging()`, and `MetricCollector<T>` on the SDK's meters.
- `samples/ClientTests`, a test project that runs in CI. The guide's snippets come from its sources.
- No mocking library, in the sample, the guide or the SDK's own tests: a fake is a subclass, or the HTTP layer.

### 2. Every exception and result a fake needs can be built

- `ZabbixVersionException(ZabbixApiMethod method, Version serverVersion, ZabbixApiMethodInfo capability)`,
  `ZabbixVersionException(string message, Version serverVersion)`,
  `ZabbixVersionException(Version serverVersion, ZabbixApiField field)` and
  `ZabbixNotFoundException(string objectType, ulong id)` become public.
- Every public exception whose data is get-only has a public constructor that sets it.
- Every type a public client method returns can be created by public code. The read records already can, by their
  `init` members; [0018](0018-typed-values.md) §3 keeps that for the facts that become nominal records.
  No model factory class is added: a record's initializer is that factory.

### 3. Then `Community.Zabbix.Testing`

A package built from `src/Zabbix.Testing`, assembly and id `Community.Zabbix.Testing` as 0002 names every package. It
promotes the repository's own fakes, and the repository's tests move onto it, so the package is tested by every test
that uses it.

```csharp
namespace Community.Zabbix.Testing;

public sealed class FakeZabbixApi
{
    public FakeZabbixApi();
    public FakeZabbixApi(Version version);
    public FakeZabbixApi Reply<TResult>(ZabbixApiMethod method, TResult result);
    public FakeZabbixApi Reply<TResult>(ZabbixApiMethod method, Func<JsonElement, TResult> result);   // reads the params
    public FakeZabbixApi ReplyError(ZabbixApiMethod method, int code, string message);
    public FakeZabbixApi ReplyError(ZabbixApiMethod method, int code, string message, string? data);
    public IReadOnlyList<ZabbixApiCall> Calls { get; }
}

public sealed record ZabbixApiCall
{
    public required ZabbixApiMethod Method { get; init; }
    public required JsonElement Parameters { get; init; }
}

public sealed class FakeZabbixServer : IAsyncDisposable
{
    public FakeZabbixServer();
    public DnsEndPoint EndPoint { get; }
    public FakeZabbixServer AddItem(string hostName, ZabbixItemKey key, TimeSpan delay);   // answers active checks
    public IReadOnlyList<ZabbixValue> Received { get; }                                    // sender data and agent data
    public Task StartAsync(CancellationToken cancellationToken = default);
    public ValueTask DisposeAsync();
}

public static class ZabbixTestingBuilderExtensions
{
    extension<TBuilder>(TBuilder builder) where TBuilder : IZabbixClientBuilder
    {
        public TBuilder UseFakeApi(FakeZabbixApi api);
    }
}
```

- No signature takes a default argument but its `CancellationToken`: the shorter forms are overloads, as the
  repository's overload rule asks of every client library.
- `FakeZabbixApi` answers at the HTTP layer, under the client's own serialization, gate and telemetry, so a test
  sees what production sends. `apiinfo.version` answers the version the fake was built
  with, and the newest the SDK models when none was given.
- The package uses only public API, and no package gives it `InternalsVisibleTo`. `Reply<TResult>` writes `result`
  with the contract Zabbix.Sdk already makes public for this, the shape the source-generation page shows a context
  reached through:

  ```csharp
  public static class ZabbixJson
  {
      public static IJsonTypeInfoResolver TypeInfoResolver { get; }   // combinable with JsonTypeInfoResolver.Combine
      public static JsonSerializerOptions Options { get; }            // read-only; its resolver is TypeInfoResolver
  }
  ```

  The fake writes the JSON-RPC envelope itself and the `result` through `ZabbixJson.Options`, so it is trim-safe for
  the SDK's types; a type the contract doesn't know fails with the serializer's own exception.
- `UseFakeApi` is `Use…` in 0013 §2's sense: the one transport. It sets the endpoint to a loopback address and needs
  no token.
- `FakeZabbixServer` speaks the trapper and the active-checks side of the wire on a loopback port, through the public
  `ZabbixListener`. A component reaches it with the verbs it already has: `AddServerActive(fake.EndPoint)`.
- The package references `Community.Zabbix.Sdk` and `Community.Zabbix.Proxy` (which brings the agent and the wire),
  and no test framework: it asserts nothing, it records.
- The proxy side of the fake server (`proxy config`, `proxy data`) stays internal to the repository's tests for 1.0,
  and joins the package when a caller asks.

### 4. The package follows the sample

The package's public members are those `samples/ClientTests` needed, and no more. A member the sample doesn't use
waits for a request.

## Rejected

- **The package first.** Its shape would be guessed. The sample shows which fakes a caller writes by hand.
- **A mocking library in the sample or the guide**, as the Azure SDK's guide shows. A subclass proves the same seam
  without a dependency, and a guide that shows one library reads as a recommendation of it.
- **A model factory per package, as the Azure SDK has.** Its reason is output models with no public constructor. The
  SDK's records take an initializer, and nominal records with `required` members (0018 §3) keep that.
- **A fake `IZabbixTransport` in place of the HTTP handler.** It skips the serialization, the retry gate and the
  telemetry, which are what a caller's test of a write wants to see.
- **`InternalsVisibleTo` from `Zabbix.Sdk` to the testing package**, for the generated context. A shipped package
  that reads another's internals breaks when they change in a patch, and the public resolver already gives the same
  contract.
- **A new public member exposing the generated context type.** Its members are the generator's, one per record; the
  resolver is the part the source-generation page shows a caller using.
- **The proxy side of the fake server in 1.0.** No caller has asked, and its shape follows the proxy's own protocol
  types, which are still moving.
- **Assertion helpers** (`fake.ShouldHaveReceived(…)`). They tie the package to one test framework; `Calls` and
  `Received` work with any.

## Consequences

- Additive: four constructors become public, a guide, a sample and a package join. Zabbix.Sdk gains no new public
  member for the package: `ZabbixJson.TypeInfoResolver` and `ZabbixJson.Options` are already in its
  `PublicAPI.Unshipped.txt`, and become a contract the testing package relies on.
- The repository's tests drop `FakeZabbixServer.cs` and `ScriptedApi.cs` for the package's, which then has hundreds of
  callers before its first release. Tests that use the proxy side keep an internal fake for it.
- The package is versioned and frozen with the others at 1.0; its members are public API under the same gates.
- The samples index and the package readmes point at the guide.

## Amendment: the fake server is a package of its own

§3 put both fakes in one package, which took `Community.Zabbix.Proxy` for `FakeZabbixServer`'s listener and with it the
agent, the wire, BouncyCastle and the `Microsoft.AspNetCore.App` framework reference, which a package passes on. Every test
project that faked the API then restored all of them and ran on ASP.NET Core's shared framework, whose Microsoft.Extensions
assemblies are the runtime's, not the ones the application under test ships with. No public member of the package named a
proxy type: only `FakeZabbixServer`'s implementation needed the reference.

- `Community.Zabbix.Testing` holds `FakeZabbixApi`, `ZabbixApiCall` and `UseFakeApi`, and references
  `Community.Zabbix.Sdk` alone.
- `Community.Zabbix.Testing.Server` (`src/Zabbix.Testing.Server`, namespace `Community.Zabbix.Testing`) holds
  `FakeZabbixServer` and references `Community.Zabbix.Proxy`. The proxy side of the fake server joins it when a caller
  asks.
- The namespace and every signature stay; the change is to packaging only, before the first release.

Why: Microsoft's fakes ship per subject, each with what its subject needs and no more. On nuget.org (the 11.x releases),
[Microsoft.Extensions.TimeProvider.Testing](https://www.nuget.org/packages/Microsoft.Extensions.TimeProvider.Testing) has no
dependency on .NET 8 and later, [Microsoft.Extensions.Diagnostics.Testing](https://www.nuget.org/packages/Microsoft.Extensions.Diagnostics.Testing)
takes logging, options and the telemetry abstractions, and
[Microsoft.Extensions.Compliance.Testing](https://www.nuget.org/packages/Microsoft.Extensions.Compliance.Testing) the
compliance abstractions and options; none has a framework reference. The in-memory server,
[Microsoft.AspNetCore.TestHost](https://www.nuget.org/packages/Microsoft.AspNetCore.TestHost), is a package of its own and
the one that carries `Microsoft.AspNetCore.App`, which
[Microsoft.AspNetCore.Mvc.Testing](https://www.nuget.org/packages/Microsoft.AspNetCore.Mvc.Testing) builds on. Learn's
[dependency guidance](https://learn.microsoft.com/dotnet/standard/library-guidance/dependencies) asks the same of every
library: "DO review your .NET library for unnecessary dependencies."

Rejected: one package, with `FakeZabbixServer` on a plain socket listener and a frame reader that `Zabbix.Wire` would make
public. It is more code and more wire API for the same result.

`DesignConformanceTests.Testing` holds each package's closure and the shared frameworks it runs on, and
`tools/Test-ZbxPackages.ps1` refuses a `Community.Zabbix.Testing` package with a framework reference or a dependency other
than `Community.Zabbix.Sdk`, then runs a console application that takes it and the API client alone.
