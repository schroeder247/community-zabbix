// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Unpublishes what a running session provisioned: its items and, if <c>Initialize-ZbxAgentHost</c>
/// created it, its host.</para>
/// <para type="description">
/// Only ever removes what <c>Initialize-</c>/<c>Publish-ZbxAgentHost</c> recorded on the session as put on the server:
/// every tracked item always, the interface and host only when <c>Initialize-ZbxAgentHost</c> created them — a host
/// that already existed before <c>Initialize-ZbxAgentHost</c> ran is never deleted. With <c>-Stale</c> it removes only the
/// items it created for a key the session no longer answers, asking for each by name, and keeps the host. Supports
/// <c>-WhatIf</c> and <c>-Confirm</c> (ConfirmImpact High, so it asks by default).
/// </para>
/// </summary>
/// <remarks>
/// Only ever removes what the session's own <see cref="ZabbixAgentHostRecord"/> says this bookkeeping put on the
/// server: every tracked item always, the interface and host only when this bookkeeping is the one that created
/// them — an <c>Initialize-ZbxAgentHost</c> onto an already-existing host never deletes that host. <c>Unpublish</c>, the
/// pair of <c>Publish</c>, not <c>Clear</c>, which empties a container and keeps it (Learn, "Approved Verbs for
/// PowerShell Commands").
/// </remarks>
[Cmdlet(VerbsData.Unpublish, "ZbxAgentHost", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.High)]
public sealed class UnpublishZbxAgentHostCommand : ZabbixAgentHostCommand
{
    /// <summary>Unpublishes without the confirmation prompt <c>ConfirmImpact.High</c> otherwise asks for; <c>-WhatIf</c> and an explicit <c>-Confirm</c> still apply.</summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    /// <summary>
    /// Removes only the items <c>Initialize-</c>/<c>Publish-ZbxAgentHost</c> created for a key the session no longer answers,
    /// each confirmed by name (their history goes with them), and keeps the host and the other items.
    /// </summary>
    [Parameter]
    public SwitchParameter Stale { get; set; }

    /// <inheritdoc/>
    protected override void ProcessRecord()
    {
        ZabbixAgentSession session = Session;
        if (!TryGetRecord(session, out ZabbixAgentHostRecord? record)) return;
        if (Stale)
        {
            List<KeyValuePair<string, ulong>> stale = [.. ZabbixAgentHostProvisioning.StaleItems(record, session.ProvisionedKeys)
                .Where(item => ShouldProcessUnlessForced($"item '{item.Key}' ({item.Value}) on host '{record.HostName}'", "Remove stale agent host item", Force))];
            if (stale.Count > 0) TryRun(cancellationToken => ZabbixAgentHostProvisioning.RemoveItemsAsync(ZabbixClient, record, stale, cancellationToken), session.Name);
            return;
        }
        if (!ShouldProcessUnlessForced(record.HostName, "Unpublish agent host", Force)) return;

        if (TryRun(cancellationToken => ZabbixAgentHostProvisioning.ClearAsync(ZabbixClient, record, cancellationToken), session.Name))
            session.HostRecord = null;
    }
}
