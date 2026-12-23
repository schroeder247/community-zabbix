// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>
/// One typed value of an item, and when it was collected. The default value is a value of zeros: <c>default(T)</c> at
/// <see cref="DateTimeOffset.MinValue"/>, so <see cref="Value"/> is <see langword="null"/> for a reference <typeparamref name="T"/>.
/// </summary>
/// <typeparam name="T">The value's type.</typeparam>
public readonly record struct ZabbixSample<T>
{
    /// <summary>Initializes a sample.</summary>
    /// <param name="clock">When the value was collected.</param>
    /// <param name="value">The value it held.</param>
    public ZabbixSample(DateTimeOffset clock, T value)
    {
        Clock = clock;
        Value = value;
    }

    /// <summary>Gets when the value was collected.</summary>
    public DateTimeOffset Clock { get; init; }

    /// <summary>Gets the value it held.</summary>
    public T Value { get; init; }

    /// <summary>Gets the sample's clock and value, as a tuple takes them: <c>var (clock, load) = sample</c>.</summary>
    /// <param name="clock">When the value was collected.</param>
    /// <param name="value">The value it held.</param>
    public void Deconstruct(out DateTimeOffset clock, out T value)
    {
        clock = Clock;
        value = Value;
    }
}
