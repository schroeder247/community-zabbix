// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Community.Zabbix.Otlp;

/// <summary>
/// The process's exporters: the OpenTelemetry SDK composed in a container of its own (the tracer, meter and logger
/// providers over the module's sources, OTLP), started when built — no host starts them, and resolving is starting.
/// </summary>
/// <remarks>
/// This assembly and the OpenTelemetry SDK load in the module's own load context (docs/adr/0028-module-load-context.md), so
/// its members take and return only what the module shares with the default context: the container and the logger factory
/// are Microsoft.Extensions types, and the rest are the BCL's. The module leases one instance per process
/// (<c>ZabbixModuleTelemetry</c>).
/// </remarks>
internal sealed class ZabbixOtlpExporters : IDisposable
{
    /// <summary>
    /// How long a flush of the three providers may take together: the OTLP exporter's own default request timeout
    /// (<c>OTEL_EXPORTER_OTLP_TIMEOUT</c>, 10 s), so a flush that a live collector answers is never cut short.
    /// </summary>
    internal static readonly TimeSpan s_flushDeadline = TimeSpan.FromSeconds(10);

    private readonly ServiceProvider _services;
    private readonly TimeSpan _flushDeadline;
    private readonly TimeProvider _time;

    /// <summary>Starts the exporters <paramref name="services"/> composes.</summary>
    /// <param name="services">A container with <c>AddOpenTelemetry</c> in it.</param>
    /// <param name="flushDeadline">How long one <see cref="Flush"/> may take; <see cref="s_flushDeadline"/> when omitted.</param>
    /// <param name="time">The clock the deadline runs on; the system's when omitted (the exporters serve every runspace).</param>
    public ZabbixOtlpExporters(ServiceProvider services, TimeSpan? flushDeadline = null, TimeProvider? time = null)
    {
        _services = services;
        _flushDeadline = flushDeadline ?? s_flushDeadline;
        _time = time ?? TimeProvider.System;
        _ = services.GetService<TracerProvider>();
        _ = services.GetService<MeterProvider>();
        _ = services.GetService<LoggerProvider>();
        Loggers = services.GetRequiredService<ILoggerFactory>();
    }

    /// <summary>The factory whose provider exports: a connection's logs are forwarded to it.</summary>
    public ILoggerFactory Loggers { get; }

    /// <summary>Composes and starts the exporters of the sources and meters <paramref name="subscription"/> names.</summary>
    /// <param name="serviceName">The service name exported when <c>OTEL_SERVICE_NAME</c> does not name one.</param>
    /// <param name="subscription">The sources and meters exported (a name or a wildcard, as <c>AddSource</c> takes it).</param>
    /// <param name="settings">
    /// <c>OTEL_*</c> settings that take the place of the environment's, by their variable names
    /// (<c>Enable-ZbxTelemetry</c>'s endpoint, protocol, headers and service name); empty to read the environment alone.
    /// </param>
    public static ZabbixOtlpExporters Create(string serviceName, string subscription, IReadOnlyDictionary<string, string?> settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        // The exported level is configuration, not code: Information unless Logging__LogLevel__* says otherwise. The
        // OpenTelemetry SDK reads its OTEL_* settings from the container's IConfiguration when it holds one, so the
        // settings a command gave override the environment's without writing the process's environment.
        IConfiguration configuration = new ConfigurationBuilder()
            .AddEnvironmentVariables()
            .AddInMemoryCollection(settings)
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton(configuration);
        services.AddLogging(logging => logging
            .SetMinimumLevel(LogLevel.Information)
            .AddConfiguration(configuration.GetSection("Logging")));
        services.AddOpenTelemetry()
            .ConfigureResource(resource =>
            {
                if (string.IsNullOrWhiteSpace(configuration["OTEL_SERVICE_NAME"])) resource.AddService(serviceName);
            })
            .WithTracing(tracing => tracing.AddSource(subscription))
            .WithMetrics(metrics => metrics.AddMeter(subscription))
            .WithLogging()
            .UseOtlpExporter();
        return new ZabbixOtlpExporters(services.BuildServiceProvider());
    }

    /// <summary>
    /// Exports what is pending. Disposing the container alone exports the pending traces and metrics but not the
    /// pending log batch (OpenTelemetry 1.18.0); flushing the three providers first exports all three
    /// (ProcessTests.Otlp_export_follows_the_endpoint_set_at_import). The three flushes share one deadline
    /// (<see cref="s_flushDeadline"/> by default), each given what the ones before it left: <c>ForceFlush()</c>'s default is
    /// <see cref="Timeout.Infinite"/>, and this runs on the thread that drops a connection's lease — the pipeline
    /// thread of <c>Disconnect-ZbxServer</c> or of a closing runspace — so a collector that never answers holds the
    /// prompt for one deadline, not one per provider.
    /// </summary>
    public void Flush()
    {
        long started = _time.GetTimestamp();
        int Remaining() => (int)Math.Max(0, (_flushDeadline - _time.GetElapsedTime(started)).TotalMilliseconds);
        _services.GetService<LoggerProvider>()?.ForceFlush(Remaining());
        _services.GetService<TracerProvider>()?.ForceFlush(Remaining());
        _services.GetService<MeterProvider>()?.ForceFlush(Remaining());
    }

    public void Dispose()
    {
        Flush();
        _services.Dispose();
    }
}
