// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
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
}
