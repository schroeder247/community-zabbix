// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Buffers;
using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace Community.Zabbix;

/// <summary>
/// Represents how an agent answers for the .NET applications on its host: which applications, which meters beside the
/// default ones, how their instruments become items (<see cref="Meters"/>, the same options an agent's own meters take), and
/// whether a command line is reported. <c>ConfigureDotNetApplications</c> sets it, and <c>AddDotNetApplications(IConfiguration)</c>
/// binds it.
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
    /// text. Empty: every application.
    /// </summary>
    public IList<string> Applications { get; } = [];

    /// <summary>
    /// Gets or sets how many applications the agent reads at once, its own process not counted: 50 by default.
    /// <c>dotnet.app.discovery</c> lists no more.
    /// </summary>
    [Range(1, 1000)]
    public int MaxApplications { get; set; } = 50;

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
