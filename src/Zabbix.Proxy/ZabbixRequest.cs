// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;

namespace Community.Zabbix;

/// <summary>
/// One framed request as the listener hands it to a handler. The default value is a value of zeros: an empty payload from
/// no peer (<see cref="Peer"/> is <see langword="null"/>) over an unencrypted connection.
/// </summary>
public readonly record struct ZabbixRequest
{
    private readonly ZabbixConnectionSecurity? _security;                                // null is unencrypted, so the default value says so too

    /// <summary>Initializes a request that arrived over an unencrypted connection.</summary>
    /// <param name="payload">The frame's payload.</param>
    /// <param name="peer">Who sent it.</param>
    public ZabbixRequest(ReadOnlyMemory<byte> payload, EndPoint? peer)
    {
        Payload = payload;
        Peer = peer;
    }

    /// <summary>Initializes a request with how its connection is protected.</summary>
    /// <param name="payload">The frame's payload.</param>
    /// <param name="peer">Who sent it.</param>
    /// <param name="security">How the connection is protected and who the peer proved to be.</param>
    /// <exception cref="ArgumentNullException"><paramref name="security"/> is <see langword="null"/>.</exception>
    public ZabbixRequest(ReadOnlyMemory<byte> payload, EndPoint? peer, ZabbixConnectionSecurity security)
        : this(payload, peer)
    {
        ArgumentNullException.ThrowIfNull(security);
        Security = security;
    }

    /// <summary>Gets the frame's payload.</summary>
    public ReadOnlyMemory<byte> Payload { get; init; }

    /// <summary>Gets who sent it.</summary>
    public EndPoint? Peer { get; init; }

    /// <summary>
    /// Gets how the connection the request arrived on is protected, and who the peer proved to be: the identity of its
    /// pre-shared key, or its certificate's issuer and subject. <see cref="ZabbixConnectionSecurity.Unencrypted"/> unless set.
    /// </summary>
    /// <exception cref="ArgumentNullException">The value set is <see langword="null"/>.</exception>
    public ZabbixConnectionSecurity Security
    {
        get => _security ?? ZabbixConnectionSecurity.Unencrypted;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _security = value == ZabbixConnectionSecurity.Unencrypted ? null : value;
        }
    }

    /// <summary>Gets the request's parts, as a tuple takes them: <c>var (payload, peer) = request</c>.</summary>
    /// <param name="payload">The frame's payload.</param>
    /// <param name="peer">Who sent it.</param>
    public void Deconstruct(out ReadOnlyMemory<byte> payload, out EndPoint? peer)
    {
        payload = Payload;
        peer = Peer;
    }
}
