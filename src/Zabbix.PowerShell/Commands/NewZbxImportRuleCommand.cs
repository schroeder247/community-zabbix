// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections;
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Builds the import rules for the -Rules of Import-ZbxConfiguration and Compare-ZbxConfiguration.</para>
/// <para type="description">
/// The rules say, for each kind of object in a configuration document, whether the import creates the ones the server does
/// not have, updates the ones it has, and deletes the ones the document leaves out. A kind no parameter names is left
/// alone. <c>All</c> stands for every kind a rule exists for. Without <c>-Rules</c>, an import creates and updates every kind
/// and deletes nothing, so build rules to do less than that, or to delete. Nothing is sent to the server, so the command
/// needs no connection.
/// </para>
/// </summary>
[Cmdlet(VerbsCommon.New, "ZbxImportRule")]
[OutputType(typeof(ZabbixConfigurationImportRuleRequest))]
public sealed class NewZbxImportRuleCommand : ZabbixCmdlet
{
    /// <summary>The kinds of object the import creates when the server does not have them.</summary>
    [Parameter]
    [ValidateNotNullOrEmpty]
    public ZabbixImportObject[]? CreateMissing { get; set; }

    /// <summary>The kinds of object the import changes to what the document says. Template links have no such rule: they are created or deleted.</summary>
    [Parameter]
    [ValidateNotNullOrEmpty]
    public ZabbixImportObject[]? UpdateExisting { get; set; }

    /// <summary>
    /// The kinds of object the import deletes when the document leaves them out of a host or template it holds: discovery
    /// rules, graphs, items, template dashboards, template links, triggers, value maps and web scenarios.
    /// </summary>
    [Parameter]
    [ValidateNotNullOrEmpty]
    public ZabbixImportObject[]? DeleteMissing { get; set; }

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        var rules = new Hashtable(StringComparer.Ordinal);
        Allow(rules, nameof(CreateMissing), CreateMissing);
        Allow(rules, nameof(UpdateExisting), UpdateExisting);
        Allow(rules, nameof(DeleteMissing), DeleteMissing);
        WriteResult(ZabbixJsonBinder.Bind(rules, ZabbixContracts.Of<ZabbixConfigurationImportRuleRequest>()));
    }

    private void Allow(Hashtable rules, string rule, ZabbixImportObject[]? kinds)
    {
        if (kinds is null) return;
        foreach (ZabbixImportObject kind in kinds.Contains(ZabbixImportObject.All) ? Enum.GetValues<ZabbixImportObject>().Where(kind => kind != ZabbixImportObject.All && Exists(kind, rule)) : kinds)
        {
            if (!Exists(kind, rule))
                ThrowTerminatingError(new ErrorRecord(new ArgumentException($"an import has no {rule} rule for {kind}: {string.Join(", ", Enum.GetValues<ZabbixImportObject>().Where(other => other != ZabbixImportObject.All && Exists(other, rule)))} have one"),
                    "ZabbixImportRuleNotSupported", ErrorCategory.InvalidArgument, kind));
            if (rules[kind.ToString()] is not Hashtable own) rules[kind.ToString()] = own = new Hashtable(StringComparer.Ordinal);
            own[rule] = true;
        }
    }

    // The request's own members say which kinds have which rule.
    private static bool Exists(ZabbixImportObject kind, string rule)
        => typeof(ZabbixConfigurationImportRuleRequest).GetProperty(kind.ToString())?.PropertyType.GetProperty(rule) is not null;
}
