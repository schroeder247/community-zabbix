// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Management.Automation.Runspaces;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// Manages the module's lifetime in a runspace: <c>Import-Module</c> creates the runspace's <see cref="ZabbixContext"/>
/// (and with it the telemetry decision, read from the environment at import), <c>Remove-Module</c>
/// closes it and removes the watch jobs it started. Both run on the importing runspace's pipeline thread, where <see cref="Runspace.DefaultRunspace"/> is
/// that runspace. Importing also lends this module's folder to the sibling modules that require it and opens the module's
/// own load context to the module's OTLP export (<see cref="ZabbixModuleDependencies"/>), and refuses a session that
/// already holds an older release of an assembly this module ships in the default context under the same assembly version.
/// </summary>
public sealed class ZabbixModule : IModuleAssemblyInitializer, IModuleAssemblyCleanup
{
    /// <inheritdoc/>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "The context belongs to the runspace's table, which closes it with the runspace or on Remove-Module (OnRemove).")]
    public void OnImport()
    {
        ZabbixModuleDependencies.Register();
        ZabbixModuleDependencies.Verify();
        if (Runspace.DefaultRunspace is { } runspace) _ = ZabbixContext.Of(runspace);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The resolver the import registered stays registered for the life of the process: the siblings, which an import
    /// again finds loaded, and an assembly a command or another runspace loads later still resolve through it, and a
    /// handler can't be told which of them asked (<see cref="ZabbixModuleDependencies"/>).
    /// </remarks>
    public void OnRemove(PSModuleInfo psModuleInfo)
    {
        if (Runspace.DefaultRunspace is not { } runspace) return;
        // A watch job is in the session's job repository, which outlives the module: take it back out with the module.
        Commands.ZabbixWatchJob.RemoveAll(runspace);
        ZabbixContext.Close(runspace);
    }
}
