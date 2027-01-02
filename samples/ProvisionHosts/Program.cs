// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using Community.Zabbix;

// Creates hosts from a CSV file: one line per host, as name,ip,group,template. A host that exists
// is left alone, a group that's missing is created, and a template must exist. Run it again after
// editing the file: it only adds what's new. args: [file] | --cleanup [file], which deletes the
// file's hosts, and the file's groups that are then empty. Without a file, the hosts.csv beside the
// program, whose names are the sample's own.
string? endpoint = Environment.GetEnvironmentVariable("ZABBIX_URL");
string? token = Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN");
bool cleanup = args is ["--cleanup", ..];
string file = args.Skip(cleanup ? 1 : 0).FirstOrDefault()
    ?? Path.Combine(AppContext.BaseDirectory, "hosts.csv");
if (endpoint is null || token is null || args.Length > (cleanup ? 2 : 1) || !File.Exists(file))
{
    await Console.Error.WriteLineAsync($"""
        Usage: dotnet run --project samples/ProvisionHosts [-- <file>]
               dotnet run --project samples/ProvisionHosts -- --cleanup [<file>]

        Set ZABBIX_URL to the frontend's address (http://localhost:8080/ on the lab) and ZABBIX_API_TOKEN to an API token.
        The file has a line per host, as name,ip,group,template: {file}{(File.Exists(file) ? "" : ", which doesn't exist")}
        """);
    return 2;
}

await using var zabbix = new ZabbixClient(endpoint, token);

Dictionary<string, ZabbixHostGroupId> groups = new(StringComparer.Ordinal);
Dictionary<string, ZabbixTemplateId> templates = new(StringComparer.Ordinal);
int created = 0, existing = 0, skipped = 0, deleted = 0;

try
{
    foreach (string line in await File.ReadAllLinesAsync(file))
    {
        if (line.Length == 0 || line.StartsWith('#'))
            continue;
        string[] fields = line.Split(',', StringSplitOptions.TrimEntries);
        if (fields is not [string name, string ip, string group, string template]
            || !IPAddress.TryParse(ip, out IPAddress? address))
        {
            Console.WriteLine($"skipped: '{line}' is not name,ip,group,template");
            skipped++;
            continue;
        }

        if (cleanup)
        {
            if (await zabbix.Hosts.FindByNameAsync(name) is { HostId: { } existingId })
            {
                await zabbix.Hosts.DeleteAsync(existingId);
                Console.WriteLine($"deleted: {name}");
                deleted++;
            }

            groups.TryAdd(group, default);
            continue;
        }

        if (await zabbix.Hosts.ByName(name).ExistsAsync())
        {
            Console.WriteLine($"exists:  {name}");
            existing++;
            continue;
        }

        try
        {
            // The template is read first: a line that names one the server doesn't have is skipped
            // before its group is created.
            ZabbixTemplateId templateId = await TemplateIdAsync(template);
            ZabbixHostGroupId groupId = await GroupIdAsync(group);
            ZabbixHostId hostId = await zabbix.Hosts.CreateAsync(name, [groupId], h =>
            {
                h.Interfaces = [ZabbixInterface.Agent(address)];
                h.Templates = [templateId];
            });
            Console.WriteLine($"created: {name} ({hostId}) in {group}, with {template}");
            created++;
        }
        catch (ZabbixNotFoundException)
        {
            Console.WriteLine($"skipped: {name}: the server has no template '{template}'");
            skipped++;
        }
        catch (ZabbixApiException refused)
        {
            // The server's own words, and the next line still gets its turn.
            Console.WriteLine($"skipped: {name}: {refused.Message}");
            skipped++;
        }
    }

    if (cleanup)
    {
        // A group the file names goes when no host is left in it; one that still holds hosts isn't
        // the file's alone.
        foreach (string group in groups.Keys)
        {
            if (await zabbix.HostGroups.FindByNameAsync(group) is not { GroupId: { } groupId })
                continue;
            if (await zabbix.Hosts.Where(h => h.GroupId == groupId).AnyAsync())
            {
                Console.WriteLine($"kept:    host group {group}, which holds other hosts");
                continue;
            }

            try
            {
                await zabbix.HostGroups.DeleteAsync(groupId);
                Console.WriteLine($"deleted: host group {group}");
            }
            catch (ZabbixApiException refused)
            {
                // A maintenance period or an action can still name an empty group.
                Console.WriteLine($"kept:    host group {group}: {refused.Message}");
            }
        }

        Console.WriteLine($"{deleted} host(s) deleted at {endpoint}");
        return 0;
    }

    Console.WriteLine($"{created} created, {existing} existing, {skipped} skipped at {endpoint}");
    return skipped == 0 ? 0 : 1;
}
catch (Exception failure) when (failure is ZabbixApiException or HttpRequestException)
{
    await Console.Error.WriteLineAsync($"failed: {failure.Message}");
    return 1;
}

// Each group and template is read once, by name, and kept for the rest of the file.
async Task<ZabbixHostGroupId> GroupIdAsync(string name)
{
    if (groups.TryGetValue(name, out ZabbixHostGroupId id))
        return id;
    ZabbixHostGroup? found = await zabbix.HostGroups.FindByNameAsync(name);
    id = found is null ? await zabbix.HostGroups.CreateAsync(name) : found.GroupId!.Value;
    groups[name] = id;
    return id;
}

async Task<ZabbixTemplateId> TemplateIdAsync(string name)
{
    if (templates.TryGetValue(name, out ZabbixTemplateId id))
        return id;
    // throws ZabbixNotFoundException when there's none
    ZabbixTemplate template = await zabbix.Templates.GetByNameAsync(name);
    id = template.TemplateId!.Value;
    templates[name] = id;
    return id;
}
