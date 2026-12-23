// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
//
// Prints the host.get each sample query sends. No server: the executor only records the request.
using System.Text.Json;
using System.Text.Json.Serialization;
using Community.Zabbix.Prototype;

var hosts = new ZabbixHostsClient(new PrintingExecutor<ZabbixHost>([new() { HostId = 10084, TechnicalName = "web-01", VisibleName = "Web 01" }]));
var events = new ZabbixEventsClient(new PrintingExecutor<ZabbixEvent>([]));
var alerts = new ZabbixAlertsClient(new PrintingExecutor<ZabbixAlert>([]));
var noon = new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);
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

// 11. The get's own parameters: ranges sent exactly per service, lists, switches, flags
Show("11. event range (inclusive bounds)", events
    .Where(e => e.Clock >= noon.AddHours(-1) && e.Clock < noon && e.Source == ZabbixEventSource.Triggers)
    .Where(e => !e.Acknowledged && e.Severity.In(ZabbixSeverity.High, ZabbixSeverity.Disaster))
    .OrderByDescending(e => e.Clock).ToRequest());
Show("11b. alert range (strict bounds: the same C# sends one second wider)", alerts.Where(a => a.Clock >= noon.AddHours(-1) && a.Clock < noon).ToRequest());
Show("11c. sub-second bound rounds to what the server can compare", events.Where(e => e.Clock > noon.AddMilliseconds(500)).ToRequest());
Show("11d. empty range: no call", events.Where(e => e.EventId > 100UL && e.EventId < 101UL).ToRequest());
Show("11e. flag, id list, OR over a filter", hosts
    .Where(h => h.WithItems && h.GroupId.In(2UL, 4UL) && (h.Status == ZabbixHostStatus.Monitored || h.TechnicalName == "spare"))
    .ToRequest());

// 12. Tags: one tag's values OR (And/Or), across tags OR (Or), across tags AND, one tag's negatives AND
Show("12a. one tag ORed", hosts.Where(h => h.Tags["env"] == "prod" || h.Tags["env"] == "staging").Where(h => h.Tags["team"].Exists()).ToRequest());
Show("12b. across tags ORed", events.Where(e => e.Tags["service"] == "web" || e.Tags["scope"].Contains("avail")).ToRequest());
Show("12c. negatives ANDed", hosts.Where(h => h.Tags["env"] != "test" && h.Tags["env"] != "dev").ToRequest());
foreach ((string title, Action build) in new (string, Action)[]
{
    ("12d. tag negative in an OR", () => hosts.Where(h => h.Tags["env"] != "test" || h.Tags["team"] == "ops")),
    ("12e. one tag ANDed with a positive", () => hosts.Where(h => h.Tags["env"] == "a" && h.Tags["env"].Contains("b"))),
    ("12f. (a || b) && c over tags", () => hosts.Where(h => (h.Tags["a"] == "1" || h.Tags["b"] == "2") && h.Tags["c"] == "3")),
    ("12g. one value twice", () => events.Where(e => e.Source == ZabbixEventSource.Triggers && e.Source == ZabbixEventSource.Services)),
})
{
    try { build(); Console.WriteLine($"// {title}: no error?!"); }
    catch (ArgumentException e) { Console.WriteLine($"// {title}\nArgumentException: {e.Message}\n"); }
}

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
_ = hosts.Where(h => !h.WithItems);                                      // [CS0619] a presence flag has no 'without'
_ = hosts.Where(h => h.WithItems || h.Status == ZabbixHostStatus.Monitored); // [CS0619] a parameter ANDs: no '||'
_ = hosts.Where(h => h.GroupId != 2UL);                                  // [CS0619] no 'not in' on a list parameter
_ = events.Where(e => e.Clock != noon);                                  // [CS0619] a range can't exclude a value
_ = events.Where(e => e.Clock >= noon || e.EventId <= 5UL);              // [CS0619] two ranges AND
_ = hosts.Where(h => h.Tags["env"] == "prod" || h.Status == ZabbixHostStatus.Monitored); // [CS0619] tags AND with the filter
#endif

internal sealed class PrintingExecutor<T>(IReadOnlyList<T> rows) : IZabbixGetExecutor<T>
{
    public Task<IReadOnlyList<T>> GetAsync(ZabbixGetRequest request, CancellationToken cancellationToken) => Task.FromResult(rows);

    public Task<long> CountAsync(ZabbixGetRequest request, CancellationToken cancellationToken) => Task.FromResult((long)rows.Count);
}
