// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using Community.Zabbix;

// Creates hosts from a CSV file: one line per host, as name,ip,group,template. A host that exists is left alone, a group
// that's missing is created, and a template must exist. Run it again after editing the file: it only adds what's new.
string endpoint = Environment.GetEnvironmentVariable("ZABBIX_URL") ?? "https://zabbix.example/";
string token = Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")
    ?? throw new InvalidOperationException("Set ZABBIX_API_TOKEN to an API token.");
string file = args.Length > 0 ? args[0] : "hosts.csv";

await using var zabbix = new ZabbixClient(endpoint, token);

Dictionary<string, ZabbixHostGroupId> groups = new(StringComparer.Ordinal);
Dictionary<string, ZabbixTemplateId> templates = new(StringComparer.Ordinal);

foreach (string line in await File.ReadAllLinesAsync(file))
{
    if (line.Length == 0 || line.StartsWith('#')) continue;
    string[] fields = line.Split(',', StringSplitOptions.TrimEntries);
    if (fields is not [string name, string ip, string group, string template])
    {
        Console.WriteLine($"skipped: '{line}' is not name,ip,group,template");
        continue;
    }

    if (await zabbix.Hosts[name].ExistsAsync())
    {
        Console.WriteLine($"exists:  {name}");
        continue;
    }

    ZabbixHostGroupId groupId = await GroupIdAsync(group);
    ZabbixTemplateId templateId = await TemplateIdAsync(template);
    ZabbixHostId hostId = await zabbix.Hosts.CreateAsync(name, [groupId], h =>
    {
        h.Interfaces = [ZabbixInterface.Agent(IPAddress.Parse(ip))];
        h.Templates = [templateId];
    });
    Console.WriteLine($"created: {name} ({hostId}) in {group}, with {template}");
}

// Each group and template is read once, by name, and kept for the rest of the file.
async Task<ZabbixHostGroupId> GroupIdAsync(string name)
{
    if (groups.TryGetValue(name, out ZabbixHostGroupId id)) return id;
    var found = await zabbix.HostGroups.GetAsync(q => q.Filter.Name = [name]);
    id = found.Count > 0 ? found[0].GroupId!.Value : await zabbix.HostGroups.CreateAsync(name);
    groups[name] = id;
    return id;
}

async Task<ZabbixTemplateId> TemplateIdAsync(string name)
{
    if (templates.TryGetValue(name, out ZabbixTemplateId id)) return id;
    ZabbixTemplate template = await zabbix.Templates[name].GetAsync();   // throws ZabbixNotFoundException when there's none
    id = template.TemplateId!.Value;
    templates[name] = id;
    return id;
}
