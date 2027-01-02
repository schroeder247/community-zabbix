// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Community.Zabbix.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// The LINQ chapter shows queries beside the requests they send. Each comparison here runs the query the page shows, its text
/// compared with the page's, against a fake API, and the calls the fake recorded are the page's requests.
/// </summary>
[Trait("Scope", "Repository")]
public sealed partial class DocumentedRequestsTests
{
    private static readonly string s_page = File.ReadAllText(Path.Combine(Repository.Root, "docs", "sdk", "03-linq-queries.md")).ReplaceLineEndings("\n");

    [Fact]
    public Task The_page_shows_the_request_of_a_filter_a_search_a_sort_and_a_projection()
        => Sends(zabbix => zabbix.Hosts
            .Where(h => h.Status == ZabbixHostStatus.Enabled && h.VisibleName.StartsWith("web"))
            .OrderBy(h => h.HostName)
            .Take(10)
            .Select(h => new { h.HostId, h.HostName })
            .ToListAsync());

    [Fact]
    public Task The_page_shows_the_request_of_tags_and_a_switch()
        => Sends(zabbix => zabbix.Problems
            .Where(p => p.Tags["team"] == "web" && !p.Acknowledged)
            .Where(p => p.Severity.In(ZabbixSeverity.High, ZabbixSeverity.Disaster))
            .ToListAsync());

    [Fact]
    public Task The_page_shows_the_two_requests_of_an_update()
        => Sends(zabbix => zabbix.Hosts
            .Where(h => h.VisibleName.StartsWith("tmp-"))
            .UpdateAsync(h => h.Status = ZabbixHostStatus.Disabled));

    private static async Task Sends(Func<ZabbixClient, Task> query, [CallerArgumentExpression(nameof(query))] string source = "")
    {
        FakeZabbixApi api = new FakeZabbixApi()
            .Reply(ZabbixApiMethod.HostGet, JsonElement.Parse("""[{"hostid":"10101"},{"hostid":"10102"}]"""))
            .Reply(ZabbixApiMethod.HostUpdate, JsonElement.Parse("""{"hostids":["10101","10102"]}"""))
            .Reply(ZabbixApiMethod.ProblemGet, JsonElement.Parse("[]"));
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).WithToken("tok").Build();
        await query(zabbix);

        string shown = Squeeze(source["zabbix => ".Length..]);
        Match comparison = Assert.Single(Comparison().Matches(s_page), match => Squeeze(match.Groups["query"].Value).Contains(shown, StringComparison.Ordinal));
        JsonNode?[] requests = [.. JsonBlock().Matches(comparison.Groups["requests"].Value).Select(block => JsonNode.Parse(block.Groups["json"].Value))];
        JsonNode?[] sent = [.. api.Calls.Where(call => call.Method != ZabbixApiMethod.ApiInfoGetVersion)
            .Select(call => new JsonObject { ["method"] = call.Method.Name, ["params"] = JsonNode.Parse(call.Parameters.GetRawText()) })];

        Assert.True(JsonNode.DeepEquals(new JsonArray(sent), new JsonArray(requests)),
            $"The page's requests aren't what the query sends:\n{string.Join("\n", sent.Select(call => call!.ToJsonString(s_indented)))}");
    }

    private static readonly JsonSerializerOptions s_indented = new() { WriteIndented = true };

    private static string Squeeze(string code) => Blank().Replace(code, string.Empty);

    [GeneratedRegex(@"\s+")]
    private static partial Regex Blank();

    [GeneratedRegex("""<div class="czb-compare">\n\n\*\*C#\*\*\n\n```csharp\n(?<query>.*?)```\n(?<requests>.*?)</div>""", RegexOptions.Singleline)]
    private static partial Regex Comparison();

    [GeneratedRegex(@"```json\n(?<json>.*?)```", RegexOptions.Singleline)]
    private static partial Regex JsonBlock();
}
