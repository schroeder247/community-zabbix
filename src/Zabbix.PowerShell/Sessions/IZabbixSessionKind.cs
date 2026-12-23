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
    static abstract string Kind { get; }

    /// <summary>
    /// Whether Tab offers <paramref name="session"/> to <paramref name="commandName"/>: every running session of the kind,
    /// unless a kind keeps two sorts under one type, as the agent sessions do.
    /// </summary>
    /// <param name="session">The running session.</param>
    /// <param name="commandName">The command being completed.</param>
    static virtual bool Offers(TSelf session, string commandName) => true;
}
