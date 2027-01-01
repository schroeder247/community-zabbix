// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Generator;

/// <summary>A get option every <c>Get-</c> whose parameters carry it takes as a switch (<c>editable</c>: <c>-Editable</c>).</summary>
/// <param name="Wire">The option's wire name; the option is an API flag.</param>
/// <param name="Parameter">The switch's name.</param>
/// <param name="Summary">The switch's help sentence.</param>
/// <param name="TakesFalse">Whether false asks for something of its own (<c>acknowledged</c>: only the unacknowledged ones), so <c>-Acknowledged:$false</c> is sent.</param>
internal sealed record GetSwitch(string Wire, string Parameter, string Summary, bool TakesFalse = false);
