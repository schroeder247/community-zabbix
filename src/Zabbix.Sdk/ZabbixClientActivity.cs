// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>
/// What a named client's last call met, as its transport records it: an answer from the server (a result or an error object,
/// which the check reads for a refused credential), or a failure to get one. The client's health check reads it, so a busy client is checked by its own traffic and only an
/// idle one is probed.
/// </summary>
internal sealed class ZabbixClientActivity
{
    private Outcome? _last;

    /// <summary>The last call's outcome, or <see langword="null"/> before the first.</summary>
    public Outcome? Last => Volatile.Read(ref _last);

    /// <summary>Records that the server answered.</summary>
    /// <param name="timestamp">When, from the client's <see cref="TimeProvider.GetTimestamp"/>.</param>
    /// <param name="refusal">The error object it answered with, or <see langword="null"/> for a result.</param>
    public void Answered(long timestamp, ZabbixApiException? refusal = null) => Volatile.Write(ref _last, new Outcome(timestamp, null, refusal));

    /// <summary>Records that a call got no answer.</summary>
    /// <param name="timestamp">When, from the client's <see cref="TimeProvider.GetTimestamp"/>.</param>
    /// <param name="failure">What the caller was given.</param>
    public void Failed(long timestamp, Exception failure) => Volatile.Write(ref _last, new Outcome(timestamp, failure, null));

    /// <summary>One call's outcome.</summary>
    /// <param name="Timestamp">When it ended.</param>
    /// <param name="Failure">What it failed with, or <see langword="null"/> when the server answered.</param>
    /// <param name="Refusal">The error object the server answered with, or <see langword="null"/>.</param>
    public sealed record Outcome(long Timestamp, Exception? Failure, ZabbixApiException? Refusal);
}
