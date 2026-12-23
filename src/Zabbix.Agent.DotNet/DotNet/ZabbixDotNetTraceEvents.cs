// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Microsoft.Diagnostics.Tracing;

namespace Community.Zabbix.DotNet;

/// <summary>
/// TraceEvent's decoded event as the package's raw event (<see cref="ZabbixDotNetRawEvent"/>): its provider, name, id, version
/// and payload by position, and for an event counter its payload's fields by name, as dotnet/diagnostics reads them
/// (<c>TraceEventExtensions.cs</c>: the <c>EventCounters</c> event's first value holds a <c>Payload</c> object). The one type
/// that sees TraceEvent's own; everything after it is the package's.
/// </summary>
internal static class ZabbixDotNetTraceEvents
{
    /// <summary>The raw event of <paramref name="traceEvent"/>; <see langword="null"/> for a provider the agent doesn't read, or a payload TraceEvent can't decode.</summary>
    /// <param name="traceEvent">The event, valid only during the callback.</param>
    /// <returns>The raw event, its values copied out.</returns>
    public static ZabbixDotNetRawEvent? Read(TraceEvent traceEvent)
    {
        ArgumentNullException.ThrowIfNull(traceEvent);
        string provider = traceEvent.ProviderName;
        if (!string.Equals(provider, ZabbixDotNetMeterEvents.RuntimeProvider, StringComparison.Ordinal)
            && !string.Equals(provider, ZabbixDotNetMeterEvents.MetricsProvider, StringComparison.Ordinal)) return null;
        try
        {
            string name = traceEvent.EventName ?? string.Empty;
            if (string.Equals(name, "EventCounters", StringComparison.Ordinal))
            {
                if (traceEvent.PayloadValue(0) is not IDictionary<string, object> outer || !outer.TryGetValue("Payload", out object? inner) || inner is not IDictionary<string, object> fields)
                    return null;
                return new ZabbixDotNetRawEvent(provider, name, (int)traceEvent.ID, traceEvent.Version,
                    [fields.ToDictionary(field => field.Key, field => (object?)field.Value, StringComparer.Ordinal)]);
            }
            object?[] payload = new object?[traceEvent.PayloadNames?.Length ?? 0];
            for (int i = 0; i < payload.Length; i++) payload[i] = traceEvent.PayloadValue(i);
            return new ZabbixDotNetRawEvent(provider, name, (int)traceEvent.ID, traceEvent.Version, payload);
        }
        catch (Exception undecodable) when (undecodable is InvalidOperationException or ArgumentException or IndexOutOfRangeException or InvalidCastException or FormatException or OverflowException)
        {
            return null;                                                                 // one event TraceEvent can't decode: the next can be read
        }
    }
}
