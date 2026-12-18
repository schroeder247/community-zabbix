// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>
/// An API object's id, whichever object's it is: what code that takes any id reads its number through (a PowerShell
/// binding, a log line). <see cref="IZabbixId{TSelf}"/> is the id of one object (docs/adr/0034-typed-ids.md).
/// </summary>
public interface IZabbixId
{
    /// <summary>Gets the id's number, as the server keeps it.</summary>
    ulong Value { get; }
}
