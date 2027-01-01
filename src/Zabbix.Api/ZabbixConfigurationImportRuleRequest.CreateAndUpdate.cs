// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Requests;

public sealed partial record ZabbixConfigurationImportRuleRequest
{
    /// <summary>
    /// Gets the rules an import follows when the caller names none: create what is missing and update what exists, for
    /// every kind of object each supported version imports, and delete nothing.
    /// </summary>
    /// <value>
    /// Host and template groups, hosts, templates, template dashboards, items, triggers, graphs, discovery rules, web
    /// scenarios, value maps, maps, images and media types are created and updated; a template link that is missing is
    /// created. Dashboards and global regular expressions, which only Zabbix 8.0 imports, are left out, so the same rules
    /// work on every supported version.
    /// </value>
    /// <remarks>
    /// The rules are a record, so a variation is a <see langword="with"/> expression:
    /// <c>ZabbixConfigurationImportRuleRequest.CreateAndUpdate with { Items = new() { CreateMissing = true, UpdateExisting = true, DeleteMissing = true } }</c>.
    /// </remarks>
    public static ZabbixConfigurationImportRuleRequest CreateAndUpdate { get; } = new()
    {
        HostGroups = new() { CreateMissing = true, UpdateExisting = true },
        TemplateGroups = new() { CreateMissing = true, UpdateExisting = true },
        Hosts = new() { CreateMissing = true, UpdateExisting = true },
        Templates = new() { CreateMissing = true, UpdateExisting = true },
        TemplateLinkage = new() { CreateMissing = true },
        TemplateDashboards = new() { CreateMissing = true, UpdateExisting = true },
        Items = new() { CreateMissing = true, UpdateExisting = true },
        Triggers = new() { CreateMissing = true, UpdateExisting = true },
        Graphs = new() { CreateMissing = true, UpdateExisting = true },
        DiscoveryRules = new() { CreateMissing = true, UpdateExisting = true },
        HttpTests = new() { CreateMissing = true, UpdateExisting = true },
        ValueMaps = new() { CreateMissing = true, UpdateExisting = true },
        Maps = new() { CreateMissing = true, UpdateExisting = true },
        Images = new() { CreateMissing = true, UpdateExisting = true },
        MediaTypes = new() { CreateMissing = true, UpdateExisting = true },
    };
}
