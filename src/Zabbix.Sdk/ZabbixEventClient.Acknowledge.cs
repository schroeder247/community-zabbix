// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

public partial class ZabbixEventClient
{
    /// <summary>
    /// <c>event.acknowledge</c> over the events <paramref name="request"/> names, split into batches: each batch is the
    /// request with its part of the event ids, in one call.
    /// </summary>
    /// <param name="request">What to do, and to which events.</param>
    /// <param name="options">How to split the call into batches; <see langword="null"/> for the client's (<see cref="ZabbixClientOptions.Batch"/>).</param>
    /// <param name="cancellationToken">Cancels the calls.</param>
    /// <returns>The ids of the events the server acted on, in the order of the request's.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is <see langword="null"/>.</exception>
    /// <exception cref="ZabbixBatchException">A batch failed: the exception names the events done, those that failed and those not sent.</exception>
    public virtual Task<IReadOnlyList<ZabbixEventId>> AcknowledgeAsync(ZabbixEventAcknowledgeRequest request, ZabbixBatchOptions? options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ZabbixBatches.RunAsync("event.acknowledge", [.. request.EventIds], options ?? BatchDefaults, (batch, token) => AcknowledgeAsync(request with { EventIds = batch }, token), cancellationToken);
    }

    /// <summary>
    /// <c>event.acknowledge</c> over the events <paramref name="request"/> names, split into batches as
    /// <paramref name="configure"/> sets them.
    /// </summary>
    /// <param name="request">What to do, and to which events.</param>
    /// <param name="configure">Sets how to split the call into batches, starting from the client's options (<see cref="ZabbixClientOptions.Batch"/>).</param>
    /// <param name="cancellationToken">Cancels the calls.</param>
    /// <returns>The ids of the events the server acted on, in the order of the request's.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is <see langword="null"/>.</exception>
    /// <exception cref="ZabbixBatchException">A batch failed: the exception names the events done, those that failed and those not sent.</exception>
    public virtual Task<IReadOnlyList<ZabbixEventId>> AcknowledgeAsync(ZabbixEventAcknowledgeRequest request, Action<ZabbixBatchOptions> configure, CancellationToken cancellationToken = default)
        => AcknowledgeAsync(request, ZabbixBatchOptions.From(BatchDefaults, configure), cancellationToken);
}
