// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>One key/scriptblock binding built by <c>New-ZbxAgentHandler</c>, for piping into the <c>Register-Zbx*AgentHandler</c> commands.</summary>
public sealed record ZabbixAgentHandlerBinding
{
    /// <summary>Gets the item key's name (no wildcards: <see cref="ZabbixItemDictionary"/> keys by exact name).</summary>
    public required string Key { get; init; }

    /// <summary>Gets the scriptblock: it receives the dispatched <see cref="ZabbixItemKey"/> as its first argument, and its last output value becomes the answer.</summary>
    public required ScriptBlock ScriptBlock { get; init; }

    /// <summary>The values the scriptblock receives after the key (<c>New-ZbxAgentHandler -ArgumentList</c>): data, never code.</summary>
    public IReadOnlyList<object?> ArgumentList { get; init; } = [];
}
