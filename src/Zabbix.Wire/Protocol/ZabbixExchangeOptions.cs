// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Protocol;

/// <summary>Specifies how an exchange that <see cref="ZabbixWireLink.AsExchange(ZabbixExchangeOptions)"/> returns treats a reply.</summary>
[Flags]
public enum ZabbixExchangeOptions
{
    /// <summary>A redirect reply isn't followed, and a reply is at most <see cref="ZabbixConnectionOptions.DefaultMaxPayloadBytes"/> (16 MiB).</summary>
    None = 0,

    /// <summary>
    /// A proxy group's redirect reply is followed, as the agent and <c>zabbix_sender</c> follow it
    /// (<c>zbx_comms_exchange_with_redirect</c>): the request is sent to the redirect's target once. A server never sends
    /// one, so a request to a server doesn't need it.
    /// </summary>
    FollowRedirects = 1,

    /// <summary>
    /// Accept a large reply such as a proxy's configuration (<c>zbx_tcp_recv_large</c>). Upstream allows 16 GiB.
    /// This reader uses one array, so the limit here is 2,147,483,591 bytes or a smaller
    /// <see cref="ZabbixConnectionOptions.MaxPayloadBytes"/>.
    /// </summary>
    AcceptLargeReplies = 2,
}
