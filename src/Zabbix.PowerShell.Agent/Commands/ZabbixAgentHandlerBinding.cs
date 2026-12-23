// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>One key name/scriptblock binding built by <c>New-ZbxAgentHandler</c>, for piping into <c>Register-ZbxAgentHandler</c>.</summary>
public sealed record ZabbixAgentHandlerBinding
{
    /// <summary>
    /// Gets the name of the item key the scriptblock answers, without parameters and wildcards: a name, as
    /// <see cref="ZabbixItemDictionary"/> keys its handlers, and not an item key.
    /// </summary>
    public required string KeyName { get; init; }

    /// <summary>Gets the scriptblock: it receives the dispatched <see cref="ZabbixItemKey"/> as its first argument, and its last output value becomes the answer.</summary>
    public required ScriptBlock ScriptBlock { get; init; }

    /// <summary>The values the scriptblock receives after the key (<c>New-ZbxAgentHandler -ArgumentList</c>): data, never code.</summary>
    public IReadOnlyList<object?> ArgumentList { get; init; } = [];

    /// <summary>
    /// The scriptblock as <c>New-ZbxAgentHandler</c> took it, with its <c>$using:</c> values and the session's language mode;
    /// <see langword="null"/> for a binding built another way, which the command that starts or registers it takes then.
    /// </summary>
    internal Sessions.ZabbixHandlerScript? Script { get; init; }
}
