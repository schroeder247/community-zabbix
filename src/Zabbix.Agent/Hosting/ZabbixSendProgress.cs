// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Hosting;

/// <summary>
/// One report from a send loop: what became of a batch, and when. The default value is a value of zeros: no values
/// <see cref="ZabbixSendOutcome.Delivered"/> at <see cref="DateTimeOffset.MinValue"/>.
/// </summary>
public readonly record struct ZabbixSendProgress
{
    /// <summary>Initializes a report.</summary>
    /// <param name="outcome">What became of the batch.</param>
    /// <param name="count">How many values it held.</param>
    /// <param name="at">When, on the loop's clock.</param>
    public ZabbixSendProgress(ZabbixSendOutcome outcome, int count, DateTimeOffset at)
    {
        Outcome = outcome;
        Count = count;
        At = at;
    }

    /// <summary>Gets what became of the batch.</summary>
    public ZabbixSendOutcome Outcome { get; init; }

    /// <summary>Gets how many values it held.</summary>
    public int Count { get; init; }

    /// <summary>Gets when, on the loop's clock.</summary>
    public DateTimeOffset At { get; init; }

    /// <summary>Gets the report's parts, as a tuple takes them: <c>var (outcome, count, at) = progress</c>.</summary>
    /// <param name="outcome">What became of the batch.</param>
    /// <param name="count">How many values it held.</param>
    /// <param name="at">When, on the loop's clock.</param>
    public void Deconstruct(out ZabbixSendOutcome outcome, out int count, out DateTimeOffset at)
    {
        outcome = Outcome;
        count = Count;
        at = At;
    }
}
