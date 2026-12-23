// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Concurrent;
using Community.Zabbix.Hosting;

namespace Community.Zabbix;

/// <summary>
/// Represents an agent's or a proxy's state as a health check sees it: how full its store is, what its send loop holds, when it
/// last delivered or was refused, and whether one of its loops is faulting. Agents and proxies report the same states, so
/// both have this status: a push or active agent one per destination, a proxy one. Written by the component's send loop
/// through <see cref="IProgress{T}"/> (an agent's reports are also counted on the agents' <c>zabbix.agent.values</c>
/// instrument when the host built it), read by <see cref="ZabbixComponentHealthCheck"/> or anything the host wires.
/// </summary>
public sealed class ZabbixComponentStatus : IProgress<ZabbixSendProgress>
{
    private readonly ZabbixAgentTelemetry? _telemetry;
    private readonly ConcurrentDictionary<string, Exception> _faults = new(StringComparer.Ordinal);
    private Func<int>? _stored;
    private int? _maxItems;
    private long _delivered;
    private long _failed;
    private long _rejected;
    private long _abandoned;
    private int _held;
    private long _startedTicks;
    private long _lastDeliveredTicks;
    private long _lastRejectedTicks;
    private long _lastConfiguredTicks;
    private string? _lastRefusal;
    private int _expectsConfiguration;
    private readonly Lock _watch = new();
    private TimeProvider? _watchClock;         // the clock the last silence was measured on
    private long _watchedTicks;                // the proof instant (UTC ticks) it was measured from
    private long _watchedAt;                   // that clock's monotonic timestamp when the proof was first seen
    private TimeSpan _watchedAge;              // the proof's age then

    /// <summary>A status for the agent or proxy named <paramref name="name"/>; its reports are not counted anywhere.</summary>
    /// <param name="name">The agent's or the proxy's name.</param>
    public ZabbixComponentStatus(string name)
        : this(name, telemetry: null)
    {
    }

    // The hosts pass the agents' telemetry, so every report is also counted on the host's meters.
    internal ZabbixComponentStatus(string name, ZabbixAgentTelemetry? telemetry)
    {
        Name = name;
        _telemetry = telemetry;
    }

    /// <summary>The agent's or the proxy's name.</summary>
    public string Name { get; }

    /// <summary>Values held in the store now.</summary>
    public int Stored => _stored?.Invoke() ?? 0;

    /// <summary>The most values the store holds (its policy's <c>MaxItems</c>), when it has a cap.</summary>
    public int? MaxItems => _maxItems;

    /// <summary>Values the send loop has taken and holds for another attempt (a failed or paused delivery).</summary>
    public int Held => Volatile.Read(ref _held);

    /// <summary>
    /// Values the destination took since start: acknowledged, and not among those its answer counted as failed
    /// (<see cref="FailedCount"/>).
    /// </summary>
    public long DeliveredCount => Interlocked.Read(ref _delivered);

    /// <summary>
    /// Values the server acknowledged but did not take since start: the <c>failed: N</c> of its answers (a host or an item
    /// it doesn't know, an item that isn't a trapper's or isn't this agent's, a value the item can't hold). They left the
    /// buffer with their batch, since sending them again gets the same answer, and the server's answer doesn't say which
    /// they were. A proxy's data upload has no such count.
    /// </summary>
    public long FailedCount => Interlocked.Read(ref _failed);

    /// <summary>Values refused for good since start.</summary>
    public long RejectedCount => Interlocked.Read(ref _rejected);

    /// <summary>Values lost at stop since start (neither delivered nor taken back by the source).</summary>
    public long AbandonedCount => Interlocked.Read(ref _abandoned);

    /// <summary>When the component started; <see langword="null"/> before.</summary>
    public DateTimeOffset? StartedAt => At(ref _startedTicks);

    /// <summary>
    /// When a batch was last acknowledged; <see langword="null"/> before the first. A rejected batch does not move it; a
    /// batch whose values the server all counted as failed does, since the server answered it.
    /// </summary>
    public DateTimeOffset? LastDelivered => At(ref _lastDeliveredTicks);

    /// <summary>When a batch was last refused for good; <see langword="null"/> if none was.</summary>
    public DateTimeOffset? LastRejected => At(ref _lastRejectedTicks);

    /// <summary>
    /// When the server last answered the component's request for its item list or its configuration; <see langword="null"/>
    /// before the first answer, and always for a component that asks for neither (a push or a passive agent).
    /// </summary>
    public DateTimeOffset? LastConfigured => At(ref _lastConfiguredTicks);

    /// <summary>
    /// What the server said when it last refused the component's request for its item list or its configuration (Zabbix's
    /// <c>info</c>, such as "host [web-01] not found"), until it next hands one over; <see langword="null"/> before any
    /// refusal and after an answer. It is the server's text, not the SDK's, except for a proxy whose server closed the
    /// connection without answering, where it says what that silence means.
    /// </summary>
    public string? LastRefusal => Volatile.Read(ref _lastRefusal);

    /// <summary>Whether the component asks the server for an item list or a configuration and has had no answer yet.</summary>
    internal bool IsAwaitingConfiguration => Volatile.Read(ref _expectsConfiguration) != 0 && LastConfigured is null;

    /// <summary>A loop's latest fault, while it lasts (until that loop's next good pass); <see langword="null"/> when none is faulting.</summary>
    public Exception? Fault => _faults.Values.FirstOrDefault();

    /// <inheritdoc/>
    void IProgress<ZabbixSendProgress>.Report(ZabbixSendProgress value) => Report(value);

    /// <summary>Counts a delivery outcome the component's send loop reports.</summary>
    /// <param name="value">The outcome, how many values and when.</param>
    internal void Report(ZabbixSendProgress value)
    {
        int failed = 0;
        switch (value.Outcome)
        {
            case ZabbixSendOutcome.Delivered:
                // the server's own count of what it did not take; never more than the batch, whatever it wrote
                failed = Math.Clamp(value.FailedCount, 0, value.Count);
                Interlocked.Add(ref _delivered, value.Count - failed);
                Interlocked.Add(ref _failed, failed);
                Interlocked.Exchange(ref _lastDeliveredTicks, value.Timestamp.UtcTicks);
                Volatile.Write(ref _held, 0);
                break;
            case ZabbixSendOutcome.Rejected:
                Interlocked.Add(ref _rejected, value.Count);
                Interlocked.Exchange(ref _lastRejectedTicks, value.Timestamp.UtcTicks);
                Volatile.Write(ref _held, 0);
                break;
            case ZabbixSendOutcome.Retried:
            case ZabbixSendOutcome.Held:
                Volatile.Write(ref _held, value.Count);
                break;
            case ZabbixSendOutcome.Returned:
                Volatile.Write(ref _held, 0);
                break;
            case ZabbixSendOutcome.Abandoned:
                Interlocked.Add(ref _abandoned, value.Count);
                Volatile.Write(ref _held, 0);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(value), value.Outcome, "The delivery outcome is not one the status knows.");
        }
        _telemetry?.Values(Name, value.Outcome, value.Count - failed);
        if (failed > 0) _telemetry?.ValuesFailed(Name, failed);
    }

    /// <summary>Watches <paramref name="store"/> for its depth and cap.</summary>
    /// <typeparam name="T">The store's record.</typeparam>
    /// <param name="store">The store.</param>
    internal void Attach<T>(ZabbixStore<T> store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _maxItems = store.Policy.MaxItems;
        _stored = () => store.Count;
    }

    /// <summary>Marks the start, from which a never-delivering component's grace is measured.</summary>
    /// <param name="at">The instant.</param>
    internal void Started(DateTimeOffset at) => Interlocked.Exchange(ref _startedTicks, at.UtcTicks);

    /// <summary>Marks a component that asks the server for an item list or a configuration: until the first answer, it is waiting for one.</summary>
    internal void ExpectConfiguration() => Volatile.Write(ref _expectsConfiguration, 1);

    /// <summary>The server answered the request for the item list or the configuration.</summary>
    /// <param name="at">The instant.</param>
    internal void Configured(DateTimeOffset at)
    {
        Interlocked.Exchange(ref _lastConfiguredTicks, at.UtcTicks);
        Volatile.Write(ref _lastRefusal, null);
    }

    /// <summary>The server refused the request for the item list or the configuration.</summary>
    /// <param name="reason">What it said.</param>
    internal void Refused(string reason) => Volatile.Write(ref _lastRefusal, reason);

    /// <summary>
    /// How long since the last proof that the destination works (the last delivery, else the start), measured on
    /// <paramref name="time"/>'s monotonic clock; <see langword="null"/> before the start. The wall instants name
    /// <i>when</i> and are kept for display; a duration read off them would move with every step of the wall clock.
    /// A report carries only its wall instant, so a proof is put on the monotonic clock when a reader first sees it:
    /// its age then is the wall difference, clamped to between zero and the monotonic time since the reader last looked
    /// (the proof is newer than that look), and from there it grows on <see cref="TimeProvider.GetElapsedTime(long)"/>.
    /// A health check is built for each run, so the watch lives here, with the status.
    /// </summary>
    /// <param name="time">The reader's clock.</param>
    /// <returns>The silence, or <see langword="null"/>.</returns>
    internal TimeSpan? Silence(TimeProvider time)
    {
        if ((LastDelivered ?? StartedAt) is not { } since) return null;
        lock (_watch)
        {
            if (!ReferenceEquals(_watchClock, time) || _watchedTicks != since.UtcTicks)
            {
                TimeSpan age = time.GetUtcNow() - since;
                if (age < TimeSpan.Zero) age = TimeSpan.Zero;
                if (ReferenceEquals(_watchClock, time) && time.GetElapsedTime(_watchedAt) is var looked && age > looked) age = looked;
                _watchClock = time;
                _watchedTicks = since.UtcTicks;
                _watchedAt = time.GetTimestamp();
                _watchedAge = age;
            }
            return _watchedAge + time.GetElapsedTime(_watchedAt);
        }
    }

    /// <summary>A pass of <paramref name="loop"/> faulted.</summary>
    internal void Faulted(string loop, Exception failure) => _faults[loop] = failure;

    /// <summary>A pass of <paramref name="loop"/> completed: its fault, if any, is over.</summary>
    internal void Recovered(string loop) => _faults.TryRemove(loop, out _);

    private static DateTimeOffset? At(ref long ticks)
        => Interlocked.Read(ref ticks) is var value && value > 0 ? new DateTimeOffset(value, TimeSpan.Zero) : null;
}
