// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Net.Sockets;

namespace Community.Zabbix.Proxy;

/// <summary>
/// The names an autoregistration row carries, looked up as upstream's proxy does (<c>zbx_gethost_by_ip</c>,
/// <c>zbx_getip_by_host</c>). A lookup that finds nothing, or takes longer than <see cref="Longest"/>, gives nothing: the row
/// goes without it.
/// </summary>
internal class ZabbixProxyNameLookup(TimeProvider time)
{
    /// <summary>How long one lookup may hold an agent's answer: Zabbix's default <c>Timeout</c>.</summary>
    internal static TimeSpan Longest { get; } = TimeSpan.FromSeconds(3);

    // interface.dns: a longer name is one the server would refuse the row for.
    private const int LongestName = 255;

    /// <summary>The name of an address.</summary>
    public async ValueTask<string?> NameOfAsync(IPAddress address, CancellationToken cancellationToken)
        => await WithinAsync(token => QueryAsync(address.ToString(), token), cancellationToken).ConfigureAwait(false) is { HostName: { Length: > 0 and <= LongestName } found } && !IPAddress.TryParse(found, out _) ? found : null;

    /// <summary>The address of a name.</summary>
    public async ValueTask<IPAddress?> AddressOfAsync(string host, CancellationToken cancellationToken)
        => await WithinAsync(token => QueryAsync(host, token), cancellationToken).ConfigureAwait(false) is { AddressList: [var first, ..] } ? first : null;

    /// <summary>One query of the system's resolver; a test answers its own.</summary>
    protected virtual Task<IPHostEntry> QueryAsync(string nameOrAddress, CancellationToken cancellationToken) => Dns.GetHostEntryAsync(nameOrAddress, cancellationToken);

    private async Task<IPHostEntry?> WithinAsync(Func<CancellationToken, Task<IPHostEntry>> query, CancellationToken cancellationToken)
    {
        using var deadline = new CancellationTokenSource(Longest, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        try
        {
            // The system's resolver may not hear the token; the wait ends either way.
            return await query(linked.Token).WaitAsync(linked.Token).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is SocketException or ArgumentException)
        {
            return null;                                                                      // nothing by that name or address
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }
}
