// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using Community.Zabbix;

namespace PerfCounters;

/// <summary>
/// A performance counter category's instances as discovery rows, and every counter of every
/// instance as one JSON document for dependent items. A rate needs two samples, so the provider
/// keeps each category's last read and calculates from the two; a category's first read takes its
/// second sample a second after the first.
/// </summary>
/// <param name="time">The clock the first read's second sample waits on.</param>
[SupportedOSPlatform("windows")]
internal sealed class CounterItems(TimeProvider time) : ZabbixItemProvider
{
    private readonly ConcurrentDictionary<string, InstanceDataCollectionCollection> _lastRead =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>How long after a category's first read its second sample is taken.</summary>
    public static TimeSpan FirstSampleGap { get; } = TimeSpan.FromSeconds(1);

    /// <inheritdoc/>
    public override IReadOnlyList<ZabbixItemDefinition> Items { get; } =
    [
        new(
            "win.perf.discovery",
            "A performance counter category's instances, as {#INSTANCE} rows.")
        {
            TestKey = "win.perf.discovery[Processor]"
        },
        new(
            "win.perf.get",
            "Every counter of every instance of a category as one JSON object, instance then counter then value; a single-instance category's counters at the top. Rates are over the time since the category's last read.")
        {
            TestKey = "win.perf.get[Processor]"
        },
    ];

    /// <inheritdoc/>
    public override async ValueTask<ZabbixAgentAnswer> GetValueAsync(
        ZabbixItemKey key,
        CancellationToken cancellationToken = default)
    {
        if (key.Parameters.Count != 1 || key[0].Length == 0)
        {
            return ZabbixAgentAnswer.NotSupported(
                key,
                "The key takes a category: win.perf.get[Processor].");
        }
        if (!PerformanceCounterCategory.Exists(key[0]))
        {
            return ZabbixAgentAnswer.NotSupported(
                key,
                $"No performance counter category is named {key[0]}.");
        }
        var category = new PerformanceCounterCategory(key[0]);
        return ZabbixAgentAnswer.Supported(
            key,
            key.Name == "win.perf.discovery"
                ? Discover(category)
                : await ReadAsync(category, cancellationToken));
    }

    private static string Discover(PerformanceCounterCategory category)
        => ZabbixDiscovery.Create(
            category.GetInstanceNames().Order(StringComparer.Ordinal),
            instance => [("{#INSTANCE}", instance)])
            .ToString();

    private async Task<string> ReadAsync(
        PerformanceCounterCategory category,
        CancellationToken cancellationToken)
    {
        InstanceDataCollectionCollection now = category.ReadCategory();
        if (!_lastRead.TryGetValue(
            category.CategoryName,
            out InstanceDataCollectionCollection? before))
        {
            before = now;
            await Task.Delay(FirstSampleGap, time, cancellationToken);
            now = category.ReadCategory();
        }

        _lastRead[category.CategoryName] = now;
        return Json(
            category.CategoryType == PerformanceCounterCategoryType.MultiInstance,
            Calculate(before, now));
    }

    // Instance, then counter, then the value calculated from the two samples, sorted so the
    // document reads the same each time.
    private static SortedDictionary<string, SortedDictionary<string, float>> Calculate(
        InstanceDataCollectionCollection before,
        InstanceDataCollectionCollection now)
    {
        var values = new SortedDictionary<string, SortedDictionary<string, float>>(
            StringComparer.Ordinal);
        foreach (InstanceDataCollection counter in now.Values)
        {
            InstanceDataCollection? earlier = before.Contains(counter.CounterName)
                ? before[counter.CounterName]
                : null;
            foreach (InstanceData instance in counter.Values)
            {
                // An instance that appeared since the last read has one sample: an instantaneous
                // counter still answers.
                float value = earlier?[instance.InstanceName] is { } previous
                    ? CounterSample.Calculate(previous.Sample, instance.Sample)
                    : CounterSample.Calculate(instance.Sample);
                if (!float.IsFinite(value))
                    continue;
                if (!values.TryGetValue(
                    instance.InstanceName,
                    out SortedDictionary<string, float>? counters))
                {
                    values[instance.InstanceName] = counters = new(StringComparer.Ordinal);
                }
                counters[counter.CounterName] = value;
            }
        }

        return values;
    }

    private static string Json(
        bool multiInstance,
        SortedDictionary<string, SortedDictionary<string, float>> values)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            foreach ((string instance, SortedDictionary<string, float> counters) in values)
            {
                if (multiInstance)
                    json.WriteStartObject(instance);
                foreach ((string counter, float value) in counters)
                    json.WriteNumber(counter, value);
                if (multiInstance)
                    json.WriteEndObject();
            }

            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
