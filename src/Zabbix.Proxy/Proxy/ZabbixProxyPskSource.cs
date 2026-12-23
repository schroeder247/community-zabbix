// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix.Listening;

namespace Community.Zabbix.Proxy;

/// <summary>The keys of the configuration a proxy holds now: its hosts' and autoregistration's.</summary>
internal sealed class ZabbixProxyPskSource(Func<ZabbixProxyConfiguration> configuration) : IZabbixPskSource
{
    public bool HasKeys => configuration().HasPsks;

    public string? FindKey(string identity) => configuration().FindPsk(identity);
}
