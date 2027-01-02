// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.PowerShell.Commands;

/// <summary>Specifies a kind of object <c>New-ZbxImportRule</c> makes a rule for.</summary>
public enum ZabbixImportObject
{
    /// <summary>Every kind of object the rule exists for.</summary>
    All = 0,

    /// <summary>Global dashboards.</summary>
    Dashboards = 1,

    /// <summary>Low-level discovery rules.</summary>
    DiscoveryRules = 2,

    /// <summary>Global regular expressions.</summary>
    GlobalRegularExpressions = 3,

    /// <summary>Graphs.</summary>
    Graphs = 4,

    /// <summary>Host groups.</summary>
    HostGroups = 5,

    /// <summary>Hosts.</summary>
    Hosts = 6,

    /// <summary>Web scenarios.</summary>
    HttpTests = 7,

    /// <summary>Images.</summary>
    Images = 8,

    /// <summary>Items.</summary>
    Items = 9,

    /// <summary>Network maps.</summary>
    Maps = 10,

    /// <summary>Media types.</summary>
    MediaTypes = 11,

    /// <summary>Dashboards of templates.</summary>
    TemplateDashboards = 12,

    /// <summary>Template groups.</summary>
    TemplateGroups = 13,

    /// <summary>The links between hosts or templates and the templates they use.</summary>
    TemplateLinkage = 14,

    /// <summary>Templates.</summary>
    Templates = 15,

    /// <summary>Triggers.</summary>
    Triggers = 16,

    /// <summary>Value maps.</summary>
    ValueMaps = 17,
}
