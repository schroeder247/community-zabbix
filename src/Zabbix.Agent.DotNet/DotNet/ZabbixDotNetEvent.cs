// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0

namespace Community.Zabbix.DotNet;

/// <summary>
/// One event of an application's session, in the package's own terms: what the runtime's event counters and its metrics
/// event source reported, read by <see cref="ZabbixDotNetMeterEvents"/>. The measures, the mapping and the keys see these and
/// never TraceEvent, so the tests feed them directly.
/// </summary>
internal abstract record ZabbixDotNetEvent;

/// <summary>An event as TraceEvent decoded it: its provider, name, id, version and payload, by position.</summary>
/// <param name="Provider">The provider's name.</param>
/// <param name="Name">The event's name.</param>
/// <param name="Id">The event's id.</param>
/// <param name="Version">The event's version.</param>
/// <param name="Payload">The payload's values, in order: strings, numbers, and for an event counter its fields by name.</param>
internal sealed record ZabbixDotNetRawEvent(string Provider, string Name, int Id, int Version, IReadOnlyList<object?> Payload);

/// <summary>
/// One reading of one of the runtime's event counters (<c>CounterPayload</c>): a polling counter's <c>Mean</c>, the value it
/// polled, or an incrementing counter's <c>Sum</c>, its <c>Increment</c> since the last poll.
/// </summary>
/// <param name="Name">The counter's name: <c>gen-0-gc-count</c>.</param>
/// <param name="IsIncrement">Whether the value is an increment (<c>CounterType</c> <c>Sum</c>) rather than a polled value (<c>Mean</c>).</param>
/// <param name="Value">The value.</param>
/// <param name="Units">The counter's display units: <c>MB</c>, <c>%</c>, <c>B</c>, <c>ms</c>, or empty.</param>
internal sealed record ZabbixDotNetCounterSample(string Name, bool IsIncrement, double Value, string Units) : ZabbixDotNetEvent;

/// <summary>The metrics event source began reporting an instrument (<c>BeginInstrumentReporting</c>).</summary>
/// <param name="Meter">The meter's name.</param>
/// <param name="Instrument">The instrument's name.</param>
/// <param name="Type">The instrument's type name: <c>Counter`1</c>, <c>ObservableGauge`1</c>, ….</param>
/// <param name="Unit">The instrument's unit, empty when it declares none.</param>
internal sealed record ZabbixDotNetInstrumentBegun(string Meter, string Instrument, string Type, string Unit) : ZabbixDotNetEvent;

/// <summary>
/// A counter's or an observable counter's series this interval (<c>CounterRateValuePublished</c>): its increase over the
/// interval, empty on an observable counter's first reading, and from .NET 8 its value.
/// </summary>
/// <param name="Meter">The meter's name.</param>
/// <param name="Instrument">The instrument's name.</param>
/// <param name="Unit">The instrument's unit.</param>
/// <param name="Tags">The series' tags as the runtime writes them: <c>name=value,name=value</c>, sorted by name.</param>
/// <param name="Increase">The interval's increase; <see langword="null"/> when the runtime gave none.</param>
/// <param name="Value">The value from .NET 8: the total since the aggregation began, or an observable counter's observation.</param>
internal sealed record ZabbixDotNetCounterValue(string Meter, string Instrument, string Unit, string Tags, double? Increase, double? Value) : ZabbixDotNetEvent;

/// <summary>An up-down counter's series this interval (<c>UpDownCounterRateValuePublished</c>, from .NET 8): its value.</summary>
/// <param name="Meter">The meter's name.</param>
/// <param name="Instrument">The instrument's name.</param>
/// <param name="Unit">The instrument's unit.</param>
/// <param name="Tags">The series' tags as the runtime writes them.</param>
/// <param name="Value">The value; <see langword="null"/> when the runtime gave none this interval.</param>
internal sealed record ZabbixDotNetUpDownValue(string Meter, string Instrument, string Unit, string Tags, double? Value) : ZabbixDotNetEvent;

/// <summary>A gauge's series this interval (<c>GaugeValuePublished</c>): its last value, none when nothing was measured.</summary>
/// <param name="Meter">The meter's name.</param>
/// <param name="Instrument">The instrument's name.</param>
/// <param name="Unit">The instrument's unit.</param>
/// <param name="Tags">The series' tags as the runtime writes them.</param>
/// <param name="Value">The last value; <see langword="null"/> when the interval had none.</param>
internal sealed record ZabbixDotNetGaugeValue(string Meter, string Instrument, string Unit, string Tags, double? Value) : ZabbixDotNetEvent;

/// <summary>
/// A histogram's series this interval (<c>HistogramValuePublished</c>): the runtime's quantiles 0.5, 0.95 and 0.99, none for
/// an interval without measurements, and from .NET 8 the interval's count and sum.
/// </summary>
/// <param name="Meter">The meter's name.</param>
/// <param name="Instrument">The instrument's name.</param>
/// <param name="Unit">The instrument's unit.</param>
/// <param name="Tags">The series' tags as the runtime writes them.</param>
/// <param name="P50">The median; <see langword="null"/> when the interval had no measurement.</param>
/// <param name="P95">The 95th percentile.</param>
/// <param name="P99">The 99th percentile.</param>
/// <param name="Count">The interval's count, from .NET 8.</param>
/// <param name="Sum">The interval's sum, from .NET 8.</param>
internal sealed record ZabbixDotNetHistogramValue(string Meter, string Instrument, string Unit, string Tags, double? P50, double? P95, double? P99, long? Count, double? Sum) : ZabbixDotNetEvent;

/// <summary>The runtime reached a limit of the session (<c>TimeSeriesLimitReached</c>, <c>HistogramLimitReached</c>).</summary>
/// <param name="Histograms">Whether it's the histograms' limit rather than the series'.</param>
internal sealed record ZabbixDotNetLimitReached(bool Histograms) : ZabbixDotNetEvent;

/// <summary>
/// The runtime refused the agent's metrics session: another tool's shared session runs with other settings
/// (<c>MultipleSessionsConfiguredIncorrectlyError</c>, with that session's settings), or another tool's unshared session holds
/// the event source (<c>MultipleSessionsNotSupportedError</c>).
/// </summary>
/// <param name="Shared">Whether the running session is a shared one with other settings.</param>
/// <param name="Interval">The running session's interval, in seconds, as the runtime wrote it.</param>
/// <param name="MaxHistograms">The running session's histogram limit.</param>
/// <param name="MaxTimeSeries">The running session's series limit.</param>
internal sealed record ZabbixDotNetSessionRefused(bool Shared, string? Interval, string? MaxHistograms, string? MaxTimeSeries) : ZabbixDotNetEvent;

/// <summary>The runtime reported an error while measuring (<c>Error</c>, <c>ObservableInstrumentCallbackError</c>): its text, the target's words.</summary>
/// <param name="Text">The error's text.</param>
internal sealed record ZabbixDotNetTargetError(string Text) : ZabbixDotNetEvent;

/// <summary>The runtime's processor count, which <c>System.Runtime</c> logs once a session enables it (from .NET 7).</summary>
/// <param name="Count">The count.</param>
internal sealed record ZabbixDotNetProcessorCount(int Count) : ZabbixDotNetEvent;

/// <summary>One of the GC's two configured switches, <c>System.GC.Server</c> or <c>System.GC.Concurrent</c>, as <c>System.Runtime</c> logs it.</summary>
/// <param name="Name">The switch's name.</param>
/// <param name="Value">Its value.</param>
internal sealed record ZabbixDotNetAppContextSwitch(string Name, bool Value) : ZabbixDotNetEvent;

/// <summary>The metrics event source closed an interval (<c>CollectionStop</c>).</summary>
internal sealed record ZabbixDotNetIntervalClosed : ZabbixDotNetEvent;
