// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0

namespace Community.Zabbix;

/// <summary>
/// Checks operations whose meaning depends on a join, a query mode or enrichment after the SQL query.
/// Both generated read verbs apply these before transport, including reads lowered from a typed query.
/// </summary>
internal static class ZabbixReadConditions
{
    // CItem::get adds history after selection. Only search has the special join for item_rtdata.error.
    internal static void Validate(ZabbixItemGetParameters parameters)
    {
        foreach (string field in parameters.Filter.Keys)
            if (field is "lastclock" or "lastns" or "lastvalue" or "prevvalue" or "error")
                throw Unsupported("item.get", "filter", field);
        foreach (string field in parameters.Search.Keys)
            if (field is "lastclock" or "lastns" or "lastvalue" or "prevvalue")
                throw Unsupported("item.get", "search", field);
    }

    internal static void Validate(ZabbixDiscoveryRuleGetParameters parameters)
    {
        if (parameters.Filter.ContainsKey("error")) throw Unsupported("discoveryrule.get", "filter", "error");
    }

    internal static void Validate(ZabbixImageGetParameters parameters)
    {
        if (parameters.Search.ContainsKey("image")) throw Unsupported("image.get", "search", "image");
    }

    internal static void Validate(ZabbixScriptGetParameters parameters)
    {
        if (parameters.Filter.ContainsKey("command")) throw Unsupported("script.get", "filter", "command");
    }

    internal static void Validate(ZabbixTemplateGetParameters parameters)
    {
        if (parameters.Filter.ContainsKey("link_type")) throw Unsupported("template.get", "filter", "link_type");
    }

    // CUser compares provisioned to a scalar. API_FILTER normalizes even a scalar to an array on 7.4+.
    internal static void Validate(ZabbixUserGetParameters parameters)
    {
        if (parameters.Filter.ContainsKey("provisioned")) throw Unsupported("user.get", "filter", "provisioned");
    }

    internal static void Validate(ZabbixUserMacroGetParameters parameters)
    {
        if (parameters.GlobalMacro == true)
        {
            if (parameters.HostMacroIds is not null || parameters.HostIds is not null || parameters.GroupIds is not null
                || parameters.TemplateIds is not null || parameters.Inherited == true
                || parameters.Filter.ContainsKey("hostmacroid") || parameters.Filter.ContainsKey("hostid"))
                throw new ArgumentException("Global macros cannot be restricted by host macro, host, template, group or inheritance.", nameof(parameters));
        }
        else if (parameters.GlobalMacroIds is not null || parameters.Filter.ContainsKey("globalmacroid"))
        {
            throw new ArgumentException("Filtering by globalmacroid requires GlobalMacro = true. Otherwise Zabbix returns host macros.", nameof(parameters));
        }
    }

    internal static void Validate(ZabbixHistoryGetParameters parameters)
    {
        ZabbixItemValueType type = parameters.ValueType ?? ZabbixItemValueType.Unsigned;
        foreach (string field in parameters.Filter.Keys)
        {
            if (field is "timestamp" or "source" or "severity" or "logeventid" && type != ZabbixItemValueType.Log
                || field == "value" && type is not (ZabbixItemValueType.Unsigned or ZabbixItemValueType.Float))
                throw Unsupported("history.get", "filter", field);
        }
        foreach (string field in parameters.Search.Keys)
        {
            if (field == "source" && type != ZabbixItemValueType.Log
                || field == "value" && type is not (ZabbixItemValueType.Character or ZabbixItemValueType.Text or ZabbixItemValueType.Log))
                throw Unsupported("history.get", "search", field);
        }
    }

    internal static void Validate(ZabbixEventGetParameters parameters)
    {
        if (parameters.Sort?.Any(static sort => sort.Field.Name == "rowscount") == true)
            throw new ArgumentException("Sorting by rowscount requires CountByObjectAsync.", nameof(parameters));
    }

    private static ArgumentException Unsupported(string method, string option, string field)
    {
        string action = (method, option, field) switch
        {
            ("history.get", _, "source" or "timestamp" or "severity" or "logeventid") => "Select log history to use this field.",
            ("history.get", "search", "value") => "Search values in character, text or log history.",
            ("history.get", "filter", "value") => "Filter numeric history by value. Use search for character, text or log history.",
            ("item.get", "filter", "error") => "Use search.error for a substring match, then compare the returned errors for equality.",
            ("image.get", _, _) => "Select the image data and compare it locally.",
            ("template.get", _, _) => "Read the template links and check each link's type.",
            _ => "Narrow the request with supported fields and match the returned records locally."
        };
        return new ArgumentException($"{method} cannot reliably apply {option}.{field} in this query. {action}");
    }
}
