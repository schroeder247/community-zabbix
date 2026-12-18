// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Community.Zabbix.Items;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace Community.Zabbix.Hosting;

/// <summary>
/// The one <see cref="IHealthCheckPublisher"/> an agent's <c>AddHealthReports()</c> registers in a container. The host's
/// publisher service hands it the application's report on the schedule <see cref="HealthCheckPublisherOptions"/> sets; it
/// keeps the last one, which the active and passive agents answer from, and passes each one to every push agent reading it.
/// </summary>
/// <remarks>
/// A check's description and exception text can carry a connection string, so no key carries them: a key holds a status, a
/// duration, a name and tags.
/// </remarks>
internal sealed class ZabbixHealthReportPublisher : IHealthCheckPublisher
{
    /// <summary>The overall status with no parameter, a check's with its name.</summary>
    internal const string StatusKey = "dotnet.health.status";

    /// <summary>A check's duration in seconds.</summary>
    internal const string DurationKey = "dotnet.health.duration";

    /// <summary>The report as JSON, the master of a template's dependent items.</summary>
    internal const string ReportKey = "dotnet.health.report";

    /// <summary>A discovery row per check: <c>{#NAME}</c>, <c>{#TAGS}</c>.</summary>
    internal const string DiscoveryKey = "dotnet.health.discovery";

    /// <summary>What every key answers until the host's publisher service has run the checks once.</summary>
    internal const string NoReport = "No health report yet: the host's health check publisher hasn't run the checks.";

    private static readonly TimeSpan s_rediscovery = TimeSpan.FromHours(1);

    private readonly Lock _gate = new();
    private readonly List<ChannelWriter<HealthReport>> _readers = [];
    private HealthReport? _last;

    /// <summary>The last report, or <see langword="null"/> before the first.</summary>
    public HealthReport? Last => Volatile.Read(ref _last);

    /// <inheritdoc/>
    public Task PublishAsync(HealthReport report, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(report);
        Volatile.Write(ref _last, report);
        lock (_gate)
            foreach (ChannelWriter<HealthReport> reader in _readers) _ = reader.TryWrite(report);    // a reader's channel drops its oldest: it always takes
        return Task.CompletedTask;
    }

    /// <summary>
    /// Registers the publisher once in <paramref name="services"/>, with the health check services it's handed reports by,
    /// and returns nothing: the agents resolve it.
    /// </summary>
    /// <param name="services">The agent's container.</param>
    internal static void Register(IServiceCollection services)
    {
        HealthCheckServiceCollectionExtensions.AddHealthChecks(services);
        services.TryAddSingleton<ZabbixHealthReportPublisher>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHealthCheckPublisher, ZabbixHealthReportPublisher>(
            provider => provider.GetRequiredService<ZabbixHealthReportPublisher>()));
    }

    /// <summary>
    /// The names of the checks <paramref name="predicate"/> chooses for the items, or <see langword="null"/> for every check.
    /// The publisher's own predicate stays the application's: this one only hides checks from the keys.
    /// </summary>
    /// <param name="provider">The agent's container.</param>
    /// <param name="predicate">The verb's predicate.</param>
    /// <returns>The names, ordinal.</returns>
    internal static HashSet<string>? Chosen(IServiceProvider provider, Func<HealthCheckRegistration, bool>? predicate)
        => predicate is null
            ? null
            : new HashSet<string>(provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations.Where(predicate).Select(registration => registration.Name),
                StringComparer.Ordinal);

    /// <summary>The active and passive agents' keys, answered from the last report; none of them runs a check.</summary>
    /// <param name="chosen">The checks the keys show; every check when <see langword="null"/>.</param>
    /// <returns>A set of the four keys.</returns>
    internal ZabbixItemDictionary Items(HashSet<string>? chosen)
    {
        var items = new ZabbixItemDictionary();
        items.Add(StatusKey, (key, _) => ValueTask.FromResult(Answer(key, report => Status(key, report, chosen))));
        items.Add(DurationKey, (key, _) => ValueTask.FromResult(Answer(key, report => Duration(key, report, chosen))));
        items.Add(ReportKey, (key, _) => ValueTask.FromResult(Answer(key, report => key.Parameters.Count > 0
            ? ZabbixAgentAnswer.NotSupported(key, "The key takes no parameters.")
            : ZabbixAgentAnswer.Supported(key, Json(report, chosen)))));
        items.Add(DiscoveryKey, (key, _) => ValueTask.FromResult(Answer(key, report => key.Parameters.Count > 0
            ? ZabbixAgentAnswer.NotSupported(key, "The key takes no parameters.")
            : ZabbixAgentAnswer.Supported(key, Discovery(report, chosen)))));
        return items;
    }

    /// <summary>
    /// The push agent's source: for each report published while the agent runs, every key's value for <paramref name="hostName"/>.
    /// The discovery rows go when they change and at least once an hour, as the meters' rows do, so a rule created later
    /// still gets them.
    /// </summary>
    /// <param name="hostName">The agent's host.</param>
    /// <param name="chosen">The checks the keys show; every check when <see langword="null"/>.</param>
    /// <param name="time">The agent's clock, which stamps the values.</param>
    /// <param name="cancellationToken">The agent's stop.</param>
    /// <returns>The values.</returns>
    internal async IAsyncEnumerable<ZabbixValue> ValuesAsync(string hostName, HashSet<string>? chosen, TimeProvider time,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // The agent wants the latest report: one it hasn't read yet when the next arrives is stale.
        Channel<HealthReport> reports = Channel.CreateBounded<HealthReport>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
        lock (_gate) _readers.Add(reports.Writer);
        try
        {
            (string Json, DateTimeOffset At)? discovered = null;
            await foreach (HealthReport report in reports.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                DateTimeOffset now = time.GetUtcNow();
                yield return new ZabbixValue(hostName, ZabbixItemKey.Create(StatusKey), Integer(report.Status), now);
                foreach ((string name, HealthReportEntry entry) in Entries(report, chosen))
                {
                    yield return new ZabbixValue(hostName, ZabbixItemKey.Create(StatusKey, name), Integer(entry.Status), now);
                    yield return new ZabbixValue(hostName, ZabbixItemKey.Create(DurationKey, name), ZabbixItemSet.Float(entry.Duration.TotalSeconds), now);
                }
                yield return new ZabbixValue(hostName, ZabbixItemKey.Create(ReportKey), Json(report, chosen), now);
                string rows = Discovery(report, chosen);
                if (discovered is not { } last || !string.Equals(last.Json, rows, StringComparison.Ordinal) || now - last.At >= s_rediscovery)
                {
                    discovered = (rows, now);
                    yield return new ZabbixValue(hostName, ZabbixItemKey.Create(DiscoveryKey), rows, now);
                }
            }
        }
        finally
        {
            lock (_gate) _readers.Remove(reports.Writer);
        }
    }

    // Every key answers "not supported" until there is a report, as an agent answers an item it can't read yet.
    private ZabbixAgentAnswer Answer(ZabbixItemKey key, Func<HealthReport, ZabbixAgentAnswer> answer)
        => Last is { } report ? answer(report) : ZabbixAgentAnswer.NotSupported(key, NoReport);

    private static ZabbixAgentAnswer Status(ZabbixItemKey key, HealthReport report, HashSet<string>? chosen) => key.Parameters.Count switch
    {
        0 => ZabbixAgentAnswer.Supported(key, Integer(report.Status)),
        1 when key[0].Length == 0 => ZabbixAgentAnswer.Supported(key, Integer(report.Status)),
        1 => Entry(key, report, chosen) is { } entry ? ZabbixAgentAnswer.Supported(key, Integer(entry.Status)) : Unknown(key),
        _ => ZabbixAgentAnswer.NotSupported(key, "The key takes at most one parameter: a health check's name."),
    };

    private static ZabbixAgentAnswer Duration(ZabbixItemKey key, HealthReport report, HashSet<string>? chosen) => key.Parameters.Count switch
    {
        1 when key[0].Length > 0 => Entry(key, report, chosen) is { } entry ? ZabbixAgentAnswer.Supported(key, ZabbixItemSet.Float(entry.Duration.TotalSeconds)) : Unknown(key),
        _ => ZabbixAgentAnswer.NotSupported(key, "The key takes one parameter: a health check's name."),
    };

    private static HealthReportEntry? Entry(ZabbixItemKey key, HealthReport report, HashSet<string>? chosen)
        => (chosen is null || chosen.Contains(key[0])) && report.Entries.TryGetValue(key[0], out HealthReportEntry entry) ? entry : null;

    private static ZabbixAgentAnswer Unknown(ZabbixItemKey key) => ZabbixAgentAnswer.NotSupported(key, $"The last health report has no check named {key[0]}.");

    // The checks the keys show, by name, ordinal, so the values and the rows come in one order.
    private static IEnumerable<(string Name, HealthReportEntry Entry)> Entries(HealthReport report, HashSet<string>? chosen)
        => report.Entries.Where(entry => chosen is null || chosen.Contains(entry.Key)).OrderBy(entry => entry.Key, StringComparer.Ordinal).Select(entry => (entry.Key, entry.Value));

    // HealthStatus's own numbers: 0 unhealthy, 1 degraded, 2 healthy.
    private static string Integer(HealthStatus status) => ((int)status).ToString(CultureInfo.InvariantCulture);

    private static string Json(HealthReport report, HashSet<string>? chosen) => ZabbixItemSet.Json(json =>
    {
        json.WriteStartObject();
        json.WriteNumber("status", (int)report.Status);
        ZabbixItemSet.WriteFloat(json, "duration", report.TotalDuration.TotalSeconds);
        json.WriteStartObject("entries");
        foreach ((string name, HealthReportEntry entry) in Entries(report, chosen))
        {
            json.WriteStartObject(name);
            json.WriteNumber("status", (int)entry.Status);
            ZabbixItemSet.WriteFloat(json, "duration", entry.Duration.TotalSeconds);
            json.WriteStartArray("tags");
            foreach (string tag in entry.Tags) json.WriteStringValue(tag);
            json.WriteEndArray();
            json.WriteEndObject();
        }
        json.WriteEndObject();
        json.WriteEndObject();
    });

    private static string Discovery(HealthReport report, HashSet<string>? chosen)
        => ZabbixDiscovery.Create(Entries(report, chosen), check => [("{#NAME}", check.Name), ("{#TAGS}", string.Join(',', check.Entry.Tags))]).ToString();
}
