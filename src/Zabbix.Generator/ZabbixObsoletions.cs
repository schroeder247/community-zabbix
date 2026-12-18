// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Generator;

/// <summary>
/// Provides the ids of the generated <c>[Obsolete]</c> members, each with its help page
/// (<c>docs/generator-diagnostics.md</c>), as the .NET libraries give theirs (<c>SYSLIB0001</c> and on): a caller who must
/// keep a deprecated field for an older server switches off that one id, not every obsoletion (CS0618). <c>ZBX1xxx</c> is
/// for obsoletions; <c>ZBX5xxx</c> is kept for <c>[Experimental]</c>.
/// </summary>
internal static class ZabbixObsoletions
{
    /// <summary>ZBX1001: a field Zabbix deprecates (<c>API_DEPRECATED</c>), still sent where the server takes it.</summary>
    public const string DeprecatedField = "ZBX1001";

    /// <summary>ZBX1002: a member renamed after a release, kept under its old name until the next major version.</summary>
    public const string RenamedMember = "ZBX1002";

    private const string Help = "https://github.com/schroeder247/community-zabbix/blob/main/docs/generator-diagnostics.md#";

    /// <summary>The attribute, its message a sentence, with the id and a link to the id's page.</summary>
    /// <param name="message">The message, already a C# literal.</param>
    /// <param name="id">The id, one of the constants here.</param>
    public static string Attribute(string message, string id)
        => "[global::System.Obsolete(" + message + ", DiagnosticId = \"" + id + "\", UrlFormat = \"" + Help + "zbx" + id.Substring(3) + "\")]";
}
