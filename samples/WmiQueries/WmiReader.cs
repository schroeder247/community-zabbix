// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management;
using System.Runtime.Versioning;

namespace WmiQueries;

/// <summary>
/// Runs a named query through System.Management, on this machine or another. Another machine is
/// reached over DCOM with every packet signed and encrypted, as the agent's account, or as the
/// account in <c>ZABBIX_WMI_USER</c> and <c>ZABBIX_WMI_PASSWORD</c>: never one written in a key or
/// in <c>queries.json</c>.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WmiReader
{
    /// <summary>
    /// The reader <see cref="WmiItems"/> takes, for <paramref name="settings"/>' machine and
    /// timeout.
    /// </summary>
    public static Func<WmiQuery, IReadOnlyList<WmiRow>> For(WmiSettings settings)
        => query => Read(settings, query);

    private static List<WmiRow> Read(WmiSettings settings, WmiQuery query)
    {
        var scope = new ManagementScope(
            $@"\\{settings.Machine}\{query.Namespace}",
            Connection(settings.Machine));
        scope.Connect();
        var enumeration = new System.Management.EnumerationOptions
        {
            Timeout = settings.Timeout,
            ReturnImmediately = true,
            Rewindable = false
        };
        using var searcher = new ManagementObjectSearcher(
            scope,
            new ObjectQuery(query.Query),
            enumeration);
        using ManagementObjectCollection results = searcher.Get();
        var rows = new List<WmiRow>();
        foreach (ManagementBaseObject result in results)
        {
            using (result)
            {
                rows.Add(
                    new WmiRow(
                    [
                        .. result.Properties.Cast<PropertyData>()
                            .Select(property => new WmiProperty(property.Name, property.Value))
                    ]));
            }
        }

        return rows;
    }

    private static ConnectionOptions Connection(string machine)
    {
        var options = new ConnectionOptions
        {
            Authentication = AuthenticationLevel.PacketPrivacy,
            Impersonation = ImpersonationLevel.Impersonate
        };
        // Windows refuses credentials for this machine: they're for another one only.
        if (machine != "."
            && Environment.GetEnvironmentVariable("ZABBIX_WMI_USER") is { Length: > 0 } user)
        {
            options.Username = user;
            options.Password = Environment.GetEnvironmentVariable("ZABBIX_WMI_PASSWORD");
        }

        return options;
    }
}
