// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>
/// A call's live counters. Concurrent workers publish only settled parts, never an attempt which
/// will be retried. Read the counters from any thread. Each read is independent. Pass a fresh
/// instance to <see cref="ZabbixBatchOptions(ZabbixBatchProgress)"/> for each call. Counters
/// accumulate if shared. Use the result or batch exception for the final outcome and unsent items.
/// </summary>
public sealed class ZabbixBatchProgress
{
    private long _succeeded;
    private long _failed;
    private long _unconfirmed;

    /// <summary>Gets the number of objects in parts the server accepted.</summary>
    public long Succeeded => Volatile.Read(ref _succeeded);

    /// <summary>Gets the number of objects in parts that failed definitively.</summary>
    public long Failed => Volatile.Read(ref _failed);

    /// <summary>Gets the number of objects with no definitive response, for example after a timeout.</summary>
    public long Unconfirmed => Volatile.Read(ref _unconfirmed);

    internal void Record(int count, Exception? failure)
    {
        if (failure is null) Interlocked.Add(ref _succeeded, count);
        else if (IsUnconfirmed(failure)) Interlocked.Add(ref _unconfirmed, count);
        else Interlocked.Add(ref _failed, count);
    }

    // No definitive answer to the write: the server may have carried it out. A name that didn't resolve, a refused connection
    // and a failed TLS handshake come before the first byte of the request, so those are definitive failures.
    private static bool IsUnconfirmed(Exception failure) => failure is TimeoutException or OperationCanceledException or IOException
        or HttpRequestException { HttpRequestError: not (HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError) };
}
