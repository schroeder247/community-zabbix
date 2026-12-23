// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.ComponentModel.DataAnnotations;

namespace Community.Zabbix.Proxy;

/// <summary>
/// What a <see cref="ZabbixProxyUplink"/> announces beside the proxy's name: the protocol version it starts with, and the
/// session the server de-duplicates its history on. Each has a default, so an uplink needs none of them.
/// </summary>
public sealed class ZabbixProxyUplinkOptions
{
    /// <summary>
    /// Gets or sets the protocol version to announce first, which a server must share (its major.minor);
    /// <see cref="ZabbixProxyUplink.DefaultVersion"/> when <see langword="null"/>. An uplink adopts the version a refusing
    /// server names, unless <see cref="AdoptServerVersion"/> is <see langword="false"/>.
    /// </summary>
    public Version? Version { get; set; }

    /// <summary>
    /// Gets or sets whether the uplink takes the version a refusing server names and sends again under it;
    /// <see langword="true"/> by default. With <see langword="false"/> the uplink announces <see cref="Version"/> and nothing
    /// else, and the server's refusal is the answer: for a caller that was asked for one version and must not send another.
    /// </summary>
    public bool AdoptServerVersion { get; set; } = true;

    /// <summary>
    /// Gets or sets the session: 32 hex digits, the only length the server accepts. A new random one when
    /// <see langword="null"/>, as Zabbix's proxy makes one per process. The server reads only the length
    /// (<c>ZBX_SESSION_TOKEN_SIZE</c>) and refuses every request of a session of another, so an uplink refuses one when it
    /// is constructed.
    /// </summary>
    [StringLength(SessionLength, MinimumLength = SessionLength)]
    public string? Session { get; set; }

    /// <summary>The length of a session token, upstream's <c>ZBX_SESSION_TOKEN_SIZE</c>.</summary>
    internal const int SessionLength = 32;
}
