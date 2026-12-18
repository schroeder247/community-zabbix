// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;

namespace Community.Zabbix;

/// <summary>
/// One framed request as the listener hands it to a handler. The default value is a value of zeros: an empty payload from
/// no peer (<see cref="Peer"/> is <see langword="null"/>).
/// </summary>
public readonly record struct ZabbixRequest
{
    /// <summary>Initializes a request.</summary>
    /// <param name="payload">The frame's payload.</param>
    /// <param name="peer">Who sent it.</param>
    public ZabbixRequest(ReadOnlyMemory<byte> payload, EndPoint? peer)
    {
        Payload = payload;
        Peer = peer;
    }

    /// <summary>Gets the frame's payload.</summary>
    public ReadOnlyMemory<byte> Payload { get; init; }

    /// <summary>Gets who sent it.</summary>
    public EndPoint? Peer { get; init; }

    /// <summary>Gets the request's parts, as a tuple takes them: <c>var (payload, peer) = request</c>.</summary>
    /// <param name="payload">The frame's payload.</param>
    /// <param name="peer">Who sent it.</param>
    public void Deconstruct(out ReadOnlyMemory<byte> payload, out EndPoint? peer)
    {
        payload = Payload;
        peer = Peer;
    }
}
