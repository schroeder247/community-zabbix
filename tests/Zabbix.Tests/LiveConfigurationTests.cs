// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json.Nodes;

namespace Community.Zabbix.Tests;

/// <summary>
/// ADR 0023, section 2, against each lab server: an export of hosts the test creates, merged across more batches than
/// one, imports back unchanged, and a host's copy differs from it only by its name.
/// </summary>
public sealed class LiveConfigurationTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    // Hosts in one group, each with a trapper item, a tag and a macro, all under the scenario's prefix.
    private static async Task<(ZabbixHostGroupId Group, ZabbixHostId[] Hosts)> HostsAsync(LiveScope scope, int count)
    {
        var group = await scope.Server.HostGroups.CreateAsync(scope.Name("group"), Cancel);
        scope.Delete("hostgroup", [group]);
        var hosts = new List<ZabbixHostId>();
        for (int i = 0; i < count; i++)
        {
            var host = await scope.Server.Hosts.CreateAsync(new ZabbixHostCreateRequest(scope.Name("host-" + i), [new ZabbixHostGroupRequest { GroupId = group }])
            {
                Tags = [new ZabbixTagRequest { Tag = "role", Value = "web" }],
                Macros = [new ZabbixHostMacroRequest { Macro = "{$PORT}", Value = "8080" }],
            }, Cancel);
            scope.Delete("host", [host]);
            await scope.Server.RpcJsonAsync("item.create", $$"""{"hostid":"{{host}}","name":"{{scope.Name("orders")}}","key_":"orders.pending","type":2,"value_type":3,"trapper_hosts":"0.0.0.0/0,::/0"}""");
            hosts.Add(host);
        }
        return (group, [.. hosts]);
    }

    // The document without the UUIDs the server gives a host's parts, which a copy's parts have new.
    private static JsonNode WithoutIds(ZabbixConfigurationDocument document)
    {
        JsonNode root = JsonNode.Parse(document.ToString())!;
        void Strip(JsonNode? node)
        {
            switch (node)
            {
                case JsonObject value:
                    value.Remove("uuid");
                    foreach ((string _, JsonNode? child) in value.ToArray()) Strip(child);
                    break;
                case JsonArray array:
                    foreach (JsonNode? item in array) Strip(item);
                    break;
            }
        }
        Strip(root);
        return root;
    }

    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task An_export_merged_across_batches_imports_back_unchanged(string version)
    {
        await using LiveScope scope = LiveScope.Open(version, "export");
        (ZabbixHostGroupId group, ZabbixHostId[] hosts) = await HostsAsync(scope, 3);
        var options = new ZabbixConfigurationExportOptionRequest { HostGroups = [group], Hosts = hosts };

        ZabbixConfigurationDocument export = await scope.Server.Configuration.ExportDocumentAsync(options, 2, Cancel);
        await scope.Server.Configuration.ImportDocumentAsync(export, Cancel);
        ZabbixConfigurationDocument again = await scope.Server.Configuration.ExportDocumentAsync(options, 2, Cancel);

        JsonNode merged = JsonNode.Parse(export.ToString())!;
        Assert.Equal(3, merged["zabbix_export"]!["hosts"]!.AsArray().Count);
        Assert.Single(merged["zabbix_export"]!["host_groups"]!.AsArray());
        Assert.True(JsonNode.DeepEquals(merged, JsonNode.Parse(again.ToString())), export + "\n" + again);
        Assert.Equal(hosts.Order(), (await scope.Server.Hosts.ListAsync(q => q.GroupIds = [group], Cancel)).Select(host => host.HostId!.Value).Order());
    }

    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task A_copy_differs_from_its_source_only_by_its_name(string version)
    {
        await using LiveScope scope = LiveScope.Open(version, "copy");
        (ZabbixHostGroupId _, ZabbixHostId[] hosts) = await HostsAsync(scope, 1);
        string source = scope.Name("host-0");
        string name = scope.Name("copy");

        ZabbixHost copy = await scope.Server.Hosts.ByName(source).CopyAsync(name, Cancel);
        scope.Delete("host", [copy.HostId!.Value]);

        Assert.Equal(name, copy.HostName);
        Assert.NotEqual(hosts[0], copy.HostId);
        ZabbixConfigurationDocument original = await scope.Server.Configuration.ExportDocumentAsync(new ZabbixConfigurationExportOptionRequest { Hosts = [hosts[0]] }, Cancel);
        ZabbixConfigurationDocument copied = await scope.Server.Configuration.ExportDocumentAsync(new ZabbixConfigurationExportOptionRequest { Hosts = [copy.HostId!.Value.Value] }, Cancel);
        Assert.True(JsonNode.DeepEquals(WithoutIds(original), WithoutIds(copied.RenameHost(name, source))), original + "\n" + copied);
    }
}
