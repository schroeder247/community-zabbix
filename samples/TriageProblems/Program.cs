// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix;
using Community.Zabbix.Requests;

// Lists the open problems of high severity or worse that nobody has acknowledged, most severe
// first. With --ack, it acknowledges them all, with a message, in one call.
string? endpoint = Environment.GetEnvironmentVariable("ZABBIX_URL");
string? token = Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN");
bool acknowledge = args is ["--ack"];
if (endpoint is null || token is null || (args.Length > 0 && !acknowledge))
{
    await Console.Error.WriteLineAsync("""
        Usage: dotnet run --project samples/TriageProblems [-- --ack]

        Set ZABBIX_URL to the frontend's address (http://localhost:8080/ on the lab) and ZABBIX_API_TOKEN to an API token.
        Without --ack the program only reads.
        """);
    return 2;
}

try
{
    await using var zabbix = new ZabbixClient(endpoint, token);

    var problems = await zabbix.Problems // open problems only, unless the query asks for p.Recent
        .Where(p => p.Severity.In(ZabbixSeverity.High, ZabbixSeverity.Disaster) && !p.Acknowledged)
        .Include(p => p.Tags)
        .ToListAsync();

    // The links are the frontend's own, by the routes of the server's version.
    ZabbixFrontend frontend = await zabbix.GetFrontendAsync();
    foreach (ZabbixProblem problem in problems.OrderByDescending(p => p.Severity))
    {
        string tags = string.Join(", ", (problem.Tags ?? []).Select(t => $"{t.Tag}={t.Value}"));
        Console.WriteLine($"{problem.Severity,-8} {problem.EventId,10}  {problem.Name}  [{tags}]");
        Console.WriteLine($"         {frontend.UriFor(problem).AbsoluteUri}");
    }
    Console.WriteLine(
        $"{problems.Count} open, unacknowledged problem(s) of high severity or worse at {endpoint}");

    if (acknowledge && problems.Count > 0)
    {
        // Actions combine as flags: acknowledge, and add a message to each problem's history.
        IReadOnlyList<ZabbixEventId> ids = [.. problems.Select(p => p.EventId!.Value)];
        await zabbix.Events.AcknowledgeAsync(new ZabbixEventAcknowledgeRequest(
            ZabbixEventActions.Acknowledge | ZabbixEventActions.Message,
            ids)
        {
            Message = "Seen by the on-call engineer; investigating.",
        });
        Console.WriteLine($"acknowledged {ids.Count}");
    }

    return 0;
}
catch (Exception failure) when (failure is ZabbixApiException or HttpRequestException)
{
    // The API refused the request, as it does a token it doesn't know, or the frontend can't be
    // reached.
    await Console.Error.WriteLineAsync($"failed: {failure.Message}");
    return 1;
}
