// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.PowerShell;

/// <summary>
/// The parameter set names the generated cmdlets share: a <c>Get-</c>'s four, the three of a command that acts on objects
/// it names (<c>Set-</c>, <c>Remove-</c>: <see cref="ZabbixTargetCmdlet{TEntity}"/>), and a <c>New-</c>'s two.
/// </summary>
internal static class ZabbixParameterSets
{
    /// <summary>No selection: every object (<c>-First</c> and <c>-Skip</c> page them).</summary>
    public const string All = "All";

    /// <summary>By id.</summary>
    public const string ById = "ById";

    /// <summary>
    /// By name, exact, as Zabbix stores it; on a <c>Get-</c> <c>*</c> and <c>?</c> are wildcards (<c>ZabbixNamePattern</c>), on a
    /// <c>Set-</c> or <c>Remove-</c> a name is exact.
    /// </summary>
    public const string ByName = "ByName";

    /// <summary>By the typed <c>*GetParameters</c> record: the whole <c>.get</c> grammar.</summary>
    public const string ByFilter = "ByFilter";

    /// <summary>A <c>Set-</c>'s or <c>Remove-</c>'s default: the objects come from the pipeline (objects, ids or names).</summary>
    public const string Pipeline = "Pipeline";

    /// <summary>A generated <c>New-</c>'s default: every field the server requires is a mandatory parameter.</summary>
    public const string Fields = "Fields";

    /// <summary>
    /// A generated <c>New-</c> given <c>-AdditionalProperty</c>: every field parameter is optional, as the hashtable may
    /// carry a required field, which the command checks once it is merged.
    /// </summary>
    public const string AdditionalProperty = "AdditionalProperty";
}
