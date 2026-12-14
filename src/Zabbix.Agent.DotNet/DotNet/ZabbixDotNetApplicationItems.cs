// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Community.Zabbix.DotNet;

/// <summary>
/// The item provider <c>AddDotNetApplications</c> adds: the seven <c>dotnet.app.*</c> and <c>dotnet.metric*</c> keys over the
/// applications on the agent's host and its own process. The agent's container builds it from the agent's named options and
/// disposes it with the agent, which stops every session.
/// </summary>
internal sealed class ZabbixDotNetApplicationItems : ZabbixItemProvider, IAsyncDisposable, IDisposable
{
    private readonly ZabbixDotNetApplicationRegistry _registry;
    private readonly ZabbixDotNetKeys _keys;

    /// <summary>The keys over <paramref name="registry"/>, which the provider owns.</summary>
    /// <param name="registry">The applications.</param>
    public ZabbixDotNetApplicationItems(ZabbixDotNetApplicationRegistry registry)
    {
        _registry = registry;
        _keys = new ZabbixDotNetKeys(registry);
    }

    /// <inheritdoc/>
    public override IReadOnlyList<ZabbixItemDefinition> Items { get; } =
    [
        new(ZabbixDotNetKeys.Discovery, "The .NET applications on the agent's host, the agent's own process included, as discovery rows: {#DOTNET.APP}, {#DOTNET.PID}, {#DOTNET.RUNTIME}."),
        new(ZabbixDotNetKeys.Metrics, "Every measure of a .NET application, as JSON: the runtime's and its meters' instruments, each with its series. No parameter: the agent's own process."),
        new(ZabbixDotNetKeys.Info, "A .NET application's process, runtime and session, as JSON. No parameter: the agent's own process."),
        new(ZabbixDotNetKeys.Running, "Whether a .NET application of that name runs on the agent's host, read by the agent or not: 1, else 0 once it has exited or when the agent knows none of that name. An empty name: the agent's own process.") { TestKey = "dotnet.app.running[]" },
        new(ZabbixDotNetKeys.Get, "The .NET applications whose names match the first regular expression and not the second, ordered by name, each with its process, runtime and the instruments of the named meters (every meter when none is named), as a JSON array: the master of a template that discovers across applications. The meters only filter what the agent collects."),
        new(ZabbixDotNetKeys.Metric, "One measure of a .NET application: an instrument's series, a histogram's statistic by its suffix.") { TestKey = "dotnet.metric[,dotnet.gc.collections,gen0]" },
        new(ZabbixDotNetKeys.MetricDiscovery, "A .NET application's series of an instrument, or of every instrument, as discovery rows."),
    ];

    /// <summary>The provider of the agent <paramref name="agent"/>, from its container: its options, clock and loggers.</summary>
    /// <param name="agent">The agent's name: its options' name.</param>
    /// <param name="services">The agent's container.</param>
    /// <returns>The provider.</returns>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The provider owns the registry it's given and disposes it with itself; the container disposes the provider.")]
    public static ZabbixDotNetApplicationItems Create(string agent, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        var settings = new ZabbixDotNetSettings(services.GetRequiredService<IOptionsMonitor<ZabbixDotNetApplicationOptions>>().Get(agent));
        TimeProvider time = services.GetService<TimeProvider>() ?? TimeProvider.System;
        ILoggerFactory loggers = services.GetService<ILoggerFactory>() ?? NullLoggerFactory.Instance;
        ZabbixDotNetApplication own = OwnProcess(agent, loggers.CreateLogger<ZabbixDotNetApplicationRegistry>());
        var registry = new ZabbixDotNetApplicationRegistry(agent, settings, own, time, loggers, ZabbixDotNetEndpointScanner.ForThisProcess(),
            new ZabbixDotNetIpcProbe(time, TimeSpan.FromSeconds(1)), new ZabbixDotNetEventPipeSessions(time));
        return new ZabbixDotNetApplicationItems(registry);
    }

    /// <summary>The agent's own process, named as any application is: its <c>OTEL_SERVICE_NAME</c>, else its entry assembly's name.</summary>
    /// <param name="agent">The agent's name, for the event of an unusable service name.</param>
    /// <param name="logger">Where that event goes.</param>
    /// <returns>The application.</returns>
    internal static ZabbixDotNetApplication OwnProcess(string agent, ILogger logger)
    {
        string? service = Environment.GetEnvironmentVariable(ZabbixDotNetIpcClient.ServiceNameVariable);
        string entry = Assembly.GetEntryAssembly()?.GetName().Name ?? string.Empty;
        string description = RuntimeInformation.FrameworkDescription;
        var info = new ZabbixDotNetProcessInfo(Environment.ProcessId, Guid.Empty, Environment.CommandLine, OperatingSystemName(), ArchitectureName(RuntimeInformation.ProcessArchitecture),
            entry, description.StartsWith(".NET ", StringComparison.Ordinal) ? description[".NET ".Length..] : description, RuntimeInformation.RuntimeIdentifier);
        (string name, string? serviceName, bool unusable) = ZabbixDotNetNaming.Choose(new ZabbixDotNetServiceName(service is not null, service), entry, info.CommandLine, Environment.ProcessId);
        if (unusable) DotNetLog.DotNetServiceNameUnusable(logger, agent, Environment.ProcessId, name);
        return ZabbixDotNetApplication.Own(name, serviceName, info);
    }

    /// <inheritdoc/>
    public override ValueTask<ZabbixAgentAnswer> GetValueAsync(ZabbixItemKey key, CancellationToken cancellationToken = default) => _keys.AnswerAsync(key, cancellationToken);

    /// <summary>Stops every session and the own process's listener.</summary>
    /// <returns>A task that completes when they have stopped.</returns>
    public ValueTask DisposeAsync() => _registry.DisposeAsync();

    /// <summary>Tells the sessions to stop, for a container disposed synchronously; their stops finish on their own.</summary>
    public void Dispose()
    {
        ValueTask stopping = _registry.DisposeAsync();
        if (!stopping.IsCompletedSuccessfully) _ = stopping.AsTask();
    }

    // As the diagnostics protocol names an operating system: macOS, Windows, Linux, else Unknown.
    private static string OperatingSystemName()
        => OperatingSystem.IsMacOS() ? "macOS" : OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsLinux() ? "Linux" : "Unknown";

    // As the diagnostics protocol names an architecture: x86, x64, arm32, arm64, else Unknown.
    private static string ArchitectureName(Architecture architecture) => architecture switch
    {
        Architecture.X86 => "x86",
        Architecture.X64 => "x64",
        Architecture.Arm => "arm32",
        Architecture.Arm64 => "arm64",
        _ => "Unknown",
    };
}
