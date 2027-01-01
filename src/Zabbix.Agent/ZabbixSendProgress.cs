// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>
/// One report from a send loop: what became of a batch, and when. The default value is a value of zeros: no values
/// <see cref="ZabbixSendOutcome.Delivered"/> at <see cref="DateTimeOffset.MinValue"/>.
/// </summary>
public readonly record struct ZabbixSendProgress
{
    /// <summary>Initializes a report.</summary>
    /// <param name="outcome">What became of the batch.</param>
    /// <param name="count">How many values it held.</param>
    /// <param name="timestamp">When, on the loop's clock.</param>
    public ZabbixSendProgress(ZabbixSendOutcome outcome, int count, DateTimeOffset timestamp)
    {
        Outcome = outcome;
        Count = count;
        Timestamp = timestamp;
    }

    /// <summary>Gets what became of the batch.</summary>
    public ZabbixSendOutcome Outcome { get; init; }

    /// <summary>Gets how many values it held.</summary>
    public int Count { get; init; }

    /// <summary>
    /// Gets how many of <see cref="Count"/> the destination acknowledged but did not take: the server's
    /// <c>failed: N</c> in its answer to the batch (a host or an item it doesn't know, a value the item can't hold). Zero
    /// for every outcome but <see cref="ZabbixSendOutcome.Delivered"/>, and for a destination that doesn't count.
    /// </summary>
    public int FailedCount { get; init; }

    /// <summary>Gets when, on the loop's clock.</summary>
    public DateTimeOffset Timestamp { get; init; }

    /// <summary>Gets the report's parts, as a tuple takes them: <c>var (outcome, count, timestamp) = progress</c>.</summary>
    /// <param name="outcome">What became of the batch.</param>
    /// <param name="count">How many values it held.</param>
    /// <param name="timestamp">When, on the loop's clock.</param>
    public void Deconstruct(out ZabbixSendOutcome outcome, out int count, out DateTimeOffset timestamp)
    {
        outcome = Outcome;
        count = Count;
        timestamp = Timestamp;
    }
}
