// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Tests LDAP/SAML connectivity and provisioning for a user directory (<c>userdirectory.test</c>).</para>
/// <para type="description"><c>-Request</c> is the typed <c>ZabbixUserDirectoryTestRequest</c>, cast from a hashtable — the connection, bind, search and test credentials the frontend's own test dialog sends.</para>
/// </summary>
[Cmdlet(VerbsDiagnostic.Test, "ZbxUserDirectory")]
[OutputType(typeof(ZabbixUserDirectoryTestResult))]
public sealed class TestZbxUserDirectoryCommand : ZabbixServerCmdlet
{
    /// <summary>The test request.</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true)]
    [ValidateNotNull]
    public ZabbixUserDirectoryTestRequest? Request { get; set; }

    /// <inheritdoc/>
    protected override void ProcessRecord()
    {
        if (TryRun(cancellationToken => ZabbixClient.UserDirectories.TestAsync(Request!, cancellationToken), out ZabbixUserDirectoryTestResult? result, Request))
            WriteObject(result);
    }
}
