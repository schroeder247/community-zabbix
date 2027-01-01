// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// Validates a <c>-KeyName</c> when it binds: an item key's name, without parameters (<c>app.queue</c>, not
/// <c>app.queue[orders]</c>), the rule the agent's item table holds a handler under
/// (<see cref="ZabbixItemDictionary"/>). A handler under anything else would never be asked, so the command refuses
/// it with the parameter named, before it registers anything or opens the handler's runspace.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
internal sealed class ZabbixAgentKeyNameAttribute : ValidateEnumeratedArgumentsAttribute
{
    /// <inheritdoc/>
    protected override void ValidateElement(object element)
    {
        string? text = (element is PSObject wrapped ? wrapped.BaseObject : element) as string;
        if (!IsKeyName(text))
            throw new ValidationMetadataException($"'{text}' is not an item key name: a name has no parameters (app.queue.depth, not app.queue.depth[orders]); the handler receives the request's parameters as its first argument's Parameters.");
    }

    /// <summary>Whether <paramref name="text"/> is an item key's name alone.</summary>
    /// <param name="text">The text.</param>
    public static bool IsKeyName(string? text)
        => !string.IsNullOrWhiteSpace(text) && ZabbixItemKey.TryParse(text, out ZabbixItemKey key) && key.Parameters.Count == 0 && key.Name == text;
}
