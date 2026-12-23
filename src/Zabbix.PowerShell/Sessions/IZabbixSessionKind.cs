// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.PowerShell.Sessions;

/// <summary>
/// A kind of session a parameter names: an agent, an active proxy, a passive proxy. <see cref="ZabbixSessionAttribute{TSession}"/>
/// binds one by name or as the object, and <see cref="ZabbixSessionCompleterAttribute{TSession}"/> offers the running ones.
/// </summary>
/// <typeparam name="TSelf">The session's own type.</typeparam>
internal interface IZabbixSessionKind<TSelf> : IZabbixSession
    where TSelf : class, IZabbixSessionKind<TSelf>
{
    /// <summary>The kind as a message names it (<c>agent</c>, <c>active-proxy</c>).</summary>
    static abstract string KindName { get; }
}
