// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Buffers;
using System.ComponentModel.DataAnnotations;
using Community.Zabbix.DotNet;
using Microsoft.Extensions.Options;

namespace Community.Zabbix;

/// <summary>
/// Represents how an agent answers for the .NET applications on its host: which applications, which meters beside the
/// default ones, how many series an attached application's runtime tracks (<see cref="MaxHistograms"/>,
/// <see cref="MaxTimeSeries"/>), how their instruments become items (<see cref="Meters"/>, the same options an agent's own
/// meters take), and whether a command line is reported. <c>ConfigureDotNetApplications</c> sets it, and
/// <c>AddDotNetApplications(IConfiguration)</c> binds it.
/// </summary>
/// <remarks>
/// The options are read once, when the agent is built: a reload of the configuration doesn't reconfigure the applications
/// the agent reads.
/// </remarks>
/// <example>
/// <code language="csharp">
/// builder.AddDotNetApplications("orders-*").ConfigureDotNetApplications(dotnet =&gt;
/// {
///     dotnet.MeterNames.Add("Orders");
///     dotnet.Meters.Instruments["orders.placed"] = new() { Tags = { "region", "status" } };
/// });
/// </code>
/// </example>
public sealed class ZabbixDotNetApplicationOptions : IValidatableObject
{
    // What would split the runtime's Metrics argument (its separators are \r, \n, comma and semicolon), name an instrument
    // after a meter (a backslash), or quote the argument (a quote).
    private static readonly SearchValues<char> s_meterSeparators = SearchValues.Create(",;\\\"\r\n");

    /// <summary>
    /// Gets the applications the agent answers for, by name: a name, ignoring case, or a pattern with one <c>*</c> for any
    /// text. Empty: every application. One the filter leaves out is never read: <c>dotnet.app.running</c> still answers
    /// <c>1</c> while it runs, and its other keys say the filter leaves it out.
    /// </summary>
    public IList<string> Applications { get; } = [];

    /// <summary>
    /// Gets or sets how many applications the agent reads at once, its own process not counted: 50 by default.
    /// <c>dotnet.app.discovery</c> and <c>dotnet.app.get</c> list no more.
    /// </summary>
    [Range(1, 1000)]
    public int MaxApplications { get; set; } = 50;

    /// <summary>
    /// Gets or sets how many histogram series an attached application's runtime tracks for the agent: 20 by default, as
    /// dotnet-monitor has it, and at most 1000. Every series of every histogram the agent reads takes one, across every meter,
    /// first come first served, and the runtime never frees one; a series past the limit isn't reported at all. More reads more
    /// of ASP.NET Core's routes, at a cost to the application: the runtime allocates an array of 4096 references, 32 KB in a
    /// 64-bit process, for each histogram series every interval, so 1000 is about 32 MB an interval. A histogram's series is
    /// also one of <see cref="MaxTimeSeries"/>, which must be at least this.
    /// </summary>
    /// <remarks>
    /// From .NET 8 the runtime keeps one aggregation for every tool that reads its meters, and a tool joins it only with the
    /// same interval and limits. With limits other than another tool's, such as dotnet-monitor's 20 and 1000, the agent and
    /// that tool can't share it: whichever starts second reads what the first publishes, at the first one's pace and limits.
    /// The agent's own process is read in-process, without these limits.
    /// </remarks>
    [Range(1, 1000)]
    public int MaxHistograms { get; set; } = ZabbixDotNetSessionPlan.DefaultMaxHistograms;

    /// <summary>
    /// Gets or sets how many series an attached application's runtime tracks for the agent, histograms' included: 1000 by
    /// default, as dotnet-monitor and dotnet-counters have it, and at most 100,000. Every series of every instrument the agent
    /// reads takes one, first come first served, and the runtime never frees one. A counter's series holds up to eight 64-byte
    /// cells in the application, so 100,000 series can hold about 50 MB of it. See <see cref="MaxHistograms"/> for what a value
    /// other than another tool's costs. The agent keeps no more of a session itself: as many series, and as many instruments,
    /// whatever the runtime reports; past either, what's new is dropped with one warning a session.
    /// </summary>
    [Range(1, 100_000)]
    public int MaxTimeSeries { get; set; } = ZabbixDotNetSessionPlan.DefaultMaxTimeSeries;

    /// <summary>
    /// Gets or sets whether the agent reads the meters every application gets: the runtime's (<c>System.Runtime</c>, or its
    /// event counters before .NET 9), ASP.NET Core's <c>Microsoft.AspNetCore.Hosting</c> and
    /// <c>Microsoft.AspNetCore.Server.Kestrel</c>, and HttpClient's <c>System.Net.Http</c>. <see langword="true"/> by default.
    /// </summary>
    public bool IncludeDefaultMeters { get; set; } = true;

    /// <summary>
    /// Gets the other meters the agent reads, by name, ignoring case; a name that ends with <c>*</c> is a prefix, which an
    /// application on .NET 9 or later can be asked for. <c>System.Runtime</c> here reads the runtime alone when
    /// <see cref="IncludeDefaultMeters"/> is off.
    /// </summary>
    public IList<string> MeterNames { get; } = [];

    /// <summary>
    /// Gets or sets how the applications' instruments become items: how often a runtime reports them, in whole seconds (10
    /// by default here), how many series an instrument may make, what a histogram gives, and the order of named instruments'
    /// tags. An attached application's runtime gives a histogram's percentiles, and from .NET 8 its count and sum; the least,
    /// the greatest and the buckets only the agent's own process gives.
    /// </summary>
    [ValidateObjectMembers(typeof(ZabbixMeterOptionsValidator))]
    public ZabbixMeterOptions Meters { get; set; } = new() { Interval = TimeSpan.FromSeconds(10) };

    /// <summary>
    /// Gets or sets whether <c>dotnet.app.info</c> reports an application's command line, which can carry secrets:
    /// <see langword="false"/> by default.
    /// </summary>
    public bool IncludeCommandLine { get; set; }

    IEnumerable<ValidationResult> IValidatableObject.Validate(ValidationContext validationContext)
    {
        if (Meters is null)
        {
            yield return new ValidationResult("Meters is required.", [nameof(Meters)]);
        }
        else if (Meters.Interval.Ticks % TimeSpan.TicksPerSecond != 0)
        {
            // Both of the runtime's interval arguments are parsed in the application's own culture, where 0.5 can read as 5.
            yield return new ValidationResult($"Meters.Interval is whole seconds, as an application's runtime reads it; it is {Meters.Interval}.", [nameof(Meters)]);
        }
        if (MaxHistograms > MaxTimeSeries)
        {
            // The runtime counts a histogram's series against both limits, so it would never read more histograms than series.
            yield return new ValidationResult($"MaxHistograms ({MaxHistograms}) is more than MaxTimeSeries ({MaxTimeSeries}): a histogram's series is also a series, so the runtime never reads more histogram series than MaxTimeSeries.",
                [nameof(MaxHistograms), nameof(MaxTimeSeries)]);
        }
        foreach (string application in Applications)
        {
            if (string.IsNullOrWhiteSpace(application))
                yield return new ValidationResult("Applications names an empty application.", [nameof(Applications)]);
            else if (application.AsSpan().Count('*') > 1)
                yield return new ValidationResult($"Applications: '{application}' holds more than one '*'.", [nameof(Applications)]);
        }
        foreach (string meter in MeterNames)
        {
            if (string.IsNullOrWhiteSpace(meter))
                yield return new ValidationResult("MeterNames names an empty meter.", [nameof(MeterNames)]);
            else if (meter.AsSpan(0, meter.Length - 1).Contains('*'))
                yield return new ValidationResult($"MeterNames: '{meter}' holds a '*' before its end; a prefix ends with its one '*'.", [nameof(MeterNames)]);
            else if (meter.AsSpan().IndexOfAny(s_meterSeparators) >= 0)
                yield return new ValidationResult($"MeterNames: '{meter}' holds a comma, a semicolon, a backslash, a quote or a line break, which split or quote the runtime's list of meters.", [nameof(MeterNames)]);
        }
    }
}

/// <summary>The generated validator for <see cref="ZabbixDotNetApplicationOptions"/>: the ranges, the meters' own rules, then the options' own.</summary>
[OptionsValidator]
internal sealed partial class ZabbixDotNetApplicationOptionsValidator : IValidateOptions<ZabbixDotNetApplicationOptions>
{
}
