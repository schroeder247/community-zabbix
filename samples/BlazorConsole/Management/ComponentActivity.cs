// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace BlazorConsole.Management;

/// <summary>A value an agent read or a proxy took in.</summary>
/// <param name="Time">When it was read.</param>
/// <param name="Host">The host it's for.</param>
/// <param name="Key">The item's key.</param>
/// <param name="Text">The value, or why there is none.</param>
/// <param name="IsSupported">Whether there is a value.</param>
public sealed record ActivityValue(
    DateTimeOffset Time,
    string Host,
    string Key,
    string Text,
    bool IsSupported);

/// <summary>A line of an agent's or a proxy's log.</summary>
/// <param name="Time">When it was written.</param>
/// <param name="Level">How serious it is.</param>
/// <param name="EventId">The event's number, which the SDK documents.</param>
/// <param name="Message">What happened.</param>
public sealed record ActivityLine(DateTimeOffset Time, LogLevel Level, int EventId, string Message);

/// <summary>The newest of what an agent or a proxy did, in memory, for its page.</summary>
public sealed class ComponentActivity
{
    /// <summary>How many of each are kept.</summary>
    public const int Kept = 200;

    private readonly Lock _gate = new();
    private readonly Queue<ActivityValue> _values = new(Kept);
    private readonly Queue<ActivityLine> _lines = new(Kept);
    private long _count;

    /// <summary>Gets the number of values since the last start.</summary>
    public long ValueCount => Interlocked.Read(ref _count);

    /// <summary>Gets the newest values, newest first.</summary>
    public IReadOnlyList<ActivityValue> Values
    {
        get
        {
            lock (_gate) return [.. _values.Reverse()];
        }
    }

    /// <summary>Gets the newest log lines, newest first.</summary>
    public IReadOnlyList<ActivityLine> Lines
    {
        get
        {
            lock (_gate) return [.. _lines.Reverse()];
        }
    }

    /// <summary>Notes a value.</summary>
    /// <param name="value">The value.</param>
    public void Add(ActivityValue value)
    {
        Interlocked.Increment(ref _count);
        Add(_values, value);
    }

    /// <summary>Notes a line of the log.</summary>
    /// <param name="line">The line.</param>
    public void Add(ActivityLine line) => Add(_lines, line);

    /// <summary>Forgets the values and their count, at a start. The log goes on.</summary>
    public void Restart()
    {
        Interlocked.Exchange(ref _count, 0);
        lock (_gate) _values.Clear();
    }

    private void Add<T>(Queue<T> queue, T entry)
    {
        lock (_gate)
        {
            if (queue.Count == Kept)
                queue.Dequeue();
            queue.Enqueue(entry);
        }
    }
}
