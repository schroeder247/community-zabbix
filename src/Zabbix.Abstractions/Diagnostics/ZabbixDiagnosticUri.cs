// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0

namespace Community.Zabbix.Diagnostics;

/// <summary>Shared display form for log sinks, connection views and error targets.</summary>
internal static class ZabbixDiagnosticUri
{
    internal static Uri ForDisplay(Uri address)
        => !address.IsAbsoluteUri ? new Uri("(relative URL)", UriKind.Relative)
            : address.UserInfo.Length == 0 && address.Query.Length == 0 && address.Fragment.Length == 0 ? address
            : new UriBuilder(address) { UserName = "", Password = "", Query = "", Fragment = "" }.Uri;
}
