// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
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
    /// server names.
    /// </summary>
    public Version? Version { get; set; }

    /// <summary>
    /// Gets or sets the session: 32 hex digits, the only length the server accepts. A new random one when
    /// <see langword="null"/>, as Zabbix's proxy makes one per process.
    /// </summary>
    public string? Session { get; set; }
}
