// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix;
using Community.Zabbix.Requests;

// Lists the open problems of high severity or worse that nobody has acknowledged, most severe first. With --ack, it
// acknowledges them all, with a message, in one call.
string endpoint = Environment.GetEnvironmentVariable("ZABBIX_URL") ?? "https://zabbix.example/";
string token = Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")
    ?? throw new InvalidOperationException("Set ZABBIX_API_TOKEN to an API token.");
bool acknowledge = args.Contains("--ack");

await using var zabbix = new ZabbixClient(endpoint, token);

var problems = await zabbix.Problems.GetAsync(q =>
{
    q.Severities = [ZabbixSeverity.High, ZabbixSeverity.Disaster];
    q.Acknowledged = false;
    q.Recent = false;   // open problems only
    q.SelectTags = ZabbixOutput.Extend;
});

foreach (ZabbixProblem problem in problems.OrderByDescending(p => p.Severity))
{
    string tags = string.Join(", ", (problem.Tags ?? []).Select(t => $"{t.Tag}={t.Value}"));
    Console.WriteLine($"{problem.Severity,-8} {problem.EventId,10}  {problem.Name}  [{tags}]");
}
Console.WriteLine($"{problems.Count} unacknowledged problems");

if (acknowledge && problems.Count > 0)
{
    // Actions combine as flags: acknowledge, and add a message to each problem's history.
    IReadOnlyList<ZabbixEventId> ids = [.. problems.Select(p => p.EventId!.Value)];
    await zabbix.Events.AcknowledgeAsync(new ZabbixEventAcknowledgeRequest(ZabbixEventActions.Acknowledge | ZabbixEventActions.Message, ids)
    {
        Message = "Seen by the on-call engineer; investigating.",
    });
    Console.WriteLine($"acknowledged {ids.Count}");
}
