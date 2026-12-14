// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
//
// Prints the host.get each sample query sends. No server: the executor only records the request.
using System.Text.Json;
using System.Text.Json.Serialization;
using Community.Zabbix.Prototype;

var hosts = new ZabbixHostsClient(new PrintingExecutor());
JsonSerializerOptions json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
void Show(string title, ZabbixGetRequest? request)
    => Console.WriteLine($"// {title}\n{(request is null ? "(no call: nothing can match)" : JsonSerializer.Serialize(request, json))}\n");

// 1. Query syntax: filter AND search, sorted, limited, projected
var named =
    from h in hosts
    where h.Status == ZabbixHostStatus.Monitored && h.VisibleName.Contains("web")
    orderby h.VisibleName
    select new { h.HostId, h.VisibleName };
Show("1. query syntax", named.Take(10).ToRequest());

// 2. Method syntax; In; one field ORed with itself is one IN
Show("2. In and same-field OR", hosts
    .Where(h => h.TechnicalName == "web-01" || h.TechnicalName == "web-02" || h.TechnicalName.In("db-01"))
    .ToRequest());

// 3. Two fields ORed: searchByAny
Show("3. OR across fields", hosts.Where(h => h.TechnicalName == "web-01" || h.Status == ZabbixHostStatus.Unmonitored).ToRequest());

// 4. Search OR, and filter AND
Show("4. search any + filter", hosts
    .Where(h => (h.VisibleName.Contains("web") || h.Description.Contains("frontend")) && h.Status == ZabbixHostStatus.Monitored)
    .ToRequest());

// 5. Negated search: excludeSearch (De Morgan: !(a || b) is !a && !b)
Show("5. negated search", hosts.Where(h => !(h.VisibleName.Contains("test") || h.VisibleName.Contains("staging"))).ToRequest());

// 6. Mixed search kinds lower to wildcards
Show("6. StartsWith + Like", hosts.Where(h => h.TechnicalName.StartsWith("web") && h.Description.Like("*nginx*")).ToRequest());

// 7. AND of two INs on one field intersects; an empty intersection makes no call
Show("7. intersect", hosts.Where(h => h.Status.In(ZabbixHostStatus.Monitored, ZabbixHostStatus.Unmonitored)).Where(h => h.Status == ZabbixHostStatus.Monitored).ToRequest());
Show("7b. empty", hosts.Where(h => h.HostId.In(Array.Empty<ulong>())).ToRequest());

// 8. Select reads only what it uses; a use of the whole record sends extend
Show("8. select fields", hosts.Select(h => $"{h.VisibleName} ({h.TechnicalName})").ToRequest());
Show("8b. select whole", hosts.Select(h => new { Host = h, Upper = h.VisibleName.ToUpperInvariant() }).ToRequest());

// 9. Shapes that compile but one get can't send throw at Where, before any call
foreach ((string title, Action build) in new (string, Action)[]
{
    ("9a. (a || b) && c on the filter", () => hosts.Where(h => (h.HostId == 1 || h.Status == ZabbixHostStatus.Monitored) && h.TechnicalName == "x")),
    ("9b. a && !b on the search", () => hosts.Where(h => h.VisibleName.Contains("a") && !h.Description.Contains("b"))),
    ("9c. == \"\"", () => hosts.Where(h => h.VisibleName == "")),
})
{
    try { build(); Console.WriteLine($"// {title}: no error?!"); }
    catch (ArgumentException e) { Console.WriteLine($"// {title}\nArgumentException: {e.Message}\n"); }
}

// 10. await foreach by the pattern, and the explicit step to .NET LINQ
await foreach (ZabbixHost h in hosts.Where(h => h.Status == ZabbixHostStatus.Monitored)) Console.WriteLine($"// 10. read {h.VisibleName}");

#if SHOW_ERRORS
// Each line below is a compile error, with the message in brackets (CSxxxx) — see ADR 0032, "What the compiler refuses".
_ = hosts.Where(h => h.Status != ZabbixHostStatus.Monitored);          // [CS0619] no 'not equal'
_ = hosts.Where(h => h.HostId > 100);                                   // [CS0619] equality only
_ = hosts.Where(h => h.Status.Contains("1"));                           // [CS1929] status can't be searched
_ = hosts.Where(h => h.Description == "web");                           // [CS0619] description can't be filtered
_ = hosts.Where(h => h.TechnicalName == "a" || h.VisibleName.Contains("b")); // [CS0619] filter OR search
_ = hosts.Where(h => (h.HostId == 1 && h.Status == ZabbixHostStatus.Monitored) || h.HostId == 2); // [CS0619] OR over an AND
_ = hosts.Where(h => !(h.HostId == 1));                                  // [CS0619] filter has no NOT
_ = hosts.Where(h => h.VisibleName.Length > 3);                          // [CS1061] not a string: no Length
_ = hosts.Where(h => true);                                              // [CS0029] a bool isn't a condition
_ = hosts.OrderBy(h => h.Description);                                   // [CS1061] description can't be sorted
_ = hosts.Where(h => h.Status == ZabbixHostStatus.Monitored).Skip(10);   // [CS0619] no offset
_ = from h in hosts group h by h.Status;                                 // [CS1936] no GroupBy
_ = hosts.Where(h => h.Status == ZabbixHostStatus.Monitored).Where(h => h.VisibleName.ToString() == "x"); // [CS0029] no fallback to LINQ to Objects
#endif

internal sealed class PrintingExecutor : IZabbixGetExecutor<ZabbixHost>
{
    public Task<IReadOnlyList<ZabbixHost>> GetAsync(ZabbixGetRequest request, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<ZabbixHost>>([new() { HostId = 10084, TechnicalName = "web-01", VisibleName = "Web 01" }]);

    public Task<long> CountAsync(ZabbixGetRequest request, CancellationToken cancellationToken) => Task.FromResult(1L);
}
