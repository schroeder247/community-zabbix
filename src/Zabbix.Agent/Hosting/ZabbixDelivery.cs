// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Hosting;

/// <summary>
/// What a destination of the SDK's own answered a batch with: the verdict a caller's delivery gives
/// (<see cref="ZabbixSendOutcome"/>), and how many of the batch's values the server's answer counted as failed. A
/// trapper and a server acknowledge a batch as a whole and count inside it what they did not take, so the count
/// travels beside the verdict to the status (<see cref="ZabbixComponentStatus.FailedCount"/>).
/// </summary>
/// <param name="Outcome">What became of the batch.</param>
/// <param name="Failed">Of an acknowledged batch, the values the server did not take; zero otherwise.</param>
internal readonly record struct ZabbixDelivery(ZabbixSendOutcome Outcome, int Failed = 0)
{
    /// <summary>A caller's delivery as the loop runs one: its verdict, with nothing counted as failed.</summary>
    /// <typeparam name="T">The record.</typeparam>
    /// <param name="deliver">The caller's delivery.</param>
    /// <returns>The delivery the loop runs.</returns>
    public static Func<IReadOnlyList<T>, CancellationToken, ValueTask<ZabbixDelivery>> Of<T>(Func<IReadOnlyList<T>, CancellationToken, ValueTask<ZabbixSendOutcome>> deliver)
    {
        ArgumentNullException.ThrowIfNull(deliver);
        return async (batch, cancellationToken) => new(await deliver(batch, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// How many values the server's <c>info</c> counts as failed (<c>processed: 1; failed: 2; total: 3; seconds spent:
    /// 0.000055</c>, the line a server and a proxy answer agent data and sender data with); zero when the text isn't that line.
    /// </summary>
    /// <param name="info">The answer's <c>info</c>.</param>
    /// <returns>The count after <c>failed:</c>.</returns>
    public static int FailedIn(string? info)
    {
        const string Marker = "failed: ";
        if (info is null) return 0;
        int at = info.IndexOf(Marker, StringComparison.Ordinal);
        if (at < 0) return 0;
        ReadOnlySpan<char> rest = info.AsSpan(at + Marker.Length);
        int end = rest.IndexOf(';');
        return int.TryParse(end < 0 ? rest : rest[..end], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int failed) ? failed : 0;
    }
}
