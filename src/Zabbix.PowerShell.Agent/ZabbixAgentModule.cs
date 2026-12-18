// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Management.Automation.Runspaces;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// Manages the Community.Zabbix.Agent module's lifetime: <c>Import-Module Community.Zabbix.Agent</c> refuses a
/// Community.Zabbix of another build (<see cref="ZabbixModuleFamily"/>) and answers the listener's references from the copy its folder carries for the running platform (<see cref="ZabbixModulePlatformAssemblies"/>);
/// <c>Remove-Module Community.Zabbix.Agent</c> stops the agent sessions it started in that runspace; the connections and the other
/// modules' sessions belong to the module Community.Zabbix and live on (its own removal closes the whole context).
/// </summary>
public sealed class ZabbixAgentModule : IModuleAssemblyInitializer, IModuleAssemblyCleanup
{
    /// <inheritdoc/>
    /// <remarks>
    /// Refuses a Community.Zabbix of another build (<see cref="ZabbixModuleFamily"/>) before anything of its internals is
    /// reached, then registers the platform's assemblies, once per process.
    /// </remarks>
    public void OnImport()
    {
        ZabbixModuleFamily.Verify(typeof(ZabbixAgentModule).Assembly, "Community.Zabbix.Agent");
        PlatformAssemblies.Register();
    }

    /// <inheritdoc/>
    public void OnRemove(PSModuleInfo psModuleInfo)
    {
        if (Runspace.DefaultRunspace is { } runspace && ZabbixContext.TryGet(runspace, out ZabbixContext? context))
            context.Sessions.RetireFrom(typeof(ZabbixAgentModule).Assembly);
    }

    // Registered once per process: the type initializer runs on the first import that passed the family check, and an
    // import again (Import-Module -Force) finds it run. A type of its own, so that the module's type initializer reaches
    // nothing of Community.Zabbix's internals before the check.
    private static class PlatformAssemblies
    {
        static PlatformAssemblies() => ZabbixModulePlatformAssemblies.Register(typeof(ZabbixAgentModule).Assembly);

        // Touching the type runs its initializer; nothing else to do.
        internal static void Register()
        {
        }
    }
}
