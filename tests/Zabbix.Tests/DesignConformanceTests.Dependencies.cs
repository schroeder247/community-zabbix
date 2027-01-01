// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;

namespace Community.Zabbix.Tests;

/// <summary>
/// The protocol split's dependency policy (docs/adr/0006-protocol-split.md), read from each library's restore graph
/// (<c>obj/project.assets.json</c>, the closure NuGet resolved for it, transitive packages included): <c>Zabbix.Sdk</c>,
/// the JSON-RPC API, takes Microsoft.Extensions packages and the HTTP resilience pipeline and nothing of the wire, the
/// hosts, the listeners or a database; <c>Zabbix.Wire</c>, the framed TCP wire, takes the contracts, BouncyCastle, the
/// telemetry abstractions (the logging generator that honours a data classification), logging and metrics (which its
/// client's registration registers, docs/adr/0024-health-reports-and-telemetry.md, section 3), the container and the options'
/// configuration binding its client's builder composes (docs/adr/0013-builders-verbs-and-typed-values.md), and Polly's core
/// and its registration for the connection policies (docs/adr/0014-connection-resilience.md), and nothing of the API or of
/// Microsoft.Extensions.Resilience. The hosting
/// packages' compiled references are read too: the proxy's ASP.NET Core assemblies and <c>Zabbix.Api</c> types, and the
/// agent's and its EF Core store's frameworks.
/// </summary>
public sealed partial class DesignConformanceTests
{
    /// <summary>
    /// What the API package must never pull in, as package-id prefixes. <c>Microsoft.Extensions.Hosting</c> is matched
    /// exactly: <c>Microsoft.Extensions.Hosting.Abstractions</c> arrives through dotnet/extensions' own telemetry packages
    /// (<c>AmbientMetadata.Application</c>, <c>DependencyInjection.AutoActivation</c>) and is an abstraction; the generic
    /// host itself is a hosting package's choice. <c>Microsoft.Extensions.Diagnostics.HealthChecks</c> is allowed: the client's
    /// health check is the package's own (docs/adr/0017-host-entry-points.md, section 3).
    /// </summary>
    private static readonly string[] ApiForbiddenPrefixes =
    [
        "BouncyCastle", "Microsoft.AspNetCore", "Microsoft.EntityFrameworkCore", "Microsoft.Extensions.ServiceDiscovery",
        "Npgsql", "SQLitePCLRaw", "YamlDotNet", "OpenTelemetry",
        "Community.Zabbix.Wire", "Community.Zabbix.Agent", "Community.Zabbix.Proxy",
    ];

    [Fact]
    public void The_api_package_takes_no_tcp_tls_hosting_listener_or_database_dependency()
    {
        IReadOnlyList<string> closure = Closure("Zabbix.Sdk");

        Assert.Contains("Microsoft.Extensions.Http.Resilience", closure);
        Assert.Contains("Microsoft.Extensions.Diagnostics.HealthChecks", closure);
        Assert.Equal([], [.. closure.Where(name => ApiForbiddenPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal)))]);
        Assert.DoesNotContain("Microsoft.Extensions.Hosting", closure);
        Assert.Equal(["Microsoft.NETCore.App"], FrameworkReferences("Zabbix.Sdk"));
    }

    [Fact]
    public void The_wire_package_takes_the_contracts_and_bouncycastle_and_nothing_of_the_api()
    {
        IReadOnlyList<string> closure = Closure("Zabbix.Wire");

        Assert.Contains("BouncyCastle.Cryptography", closure);
        Assert.Contains("Community.Zabbix.Abstractions", closure);
        Assert.Contains("Microsoft.Extensions.Telemetry.Abstractions", closure);   // the extended generator: classified log parameters
        Assert.Contains("Microsoft.Extensions.DependencyInjection", closure);      // the builder's own container, built as a host's is
        Assert.Contains("Microsoft.Extensions.Logging", closure);                  // AddZabbixWireClient registers what it uses: AddLogging()
        Assert.Contains("Microsoft.Extensions.Diagnostics", closure);              // and AddMetrics(), as AddHttpClient does
        Assert.Contains("Polly.Core", closure);                                    // the connection policies: a pipeline around each attempt
        Assert.Contains("Polly.Extensions", closure);                              // registered with AddResiliencePipeline: telemetry, clock, reloads
        Assert.DoesNotContain("Microsoft.Extensions.Telemetry", closure);          // the implementation is the application's
        Assert.Contains("Microsoft.Extensions.Hosting.Abstractions", closure);    // the door on the host builder, the abstraction only
        Assert.Equal([], [.. closure.Where(name => name.StartsWith("Community.Zabbix.", StringComparison.Ordinal) && name != "Community.Zabbix.Abstractions")]);
        Assert.Equal([], [.. closure.Where(name => name.StartsWith("Microsoft.Extensions.Http", StringComparison.Ordinal)
            || (name.StartsWith("Microsoft.Extensions.Hosting", StringComparison.Ordinal) && name != "Microsoft.Extensions.Hosting.Abstractions") || name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) || name.StartsWith("Microsoft.Extensions.Resilience", StringComparison.Ordinal)
            || (name.StartsWith("Polly", StringComparison.Ordinal) && name is not ("Polly.Core" or "Polly.Extensions")))]);
        Assert.Equal(["Microsoft.NETCore.App"], FrameworkReferences("Zabbix.Wire"));
    }

    /// <summary>
    /// The hosting packages send over the wire and never call the JSON-RPC API: neither takes <c>Zabbix.Sdk</c> or the HTTP
    /// pipeline, so an agent or a proxy does not carry the generated API clients and the HTTP resilience stack. The agent
    /// takes no API vocabulary either; the proxy takes <c>Zabbix.Api</c> for the generated words its listeners and connector
    /// speak (pinned by type below).
    /// </summary>
    [Theory]
    [InlineData("Zabbix.Agent")]
    [InlineData("Zabbix.Proxy")]
    [InlineData("Zabbix.Agent.Storage.EntityFrameworkCore")]
    public void A_hosting_package_takes_the_wire_and_nothing_of_the_api_client(string library)
    {
        IReadOnlyList<string> closure = Closure(library);

        Assert.Contains("Community.Zabbix.Wire", closure);
        Assert.DoesNotContain("Community.Zabbix.Sdk", closure);
        Assert.Equal([], [.. closure.Where(name => name.StartsWith("Microsoft.Extensions.Http", StringComparison.Ordinal))]);
        if (library != "Zabbix.Proxy") Assert.DoesNotContain("Community.Zabbix.Api", closure);
    }

    /// <summary>
    /// The proxy is the one library on the ASP.NET Core shared framework, for the connection layer its listeners accept on
    /// and the routing its connector endpoint maps onto the caller's application. Its compiled references name exactly the
    /// ASP.NET Core assemblies that serves: a new one (MVC, a web host, authentication) is a decision, not a drift. From
    /// <c>Zabbix.Api</c> it takes generated words, never a copy of one
    /// (docs/adr/0013-builders-verbs-and-typed-values.md, section 7): a listener's <c>ZabbixTlsAcceptModes</c>; the
    /// connector's <c>ZabbixTag</c> with its <c>ZabbixTagOrigin</c> and <c>ZabbixSeverity</c>; the proxy configuration's
    /// <c>ZabbixHostStatus</c>, <c>ZabbixItemStatus</c> (an item's <c>ZabbixItemType</c>, <c>ZabbixItemValueType</c> and
    /// <c>ZabbixItemState</c> are in <c>Zabbix.Abstractions</c>, where the wire reads them too), its interfaces'
    /// <c>ZabbixInterfaceType</c>, and its discovery checks' <c>ZabbixNetworkDiscoveryCheckType</c> and <c>ZabbixDiscoveredNameSource</c>; and the
    /// <c>ZabbixProxyOperatingMode</c> a configured proxy runs in.
    /// </summary>
    private static readonly string[] ProxyAspNetCoreAssemblies =
    [
        "Microsoft.AspNetCore.Connections.Abstractions", "Microsoft.AspNetCore.Http.Abstractions", "Microsoft.AspNetCore.Http.Extensions",
        "Microsoft.AspNetCore.Http.Features", "Microsoft.AspNetCore.Routing", "Microsoft.AspNetCore.Server.Kestrel.Transport.Sockets",
    ];

    [Fact]
    public void The_proxy_takes_the_aspnetcore_connection_and_routing_layer_and_the_api_words_it_names_only()
    {
        (List<string> assemblies, List<string> apiTypes) = References("Zabbix.Proxy");

        Assert.Equal(["Microsoft.AspNetCore.App", "Microsoft.NETCore.App"], FrameworkReferences("Zabbix.Proxy"));
        Assert.Equal(ProxyAspNetCoreAssemblies.AsEnumerable(), assemblies.Where(name => name.StartsWith("Microsoft.AspNetCore.", StringComparison.Ordinal)));
        Assert.Equal(
        [
            "Community.Zabbix.ZabbixAvailability", "Community.Zabbix.ZabbixDiscoveredNameSource", "Community.Zabbix.ZabbixHostStatus",
            "Community.Zabbix.ZabbixInterfaceType", "Community.Zabbix.ZabbixItemAuthenticationType", "Community.Zabbix.ZabbixItemStatus",
            "Community.Zabbix.ZabbixNetworkDiscoveryCheckType",
            "Community.Zabbix.ZabbixProxyOperatingMode", "Community.Zabbix.ZabbixScriptExecuteOn", "Community.Zabbix.ZabbixScriptType",
            "Community.Zabbix.ZabbixSeverity", "Community.Zabbix.ZabbixTag", "Community.Zabbix.ZabbixTagOrigin", "Community.Zabbix.ZabbixTlsAcceptModes",
        ], apiTypes);
    }

    /// <summary>
    /// The plugin loader takes the item contract and nothing else (docs/adr/0008-item-providers-and-plugins.md): no wire,
    /// no hosting, no API, so loading plugins adds no implementation package to an agent. A plugin brings its own.
    /// </summary>
    [Fact]
    public void The_plugin_loader_takes_the_contracts_and_nothing_else()
    {
        IReadOnlyList<string> closure = Closure("Zabbix.Agent.Plugins");
        (List<string> assemblies, List<string> apiTypes) = References("Zabbix.Agent.Plugins");

        Assert.Equal(["Community.Zabbix.Abstractions"], [.. closure.Where(name => name.StartsWith("Community.Zabbix.", StringComparison.Ordinal))]);
        Assert.Equal([], [.. closure.Where(name => !name.StartsWith("Community.Zabbix.", StringComparison.Ordinal) && !name.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal))]);
        Assert.DoesNotContain("Microsoft.Extensions.Hosting", closure);                     // the generic host; its abstractions are the contract's
        Assert.Equal([], [.. closure.Where(name => name.StartsWith("Microsoft.Extensions.Http", StringComparison.Ordinal))]);
        Assert.Equal(["Microsoft.NETCore.App"], FrameworkReferences("Zabbix.Agent.Plugins"));
        Assert.Equal([], [.. assemblies.Where(name => name.StartsWith("Microsoft.AspNetCore.", StringComparison.Ordinal))]);
        Assert.Equal([], apiTypes);
    }

    /// <summary>The agent and its EF Core store run on the base framework alone: no ASP.NET Core, no desktop framework.</summary>
    [Theory]
    [InlineData("Zabbix.Agent")]
    [InlineData("Zabbix.Agent.Storage.EntityFrameworkCore")]
    public void The_agent_and_its_ef_store_take_the_base_framework_only(string library)
    {
        (List<string> assemblies, List<string> apiTypes) = References(library);

        Assert.Equal(["Microsoft.NETCore.App"], FrameworkReferences(library));
        Assert.Equal([], [.. assemblies.Where(name => name.StartsWith("Microsoft.AspNetCore.", StringComparison.Ordinal))]);
        Assert.Equal([], apiTypes);
    }

    /// <summary>
    /// The .NET applications package takes the agent and TraceEvent (docs/adr/0016-dotnet-application-monitoring.md,
    /// "Consequences"), and nothing of ASP.NET Core, the API client or a database. TraceEvent's build assets, which copy
    /// Windows-only natives into every AnyCPU output, are excluded from its reference, so the restore graph names none and
    /// neither the package's output nor the tests' carries them. Microsoft's diagnostics client comes in through TraceEvent
    /// alone, and the package doesn't call it (the rule below).
    /// </summary>
    [Fact]
    public void The_dotnet_applications_package_takes_the_agent_and_traceevent_without_its_natives()
    {
        IReadOnlyList<string> closure = Closure("Zabbix.Agent.DotNet");
        (List<string> assemblies, List<string> apiTypes) = References("Zabbix.Agent.DotNet");

        Assert.Contains("Community.Zabbix.Agent", closure);
        Assert.Contains("Microsoft.Diagnostics.Tracing.TraceEvent", closure);
        Assert.Equal([], [.. closure.Where(name => name is "Community.Zabbix.Sdk" or "Community.Zabbix.Proxy" or "Community.Zabbix.Api"
            || name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal) || name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.Extensions.Http", StringComparison.Ordinal))]);
        Assert.Equal(["Microsoft.NETCore.App"], FrameworkReferences("Zabbix.Agent.DotNet"));
        Assert.Equal([], [.. assemblies.Where(name => name.StartsWith("Microsoft.AspNetCore.", StringComparison.Ordinal))]);
        Assert.Equal([], apiTypes);
        using JsonDocument assets = Assets("Zabbix.Agent.DotNet");
        foreach (JsonProperty target in assets.RootElement.GetProperty("targets").EnumerateObject())                   // each target framework
        {
            JsonProperty traceEvent = target.Value.EnumerateObject()
                .Single(entry => entry.Name.StartsWith("Microsoft.Diagnostics.Tracing.TraceEvent/", StringComparison.Ordinal));
            List<string> buildAssets = traceEvent.Value.TryGetProperty("build", out JsonElement build) ? [.. build.EnumerateObject().Select(asset => asset.Name)] : [];
            Assert.All(buildAssets, asset => Assert.EndsWith("/_._", asset, StringComparison.Ordinal));
        }
        Assert.False(File.Exists(Path.Combine(AppContext.BaseDirectory, "amd64", "msdia140.dll")));
        Assert.False(File.Exists(Path.Combine(AppContext.BaseDirectory, "arm64", "KernelTraceControl.dll")));
    }

    /// <summary>
    /// Every connection to a process is the package's own, a Windows pipe opened at the identification level
    /// (<c>ZabbixDotNetIpcClient</c>): the package's assembly references nothing of Microsoft's diagnostics client, and the
    /// package's own <c>BannedSymbols.txt</c> bans, whole, each public type of the client that talks to a process, read here
    /// by reflection as the types with a public member that waits on one (it takes a <see cref="CancellationToken"/>), so a
    /// type a new version adds fails here until it's decided. The pipe constructors that leave the level to Windows'
    /// default, impersonation, are banned too.
    /// </summary>
    [Fact]
    public void The_dotnet_applications_package_makes_every_connection_itself_and_bans_microsoft_s_diagnostics_client()
    {
        HashSet<string> banned = [.. File.ReadLines(Path.Combine(Repository.Root, "src", "Zabbix.Agent.DotNet", "BannedSymbols.txt"))
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .Select(line => line.Split(';')[0])];
        Assembly client = typeof(Microsoft.Diagnostics.NETCore.Client.DiagnosticsClient).Assembly;
        Assembly package = typeof(Community.Zabbix.DotNet.ZabbixDotNetIpcClient).Assembly;

        List<string> talking = [.. client.GetExportedTypes()
            .Where(type => type.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .OfType<MethodBase>()
                .Any(member => member.GetParameters().Any(parameter => parameter.ParameterType == typeof(CancellationToken))))
            .Select(type => "T:" + type.FullName)
            .Order(StringComparer.Ordinal)];

        Assert.DoesNotContain(client.GetName().Name, package.GetReferencedAssemblies().Select(name => name.Name));
        Assert.Contains("T:Microsoft.Diagnostics.NETCore.Client.DiagnosticsClient", talking);
        Assert.Contains("T:Microsoft.Diagnostics.NETCore.Client.DiagnosticsClientConnector", talking);
        Assert.Equal([], [.. talking.Where(type => !banned.Contains(type))]);
        Assert.Contains("M:System.IO.Pipes.NamedPipeClientStream.#ctor(System.String,System.String,System.IO.Pipes.PipeDirection,System.IO.Pipes.PipeOptions)", banned);
    }

    [Fact]
    public void The_contracts_take_abstractions_only()
    {
        IReadOnlyList<string> closure = Closure("Zabbix.Abstractions");

        Assert.All(closure, name => Assert.True(
            name.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal) && (name.EndsWith(".Abstractions", StringComparison.Ordinal)
                || name is "Microsoft.Extensions.Options" or "Microsoft.Extensions.Primitives" or "Microsoft.Extensions.ObjectPool"),
            $"Zabbix.Abstractions takes {name}"));
    }

    /// <summary>
    /// The package and project ids in a library's resolved closure on any of its target frameworks, analyzers and build
    /// tasks left out. A family project appears under its package id (<c>Community.Zabbix.Wire</c>), not its folder or
    /// assembly name.
    /// </summary>
    private static List<string> Closure(string library)
    {
        using JsonDocument assets = Assets(library);
        return [.. assets.RootElement.GetProperty("targets").EnumerateObject().SelectMany(target => target.Value.EnumerateObject())
            .Select(entry => entry.Name.Split('/')[0])
            .Distinct(StringComparer.Ordinal)
            .Where(name => !name.StartsWith("Microsoft.CodeAnalysis.", StringComparison.Ordinal) && name is not "Microsoft.NET.ILLink.Tasks" and not "Microsoft.Sbom.Targets")
            .Order(StringComparer.Ordinal)];
    }

    private static List<string> FrameworkReferences(string library)
    {
        using JsonDocument assets = Assets(library);
        return [.. assets.RootElement.GetProperty("project").GetProperty("frameworks").EnumerateObject()             // each target framework
            .SelectMany(framework => framework.Value.TryGetProperty("frameworkReferences", out JsonElement references)
                ? references.EnumerateObject().Select(reference => reference.Name)
                : [])
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// What a library's compiled assembly references, read from its metadata: the assembly names, and the types it takes
    /// from <c>Community.Zabbix.Api</c>. <paramref name="library"/> is the project's folder under <c>src</c>; its assembly
    /// is named after its package, <c>Community.</c> and the folder.
    /// </summary>
    private static (List<string> Assemblies, List<string> ApiTypes) References(string library)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Community." + library + ".dll");
        Assert.True(File.Exists(path), $"{path} is missing: the test project references every library");
        using FileStream file = File.OpenRead(path);
        using var image = new PEReader(file);
        MetadataReader metadata = image.GetMetadataReader();
        List<string> assemblies = [.. metadata.AssemblyReferences.Select(handle => metadata.GetString(metadata.GetAssemblyReference(handle).Name)).Order(StringComparer.Ordinal)];
        List<string> apiTypes = [.. metadata.TypeReferences
            .Select(handle => metadata.GetTypeReference(handle))
            .Where(type => type.ResolutionScope.Kind == HandleKind.AssemblyReference
                && metadata.GetString(metadata.GetAssemblyReference((AssemblyReferenceHandle)type.ResolutionScope).Name) == "Community.Zabbix.Api")
            .Select(type => $"{metadata.GetString(type.Namespace)}.{metadata.GetString(type.Name)}")
            .Distinct()
            .Order(StringComparer.Ordinal)];
        return (assemblies, apiTypes);
    }

    private static JsonDocument Assets(string library)
    {
        string path = Path.Combine(Repository.Root, "src", library, "obj", "project.assets.json");
        Assert.True(File.Exists(path), $"{path} is missing: restore the solution first");
        return JsonDocument.Parse(File.ReadAllText(path));
    }
}
