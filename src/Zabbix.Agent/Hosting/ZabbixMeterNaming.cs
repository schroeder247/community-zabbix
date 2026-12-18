// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Globalization;

namespace Community.Zabbix.Hosting;

/// <summary>
/// The rules that make an instrument's measurements item keys, shared by every agent that answers or sends a .NET
/// instrument: the order of a key's parameters, a tag value's text, a histogram statistic's suffix, a bucket bound's text, and
/// a tag name as a discovery macro. The keys are a contract with templates, so the rules live in one place.
/// </summary>
internal static class ZabbixMeterNaming
{
    /// <summary>The name of the key that answers an instrument's series as discovery rows.</summary>
    public const string DiscoveryKeyName = "dotnet.meter.discovery";

    /// <summary>The longest item key Zabbix stores (<c>ZBX_ITEM_KEY_LEN</c>, the length of <c>items.key_</c>).</summary>
    public const int MaxKeyLength = 2048;

    /// <summary>The macros every discovery row carries before an instrument's own, which a tag's macro may not repeat.</summary>
    public static readonly FrozenSet<string> RowMacros = FrozenSet.ToFrozenSet(["{#METER}", "{#INSTRUMENT}", "{#KIND}", "{#UNIT}", "{#LE}"], StringComparer.Ordinal);

    /// <summary>
    /// The statistics a histogram can give, in the order its keys are written, with the suffix each adds to the instrument's
    /// name. <see cref="ZabbixHistogramStatistics.Buckets"/> is last, and its keys also take the bound as their first parameter.
    /// </summary>
    public static readonly ImmutableArray<(ZabbixHistogramStatistics Statistic, string Suffix)> Statistics =
    [
        (ZabbixHistogramStatistics.Count, ".count"),
        (ZabbixHistogramStatistics.Sum, ".sum"),
        (ZabbixHistogramStatistics.Minimum, ".min"),
        (ZabbixHistogramStatistics.Maximum, ".max"),
        (ZabbixHistogramStatistics.Percentile50, ".p50"),
        (ZabbixHistogramStatistics.Percentile95, ".p95"),
        (ZabbixHistogramStatistics.Percentile99, ".p99"),
        (ZabbixHistogramStatistics.Buckets, ".bucket"),
    ];

    /// <summary>
    /// The order of the tags of Microsoft's instruments, as the attribute tables of the built-in metrics reference list them: the
    /// pages <c>learn.microsoft.com/dotnet/core/diagnostics/built-in-metrics</c> links (runtime, .NET extensions, System.Net)
    /// and ASP.NET Core's (HTTP, diagnostics, security, Blazor), read at the .NET 10 view. Every instrument there with
    /// attributes is here, keyed by its name, so another library's instrument of the same semantic-conventions name gets the
    /// same order. A row changes keys, so it changes only in a reviewed edit with a changelog entry; a later edit of the pages
    /// doesn't move a key.
    /// </summary>
    public static readonly FrozenDictionary<string, string[]> DocumentedOrders = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        // System.Runtime
        ["dotnet.process.cpu.time"] = ["cpu.mode"],
        ["dotnet.gc.collections"] = ["gc.heap.generation"],
        ["dotnet.gc.last_collection.heap.size"] = ["gc.heap.generation"],
        ["dotnet.gc.last_collection.heap.fragmentation.size"] = ["gc.heap.generation"],
        ["dotnet.exceptions"] = ["error.type"],

        // Microsoft.Extensions.Diagnostics.HealthChecks, Microsoft.Extensions.Diagnostics.ResourceMonitoring
        ["dotnet.health_check.reports"] = ["dotnet.health_check.status"],
        ["dotnet.health_check.unhealthy_checks"] = ["dotnet.health_check.name", "dotnet.health_check.status"],
        ["system.network.connections"] = ["network.type", "system.network.state"],

        // System.Net.NameResolution, System.Net.Http
        ["dns.lookup.duration"] = ["dns.question.name", "error.type"],
        ["http.client.open_connections"] = ["http.connection.state", "network.protocol.version", "server.address", "server.port", "network.peer.address", "url.scheme"],
        ["http.client.connection.duration"] = ["network.protocol.version", "server.address", "server.port", "network.peer.address", "url.scheme"],
        ["http.client.request.duration"] = ["error.type", "http.request.method", "http.response.status_code", "network.protocol.version", "server.address", "server.port", "url.scheme"],
        ["http.client.request.time_in_queue"] = ["http.request.method", "network.protocol.version", "server.address", "server.port", "url.scheme"],
        ["http.client.active_requests"] = ["http.request.method", "server.address", "server.port", "url.scheme"],

        // Microsoft.AspNetCore.Hosting, .Routing, .RateLimiting, .HeaderParsing
        ["http.server.request.duration"] = ["http.route", "error.type", "http.request.method", "http.response.status_code", "network.protocol.version", "url.scheme", "aspnetcore.request.is_unhandled"],
        ["http.server.active_requests"] = ["http.request.method", "url.scheme"],
        ["aspnetcore.routing.match_attempts"] = ["aspnetcore.routing.match_status", "aspnetcore.routing.is_fallback_route", "http.route"],
        ["aspnetcore.rate_limiting.active_request_leases"] = ["aspnetcore.rate_limiting.policy"],
        ["aspnetcore.rate_limiting.request_lease.duration"] = ["aspnetcore.rate_limiting.policy"],
        ["aspnetcore.rate_limiting.queued_requests"] = ["aspnetcore.rate_limiting.policy"],
        ["aspnetcore.rate_limiting.request.time_in_queue"] = ["aspnetcore.rate_limiting.policy", "aspnetcore.rate_limiting.result"],
        ["aspnetcore.rate_limiting.requests"] = ["aspnetcore.rate_limiting.policy", "aspnetcore.rate_limiting.result"],
        ["aspnetcore.header_parsing.parse_errors"] = ["aspnetcore.header_parsing.header.name", "error.type"],
        ["aspnetcore.header_parsing.cache_accesses"] = ["aspnetcore.header_parsing.header.name", "aspnetcore.header_parsing.cache_access.type"],

        // Microsoft.AspNetCore.Server.Kestrel
        ["kestrel.active_connections"] = ["network.transport", "network.type", "server.address", "server.port"],
        ["kestrel.connection.duration"] = ["error.type", "network.protocol.name", "network.protocol.version", "network.transport", "network.type", "server.address", "server.port", "tls.protocol.version"],
        ["kestrel.rejected_connections"] = ["network.transport", "network.type", "server.address", "server.port"],
        ["kestrel.queued_connections"] = ["network.transport", "network.type", "server.address", "server.port"],
        ["kestrel.queued_requests"] = ["network.protocol.name", "network.protocol.version", "network.transport", "network.type", "server.address", "server.port"],
        ["kestrel.upgraded_connections"] = ["network.transport", "network.type", "server.address", "server.port"],
        ["kestrel.tls_handshake.duration"] = ["error.type", "network.transport", "network.type", "server.address", "server.port", "tls.protocol.version"],
        ["kestrel.active_tls_handshakes"] = ["network.transport", "network.type", "server.address", "server.port"],

        // Microsoft.AspNetCore.Http.Connections (SignalR), Microsoft.AspNetCore.Diagnostics
        ["signalr.server.connection.duration"] = ["signalr.connection.status", "signalr.transport"],
        ["signalr.server.active_connections"] = ["signalr.connection.status", "signalr.transport"],
        ["aspnetcore.diagnostics.exceptions"] = ["aspnetcore.diagnostics.exception.result", "aspnetcore.diagnostics.handler.type", "exception.type"],

        // Microsoft.AspNetCore.Authorization, Microsoft.AspNetCore.Authentication
        ["aspnetcore.authorization.attempts"] = ["user.is_authenticated", "aspnetcore.authorization.policy", "aspnetcore.authorization.result", "error.type"],
        ["aspnetcore.authentication.authenticate.duration"] = ["aspnetcore.authentication.result", "aspnetcore.authentication.scheme", "error.type"],
        ["aspnetcore.authentication.challenges"] = ["aspnetcore.authentication.scheme", "error.type"],
        ["aspnetcore.authentication.forbids"] = ["aspnetcore.authentication.scheme", "error.type"],
        ["aspnetcore.authentication.sign_ins"] = ["aspnetcore.authentication.scheme", "error.type"],
        ["aspnetcore.authentication.sign_outs"] = ["aspnetcore.authentication.scheme", "error.type"],

        // Microsoft.AspNetCore.Components, Microsoft.AspNetCore.Components.Lifecycle (Blazor)
        ["aspnetcore.components.navigate"] = ["aspnetcore.components.type", "aspnetcore.components.route"],
        ["aspnetcore.components.handle_event.duration"] = ["aspnetcore.components.type", "code.function.name", "aspnetcore.components.attribute.name", "error.type"],
        ["aspnetcore.components.update_parameters.duration"] = ["aspnetcore.components.type", "error.type"],
        ["aspnetcore.components.render_diff.duration"] = ["error.type"],
        ["aspnetcore.components.render_diff.size"] = ["error.type"],
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>
    /// The order of an instrument's key parameters: the tags <paramref name="declared"/> names, else the order the SDK carries
    /// for it, else <see langword="null"/>, the names of the tags a measurement carries, sorted.
    /// </summary>
    /// <param name="instrument">The instrument's name.</param>
    /// <param name="declared">What the application declared for it; <see langword="null"/> when nothing.</param>
    /// <returns>The tags in key order, or <see langword="null"/> for the sorted fallback.</returns>
    public static string[]? OrderOf(string instrument, ZabbixInstrumentOptions? declared)
        => declared is { Tags.Count: > 0 } ? [.. declared.Tags] : DocumentedOrders.GetValueOrDefault(instrument);

    /// <summary>
    /// A tag value's text: <see cref="Convert.ToString(object, IFormatProvider)"/> in the invariant culture, so a string is
    /// itself, a number is in invariant digits and a Boolean is <c>True</c> or <c>False</c>; <see langword="null"/> is empty. It
    /// is the text the runtime's own aggregation gives out-of-process tools for a string, an integer or a Boolean.
    /// </summary>
    /// <param name="value">The tag's value.</param>
    /// <returns>The text a key's parameter holds.</returns>
    public static string Text(object? value) => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;

    /// <summary>
    /// Writes a tag value's text into <paramref name="scratch"/> when it can without allocating (a string as it is, a
    /// Boolean, a number), the same text as <see cref="Text(object?)"/>; otherwise allocates it into <paramref name="allocated"/>.
    /// </summary>
    /// <param name="value">The tag's value.</param>
    /// <param name="scratch">Space to format into.</param>
    /// <param name="allocated">The text, when it had to be allocated.</param>
    /// <returns>The text.</returns>
    public static ReadOnlySpan<char> Text(object? value, Span<char> scratch, out string? allocated)
    {
        allocated = null;
        switch (value)
        {
            case null: return [];
            case string text: return text;
            case bool flag: return flag ? "True" : "False";
            case ISpanFormattable formattable when formattable.TryFormat(scratch, out int written, default, CultureInfo.InvariantCulture): return scratch[..written];
            default:
                allocated = Text(value);
                return allocated;
        }
    }

    /// <summary>A bucket's upper bound as a key's <c>le</c> parameter: the shortest invariant text that reads back as it, <c>+Inf</c> for the last.</summary>
    /// <param name="upper">The bound.</param>
    /// <returns>The text: within Zabbix's number syntax, which takes an exponent, and its 24-character limit.</returns>
    public static string Bound(double upper) => double.IsPositiveInfinity(upper) ? "+Inf" : upper.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>Reads a key's <c>le</c> parameter as Zabbix reads one: <c>+Inf</c> or <c>Inf</c> in any case, or a number.</summary>
    /// <param name="text">The parameter.</param>
    /// <param name="bound">The bound.</param>
    /// <returns>Whether the text is a bound.</returns>
    public static bool TryReadBound(string text, out double bound)
    {
        if (string.Equals(text, "+Inf", StringComparison.OrdinalIgnoreCase) || string.Equals(text, "Inf", StringComparison.OrdinalIgnoreCase))
        {
            bound = double.PositiveInfinity;
            return true;
        }
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out bound) && double.IsFinite(bound);
    }

    /// <summary>
    /// A tag's name as a discovery macro: ASCII letters upper-cased, digits, dots and underscores kept, any other character an
    /// underscore, so <c>server.address</c> is <c>{#SERVER.ADDRESS}</c>. Zabbix's macro characters are upper-case letters,
    /// digits, dots and underscores, and its own discovery of database columns upper-cases a name's letters the same way.
    /// </summary>
    /// <param name="tagName">The tag's name.</param>
    /// <returns>The macro, or <see langword="null"/> when the name is empty.</returns>
    public static string? Macro(string tagName)
    {
        if (string.IsNullOrEmpty(tagName)) return null;
        return string.Create(tagName.Length + 3, tagName, static (macro, name) =>
        {
            macro[0] = '{';
            macro[1] = '#';
            for (int i = 0; i < name.Length; i++)
            {
                char c = char.ToUpperInvariant(name[i]);
                macro[i + 2] = ZabbixDiscovery.IsMacroCharacter(c) ? c : '_';
            }
            macro[^1] = '}';
        });
    }

    /// <summary>An instrument's kind as discovery's <c>{#KIND}</c> writes it.</summary>
    /// <param name="kind">The kind.</param>
    /// <returns><c>counter</c>, <c>updowncounter</c>, <c>gauge</c> or <c>histogram</c>.</returns>
    public static string KindName(ZabbixInstrumentKind kind) => kind switch
    {
        ZabbixInstrumentKind.Counter => "counter",
        ZabbixInstrumentKind.UpDownCounter => "updowncounter",
        ZabbixInstrumentKind.Gauge => "gauge",
        _ => "histogram",
    };

    /// <summary>Where <paramref name="statistic"/> is in <see cref="Statistics"/>, and so in a closed series' statistics.</summary>
    /// <param name="statistic">One statistic.</param>
    /// <returns>Its index; -1 for a value that isn't one statistic.</returns>
    public static int IndexOf(ZabbixHistogramStatistics statistic)
    {
        for (int i = 0; i < Statistics.Length; i++)
        {
            if (Statistics[i].Statistic == statistic) return i;
        }
        return -1;
    }

    /// <summary>
    /// A series' discovery row: the instrument's macros, then a macro per tag with the tag's value. Every agent's discovery
    /// writes it, so <c>dotnet.meter.discovery</c> and <c>dotnet.metric.discovery</c> give the same rows.
    /// </summary>
    /// <param name="meter">The meter's name.</param>
    /// <param name="instrument">The instrument's name.</param>
    /// <param name="kind">What the instrument measures.</param>
    /// <param name="unit">Its unit.</param>
    /// <param name="names">The tag each parameter is the value of.</param>
    /// <param name="parameters">The series' key parameters.</param>
    /// <returns>The row; <see langword="null"/> when a tag's macro is empty, repeats one, or is one of the row's own.</returns>
    public static (string Macro, string? Value)[]? Row(string meter, string instrument, ZabbixInstrumentKind kind, string unit, IReadOnlyList<string> names, IReadOnlyList<string> parameters)
    {
        var row = new List<(string Macro, string? Value)>(names.Count + 4)
        {
            ("{#METER}", meter),
            ("{#INSTRUMENT}", instrument),
            ("{#KIND}", KindName(kind)),
            ("{#UNIT}", unit),
        };
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < names.Count; i++)
        {
            string? macro = Macro(names[i]);
            if (macro is null || RowMacros.Contains(macro) || !seen.Add(macro)) return null;
            row.Add((macro, parameters[i]));
        }
        return [.. row];
    }

    /// <summary>A series' rows: its <paramref name="row"/>, or for its buckets one per bound, each with the bound as <c>{#LE}</c>, the last <c>+Inf</c>.</summary>
    /// <param name="row">The series' row.</param>
    /// <param name="bounds">The histogram's bucket bounds, the last +Inf left out.</param>
    /// <param name="buckets">Whether the rows are the buckets'.</param>
    /// <returns>The rows.</returns>
    public static IEnumerable<(string Macro, string? Value)[]> Rows((string Macro, string? Value)[] row, double[]? bounds, bool buckets)
    {
        if (!buckets)
        {
            yield return row;
            yield break;
        }
        foreach (double bound in (bounds ?? []).Append(double.PositiveInfinity)) yield return [.. row, ("{#LE}", Bound(bound))];
    }

    /// <summary>Why a key names no series of an instrument: the parameters its keys take.</summary>
    /// <param name="instrument">The instrument's name.</param>
    /// <param name="names">The tags its keys take, in order; <see langword="null"/> or empty for none.</param>
    /// <param name="bucket">Whether the key is a bucket's, whose bound comes first.</param>
    /// <returns>The reason.</returns>
    public static string Unknown(string instrument, IReadOnlyList<string>? names, bool bucket)
    {
        string takes = names is null || names.Count == 0 ? "no parameters" : string.Create(CultureInfo.InvariantCulture, $"{names.Count} parameter(s): {string.Join(", ", names)}");
        return $"The instrument {instrument} has no series with these parameters; its keys take {(bucket ? "the bound, then " : string.Empty)}{takes}.";
    }

    /// <summary>Where the bucket of upper bound <paramref name="bound"/> is in a histogram's cumulative counts: the last for <c>+Inf</c>.</summary>
    /// <param name="bounds">The histogram's bucket bounds, the last +Inf left out.</param>
    /// <param name="bound">The key's bound.</param>
    /// <returns>The index; -1 when no bucket has that bound.</returns>
    public static int BucketIndex(double[]? bounds, double bound)
        => double.IsPositiveInfinity(bound) ? bounds?.Length ?? 0 : bounds is null ? -1 : Array.IndexOf(bounds, bound);

    /// <summary>Orders key parameter lists ordinally, element by element, the shorter first on a tie, as discovery rows are ordered.</summary>
    /// <param name="x">One list.</param>
    /// <param name="y">The other.</param>
    /// <returns>Their order.</returns>
    public static int CompareParameters(IReadOnlyList<string> x, IReadOnlyList<string> y)
    {
        ArgumentNullException.ThrowIfNull(x);
        ArgumentNullException.ThrowIfNull(y);
        for (int i = 0; i < Math.Min(x.Count, y.Count); i++)
        {
            int order = string.CompareOrdinal(x[i], y[i]);
            if (order != 0) return order;
        }
        return x.Count.CompareTo(y.Count);
    }

    /// <summary><see cref="CompareParameters"/>, as a comparer.</summary>
    public static IComparer<IReadOnlyList<string>> ParameterOrder { get; } = Comparer<IReadOnlyList<string>>.Create(CompareParameters);
}

/// <summary>What an instrument measures, as a key's value reads it; an observable instrument is its kind.</summary>
internal enum ZabbixInstrumentKind
{
    /// <summary>A counter: a running total.</summary>
    Counter,

    /// <summary>An up-down counter: a running total that can fall.</summary>
    UpDownCounter,

    /// <summary>A gauge: the value last recorded or observed.</summary>
    Gauge,

    /// <summary>A histogram: statistics over its measurements.</summary>
    Histogram,
}
