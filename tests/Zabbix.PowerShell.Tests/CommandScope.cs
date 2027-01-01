// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Reflection;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// The scope of a generated command, read from its parameters: the switch that is mandatory in a parameter set of its
/// own name (<c>-Global</c> in <c>Global</c>, on the user macro commands, whose global macros are a second id space).
/// The shape tests hold a scoped command to its object's shape and to the scope's beside it.
/// </summary>
internal static class CommandScope
{
    /// <summary>The scope's switch, or <see langword="null"/> for a command that has none.</summary>
    /// <param name="command">The cmdlet's class.</param>
    public static string? SwitchOf(Type command)
        => command.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .FirstOrDefault(property => property.PropertyType == typeof(SwitchParameter)
                && property.GetCustomAttributes<ParameterAttribute>(true).Any(use => use.Mandatory && use.ParameterSetName == property.Name))?.Name;

    /// <summary>
    /// Whether <paramref name="property"/> says which objects of the scope a <c>Set-</c> or <c>Remove-</c> acts on, and
    /// is no request field: the switch, and a parameter of the scope's two sets only beside the object's own selection
    /// sets (<c>-Name</c>, and the scope's ids).
    /// </summary>
    /// <param name="command">The cmdlet's class.</param>
    /// <param name="property">One of its parameters.</param>
    public static bool Selects(Type command, PropertyInfo property)
    {
        if (SwitchOf(command) is not { } scope) return false;
        return property.Name == scope || property.GetCustomAttributes<ParameterAttribute>(true)
            .All(use => use.ParameterSetName == ZabbixParameterSets.ByName || use.ParameterSetName == ZabbixParameterSets.ById || use.ParameterSetName == scope || use.ParameterSetName == scope + "ById");
    }
}
