// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Generator;

/// <summary>
/// A field of the objects read that every <c>Get-</c> whose <c>filter</c> compares it takes as an array of its enum
/// (<c>status</c>: <c>-Status Disabled</c>), rather than only through <c>-Filter</c>.
/// </summary>
/// <param name="Wire">The field's wire name.</param>
/// <param name="Parameter">The parameter's name.</param>
/// <param name="Summary">The parameter's help sentence.</param>
internal sealed record GetFilter(string Wire, string Parameter, string Summary);
