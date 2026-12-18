// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>
/// Specifies how the server is to reach an agent a proxy offers for registration: an <c>auto registration</c> row's
/// <c>flags</c> (<c>ZBX_CONN_DEFAULT</c>, <c>ZBX_CONN_IP</c>, <c>ZBX_CONN_DNS</c>).
/// </summary>
public enum ZabbixProxyAutoregistrationConnection
{
    /// <summary>By its address or its name, as the server chooses (<c>ZBX_CONN_DEFAULT</c>, 0 on the wire).</summary>
    Default = 0,

    /// <summary>By its address only (<c>ZBX_CONN_IP</c>, 1 on the wire).</summary>
    IP = 1,

    /// <summary>By its name only (<c>ZBX_CONN_DNS</c>, 2 on the wire).</summary>
    Dns = 2,
}
