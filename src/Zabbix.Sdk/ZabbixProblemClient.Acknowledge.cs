// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

public partial class ZabbixProblemClient
{
    /// <summary>
    /// <c>event.acknowledge</c>: acknowledges, closes, comments on, changes the severity of, suppresses or ranks problems.
    /// A problem is its event, so this is the events client's call, here beside the problems it acts on.
    /// </summary>
    /// <param name="request">What to do, and to which problems' events.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The ids of the events the server acted on.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is <see langword="null"/>.</exception>
    /// <exception cref="ZabbixApiException">The server answered <c>event.acknowledge</c> with an error (<see cref="ZabbixApiException.Kind"/> classifies it).</exception>
    /// <exception cref="HttpRequestException">The request could not be sent, or the server answered with an HTTP failure status.</exception>
    /// <exception cref="TimeoutException">The reply did not arrive within the call's deadline (<see cref="ZabbixClientOptions.Timeouts"/>).</exception>
    /// <exception cref="InvalidDataException">The reply is not the API's answer to this request.</exception>
    public virtual Task<IReadOnlyList<ZabbixEventId>> AcknowledgeAsync(ZabbixEventAcknowledgeRequest request, CancellationToken cancellationToken = default)
        => new ZabbixEventClient(Transport, ApiVersion).AcknowledgeAsync(request, cancellationToken);

    /// <summary><c>event.acknowledge</c> over the problems <paramref name="request"/> names, split into batches (the events client's call).</summary>
    /// <param name="request">What to do, and to which problems' events.</param>
    /// <param name="options">How to split the call into batches; <see langword="null"/> for the client's (<see cref="ZabbixClientOptions.Batch"/>).</param>
    /// <param name="cancellationToken">Cancels the calls.</param>
    /// <returns>The ids of the events the server acted on, in the order of the request's.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is <see langword="null"/>.</exception>
    /// <exception cref="ZabbixBatchException">A batch failed: the exception names the events done, those that failed and those not sent.</exception>
    public virtual Task<IReadOnlyList<ZabbixEventId>> AcknowledgeAsync(ZabbixEventAcknowledgeRequest request, ZabbixBatchOptions? options, CancellationToken cancellationToken = default)
        => new ZabbixEventClient(Transport, ApiVersion).AcknowledgeAsync(request, options ?? BatchDefaults, cancellationToken);

    /// <summary><c>event.acknowledge</c> over the problems <paramref name="request"/> names, split into batches as <paramref name="configure"/> sets them.</summary>
    /// <param name="request">What to do, and to which problems' events.</param>
    /// <param name="configure">Sets how to split the call into batches, starting from the client's options (<see cref="ZabbixClientOptions.Batch"/>).</param>
    /// <param name="cancellationToken">Cancels the calls.</param>
    /// <returns>The ids of the events the server acted on, in the order of the request's.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is <see langword="null"/>.</exception>
    /// <exception cref="ZabbixBatchException">A batch failed: the exception names the events done, those that failed and those not sent.</exception>
    public virtual Task<IReadOnlyList<ZabbixEventId>> AcknowledgeAsync(ZabbixEventAcknowledgeRequest request, Action<ZabbixBatchOptions> configure, CancellationToken cancellationToken = default)
        => AcknowledgeAsync(request, ZabbixBatchOptions.From(BatchDefaults, configure), cancellationToken);
}
