// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;

namespace Community.Zabbix.DotNet;

/// <summary>
/// What one application's session enables, by its runtime's major version and the options
/// (docs/adr/0016-dotnet-application-monitoring.md, "Collection"):
/// <list type="bullet">
/// <item>.NET 9 and later: <c>System.Runtime</c> for its one-shot events only (its switches and processor count), and the
/// metrics event source, shared, for the runtime's meter, the default meters and the others; no stack walks.</item>
/// <item>.NET 8: the runtime's event counters at the interval, and the metrics event source, shared, for the default meters and
/// the others; stack walks on, as the runtime requires before .NET 9.</item>
/// <item>.NET 6 and 7: the runtime's event counters, and the metrics event source, unshared, only when the options name other
/// meters: it allows one reader, and the default meters don't exist before .NET 8.</item>
/// </list>
/// The session takes no rundown and a 16 MB buffer in the application, as dotnet-monitor's metrics session takes no rundown,
/// and every provider is enabled at the informational level; <c>ZabbixDotNetIpcClient.CollectTracingRequest</c> writes it.
/// The runtime parses both intervals in its own culture, so they are whole seconds.
/// </summary>
/// <param name="RuntimeMajor">The runtime's major version.</param>
/// <param name="Providers">The providers to enable.</param>
/// <param name="Stackwalk">Whether the session asks for stack walks, which a runtime before .NET 9 can't turn off.</param>
/// <param name="Filter">What tells the agent's own events from another tool's.</param>
/// <param name="Counters">Whether the runtime's event counters are enabled.</param>
/// <param name="Metrics">Whether the metrics event source is enabled.</param>
/// <param name="Unread">Meter prefixes a runtime before .NET 9 can't be asked for, which the session leaves out.</param>
internal sealed record ZabbixDotNetSessionPlan(int RuntimeMajor, IReadOnlyList<ZabbixDotNetProviderPlan> Providers, bool Stackwalk, ZabbixDotNetSessionFilter Filter,
    bool Counters, bool Metrics, IReadOnlyList<string> Unread)
{
    /// <summary>The buffer the session takes in the application: a stalled agent costs the application no more.</summary>
    public const uint BufferMegabytes = 16;

    /// <summary><c>System.Runtime</c>'s keywords: its switches (0x1) and, from .NET 7, its processor count (0x2).</summary>
    public const long AppContextKeyword = 0x1;

    /// <summary>The processor count's keyword, from .NET 7.</summary>
    public const long ProcessorCountKeyword = 0x2;

    /// <summary>The metrics event source's keyword for the values it publishes.</summary>
    public const long TimeSeriesValuesKeyword = 0x2;

    /// <summary>How many series the runtime tracks for the session unless the options say otherwise: dotnet-monitor's and dotnet-counters' default.</summary>
    public const int DefaultMaxTimeSeries = 1000;

    /// <summary>How many histogram series the runtime tracks for the session unless the options say otherwise: dotnet-monitor's default.</summary>
    public const int DefaultMaxHistograms = 20;

    /// <summary>Where the values come from, as <c>dotnet.app.info</c>'s <c>metrics.from</c> says it.</summary>
    public string From => (Metrics, Counters) switch
    {
        (true, true) => "meters+eventcounters",
        (true, false) => "meters",
        _ => "eventcounters",
    };

    /// <summary>The plan for a runtime of <paramref name="major"/>.</summary>
    /// <param name="major">The runtime's major version.</param>
    /// <param name="settings">The options.</param>
    /// <param name="countersForced">
    /// Whether a runtime from .NET 9 is read from its event counters too: another tool's shared session runs with other
    /// settings and may not publish the runtime's meter.
    /// </param>
    /// <returns>The plan.</returns>
    public static ZabbixDotNetSessionPlan For(int major, ZabbixDotNetSettings settings, bool countersForced)
    {
        ArgumentNullException.ThrowIfNull(settings);
        bool modern = major >= 9;
        bool counters = settings.ReadsRuntime && (!modern || countersForced);
        var meters = new List<string>();
        var unread = new List<string>();
        if (modern && settings.ReadsRuntime) meters.Add(ZabbixDotNetSettings.RuntimeMeter);
        if (major >= 8 && settings.IncludeDefaultMeters) meters.AddRange(ZabbixDotNetSettings.DefaultMeters);
        foreach (string name in settings.MeterNames)
        {
            if (!modern && string.Equals(name, ZabbixDotNetSettings.RuntimeMeter, StringComparison.OrdinalIgnoreCase)) continue;  // its counters serve it
            if (!modern && name.EndsWith('*'))
            {
                unread.Add(name);
                continue;
            }
            if (!meters.Contains(name, StringComparer.OrdinalIgnoreCase)) meters.Add(name);
        }

        var providers = new List<ZabbixDotNetProviderPlan>();
        var runtimeArguments = new Dictionary<string, string>(StringComparer.Ordinal);
        if (counters) runtimeArguments["EventCounterIntervalSec"] = settings.IntervalSeconds;
        providers.Add(new ZabbixDotNetProviderPlan(ZabbixDotNetMeterEvents.RuntimeProvider, major >= 7 ? AppContextKeyword | ProcessorCountKeyword : AppContextKeyword, runtimeArguments));

        bool shared = major >= 8;
        string sessionId = shared ? ZabbixDotNetMeterEvents.SharedSessionId : Guid.NewGuid().ToString();
        string? clientId = shared ? Guid.NewGuid().ToString() : null;
        bool metrics = meters.Count > 0;
        if (metrics)
        {
            var arguments = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["SessionId"] = sessionId,
                ["Metrics"] = string.Join(',', meters),
                ["RefreshInterval"] = settings.IntervalSeconds,
                ["MaxTimeSeries"] = settings.MaxTimeSeries.ToString(CultureInfo.InvariantCulture),
                ["MaxHistograms"] = settings.MaxHistograms.ToString(CultureInfo.InvariantCulture),
            };
            if (clientId is not null) arguments["ClientId"] = clientId;
            providers.Add(new ZabbixDotNetProviderPlan(ZabbixDotNetMeterEvents.MetricsProvider, TimeSeriesValuesKeyword, arguments));
        }
        return new ZabbixDotNetSessionPlan(major, providers, Stackwalk: !modern, new ZabbixDotNetSessionFilter(sessionId, clientId, meters), counters, metrics, unread);
    }
}

/// <summary>One provider of a session's plan: its name, keywords and arguments.</summary>
/// <param name="Name">The provider's name.</param>
/// <param name="Keywords">The keywords to enable.</param>
/// <param name="Arguments">The provider's arguments; empty for none.</param>
internal sealed record ZabbixDotNetProviderPlan(string Name, long Keywords, IReadOnlyDictionary<string, string> Arguments);
