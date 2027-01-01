// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Microsoft.Extensions.Logging;

namespace Community.Zabbix.DotNet;

/// <summary>
/// Provides the .NET applications package's log events, block 8000–8999 (docs/design/decisions.md, "Each package owns a block
/// of event ids"):
/// <list type="bullet">
/// <item><c>80xx</c> the scan of the diagnostics ports, the probes and the applications' names;</item>
/// <item><c>81xx</c> an application's session: attach, detach, failures, sharing with other tools, the runtime's reports, the
/// sweep that stops idle ones;</item>
/// <item><c>82xx</c> an application's measures: keys, limits, discovery macros, meters a runtime can't read.</item>
/// </list>
/// An application's name and process id are logged, never a tag value, an environment value or a command line. The agent's own
/// process logs through its meter listener's events (3011–3019).
/// </summary>
internal static partial class DotNetLog
{
    // ----- 80xx: discovery and names ------------------------------------------------------------------------------------

    /// <summary>A scan of the temporary directory (or the pipe namespace) found the diagnostics ports there.</summary>
    [LoggerMessage(EventId = 8000, Level = LogLevel.Debug, Message = "Agent {Agent} found {Count} .NET diagnostics port(s) in {Directory}")]
    public static partial void DotNetEndpointsScanned(ILogger logger, string agent, int count, string directory);

    /// <summary>The directory couldn't be listed: <c>dotnet.app.discovery</c> isn't supported until it can. Sampled: the 1st, 10th, 100th, ….</summary>
    [LoggerMessage(EventId = 8001, Level = LogLevel.Warning, Message = "Agent {Agent} can't list the diagnostics ports in {Directory}")]
    public static partial void DotNetScanFailed(ILogger logger, string agent, string directory, Exception exception);

    /// <summary>A process is not an application the agent reads: older than .NET 6, not answering yet, filtered out, or answering for another process.</summary>
    [LoggerMessage(EventId = 8002, Level = LogLevel.Debug, Message = "Agent {Agent} leaves process {ProcessId} out: {Reason}")]
    public static partial void DotNetProcessSkipped(ILogger logger, string agent, int processId, string reason);

    /// <summary>A process's port didn't answer the process commands: a stale port a crashed process left, or one too busy. Once per endpoint.</summary>
    [LoggerMessage(EventId = 8003, Level = LogLevel.Warning, Message = "Agent {Agent}: process {ProcessId} didn't answer the process commands; the agent asks again at later scans, less often each time")]
    public static partial void DotNetProbeFailed(ILogger logger, string agent, int processId, Exception exception);

    /// <summary>A process's <c>OTEL_SERVICE_NAME</c> can't name an item; the value is never logged. Once per application.</summary>
    [LoggerMessage(EventId = 8004, Level = LogLevel.Warning, Message = "Agent {Agent}: process {ProcessId}'s OTEL_SERVICE_NAME can't name an application; it is {Application}")]
    public static partial void DotNetServiceNameUnusable(ILogger logger, string agent, int processId, string application);

    /// <summary>A running application holds a process's name, so the process is named with its id. Once per application.</summary>
    [LoggerMessage(EventId = 8005, Level = LogLevel.Warning, Message = "Agent {Agent}: {Name} names a running application already; process {ProcessId} is {Application}")]
    public static partial void DotNetApplicationNameTaken(ILogger logger, string agent, string name, int processId, string application);

    /// <summary>More applications than <c>MaxApplications</c>: this one is left out of discovery and isn't read. Once per application.</summary>
    [LoggerMessage(EventId = 8006, Level = LogLevel.Warning, Message = "Agent {Agent} reads {Limit} applications, its limit; {Application} (process {ProcessId}) is left out")]
    public static partial void DotNetApplicationLimitReached(ILogger logger, string agent, int limit, string application, int processId);

    /// <summary>
    /// A port named for a process is held by another process, planted or not the runtime's: a socket whose peer is another
    /// process on Linux and macOS, a pipe another process serves on Windows. The agent sends it nothing, and asks again at
    /// later scans, less often each time. Once per port.
    /// </summary>
    [LoggerMessage(EventId = 8007, Level = LogLevel.Warning, Message = "Agent {Agent}: the diagnostics port named for process {ProcessId} is held by process {Holder}; the agent leaves it out")]
    public static partial void DotNetPortHeldByAnother(ILogger logger, string agent, int processId, int holder);

    // ----- 81xx: sessions -----------------------------------------------------------------------------------------------

    /// <summary>The agent started reading an application, once per attach: from its session, or in-process for its own.</summary>
    [LoggerMessage(EventId = 8100, Level = LogLevel.Information, Message = "Agent {Agent} reads {Application} (process {ProcessId}, .NET {Runtime}) from its {Source}")]
    public static partial void DotNetApplicationAttached(ILogger logger, string agent, string application, int processId, string runtime, string source);

    /// <summary>The agent stopped reading an application: its process exited, no key named it for an hour, or the agent stopped.</summary>
    [LoggerMessage(EventId = 8101, Level = LogLevel.Information, Message = "Agent {Agent} stopped reading {Application} (process {ProcessId}): {Reason}")]
    public static partial void DotNetApplicationDetached(ILogger logger, string agent, string application, int processId, string reason);

    /// <summary>A session ended or didn't start while the process still answers: it reconnects. Sampled: the 1st, 10th, 100th, ….</summary>
    [LoggerMessage(EventId = 8102, Level = LogLevel.Warning, Message = "Agent {Agent} lost its session with {Application} (process {ProcessId}); it reconnects in {DelaySeconds} s")]
    public static partial void DotNetSessionFailed(ILogger logger, string agent, string application, int processId, double delaySeconds, Exception? exception);

    /// <summary>Another tool's shared metrics session has other settings: the agent reads what that session publishes. Once per session.</summary>
    [LoggerMessage(EventId = 8103, Level = LogLevel.Warning, Message = "Agent {Agent}: another tool reads {Application}'s meters every {Interval} s with limits {MaxHistograms} and {MaxTimeSeries}; the agent reads them at that pace")]
    public static partial void DotNetMetricsSessionShared(ILogger logger, string agent, string application, string interval, string maxHistograms, string maxTimeSeries);

    /// <summary>Another tool holds the metrics event source, which this runtime lets one reader read: only the runtime's counters are read. Once per session.</summary>
    [LoggerMessage(EventId = 8104, Level = LogLevel.Warning, Message = "Agent {Agent}: another tool holds {Application}'s meters, which .NET {Runtime} lets one reader read; only the runtime's counters are read")]
    public static partial void DotNetMetricsSessionTaken(ILogger logger, string agent, string application, string runtime);

    /// <summary>The runtime reached the series or histograms it tracks for the session. Once per session and limit.</summary>
    [LoggerMessage(EventId = 8105, Level = LogLevel.Warning, Message = "Agent {Agent}: {Application}'s runtime tracks at most {Limit} {What}; the rest aren't reported (raise {Option}, at a cost in the application's memory)")]
    public static partial void DotNetRuntimeLimitReached(ILogger logger, string agent, string application, int limit, string what, string option);

    /// <summary>The runtime reported an error while measuring, in its own words (peer text). Sampled: the 1st, 10th, 100th, ….</summary>
    [LoggerMessage(EventId = 8106, Level = LogLevel.Warning, Message = "Agent {Agent}: {Application}'s runtime reported an error while measuring: {Error}")]
    public static partial void DotNetApplicationError(ILogger logger, string agent, string application, [ZabbixPeerText] string error);

    /// <summary>The session's buffer in the application overflowed while the agent wasn't reading.</summary>
    [LoggerMessage(EventId = 8107, Level = LogLevel.Debug, Message = "Agent {Agent}: the session with {Application} lost {Count} event(s)")]
    public static partial void DotNetEventsLost(ILogger logger, string agent, string application, int count);

    /// <summary>
    /// The minute's sweep (idle sessions and listeners stopped, the hourly retries, the exited applications forgotten) failed:
    /// a timer's callback that threw would end the process, so the failure is logged and the next sweep runs a minute on.
    /// </summary>
    [LoggerMessage(EventId = 8108, Level = LogLevel.Warning, Message = "Agent {Agent}'s sweep of the .NET applications failed; the next one runs a minute on")]
    public static partial void DotNetSweepFailed(ILogger logger, string agent, Exception exception);

    // ----- 82xx: measures -----------------------------------------------------------------------------------------------

    /// <summary>An instrument's series can't make item keys: they are left out. Once per instrument.</summary>
    [LoggerMessage(EventId = 8200, Level = LogLevel.Warning, Message = "Agent {Agent}: instrument {Instrument} of {Application} has a name or tag values an item key can't hold; those series are left out")]
    public static partial void DotNetInstrumentKeyInvalid(ILogger logger, string agent, string instrument, string application);

    /// <summary>An instrument made as many series as its limit allows. Once per instrument.</summary>
    [LoggerMessage(EventId = 8201, Level = LogLevel.Warning, Message = "Agent {Agent}: instrument {Instrument} of {Application} has made {Limit} series, its limit; series with other tag values are dropped")]
    public static partial void DotNetSeriesLimitReached(ILogger logger, string agent, string instrument, string application, int limit);

    /// <summary>Two meters publish an instrument of one name, and a key doesn't carry its meter: the second is left out. Once per instrument.</summary>
    [LoggerMessage(EventId = 8202, Level = LogLevel.Warning, Message = "Agent {Agent}: instrument {Instrument} of meter {Meter} in {Application} makes keys instrument {Other} of meter {OtherMeter} makes; it is left out")]
    public static partial void DotNetInstrumentKeyTaken(ILogger logger, string agent, string instrument, string meter, string application, string other, string otherMeter);

    /// <summary>An instrument's tags don't make distinct discovery macros. Once per instrument.</summary>
    [LoggerMessage(EventId = 8203, Level = LogLevel.Warning, Message = "Agent {Agent}: the tags of instrument {Instrument} of {Application} don't make distinct discovery macros; it is left out of dotnet.metric.discovery")]
    public static partial void DotNetMacrosClash(ILogger logger, string agent, string instrument, string application);

    /// <summary>A meter prefix (<c>Orders.*</c>) asked of a runtime before .NET 9, which reads whole meter names only. Once per application and meter.</summary>
    [LoggerMessage(EventId = 8204, Level = LogLevel.Warning, Message = "Agent {Agent}: {Application} runs .NET {Runtime}, which reads whole meter names only; {Meter} isn't read")]
    public static partial void DotNetMeterPrefixUnsupported(ILogger logger, string agent, string application, string runtime, string meter);

    /// <summary>
    /// An application's session reported more series, instruments or event counters than the agent keeps for one session:
    /// <c>MaxTimeSeries</c> series and as many instruments, and 64 event counters. The rest are dropped. Once per session and limit.
    /// </summary>
    [LoggerMessage(EventId = 8205, Level = LogLevel.Warning, Message = "Agent {Agent}: {Application}'s session reported more than {Limit} {What}, the most the agent keeps; the rest are dropped")]
    public static partial void DotNetSessionLimitReached(ILogger logger, string agent, string application, int limit, string what);
}
