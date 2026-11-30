// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.PowerShell;

/// <summary>
/// The parameter set names the generated cmdlets share: a <c>Get-</c>'s four, and the three of a command that acts on
/// objects it names (<c>Set-</c>, <c>Remove-</c>: <see cref="ZabbixTargetCmdlet{TEntity}"/>).
/// </summary>
internal static class ZabbixParameterSets
{
    /// <summary>No selection: every object (up to <c>-Limit</c>).</summary>
    public const string All = "All";

    /// <summary>By id.</summary>
    public const string ById = "ById";

    /// <summary>
    /// By name, case-insensitive; on a <c>Get-</c> <c>*</c> and <c>?</c> are wildcards (<c>ZabbixNamePattern</c>), on a
    /// <c>Set-</c> or <c>Remove-</c> a name is exact.
    /// </summary>
    public const string ByName = "ByName";

    /// <summary>By the typed <c>*GetParameters</c> record: the whole <c>.get</c> grammar.</summary>
    public const string ByFilter = "ByFilter";

    /// <summary>A <c>Set-</c>'s or <c>Remove-</c>'s default: the objects come from the pipeline (objects, ids or names).</summary>
    public const string Pipeline = "Pipeline";
}
