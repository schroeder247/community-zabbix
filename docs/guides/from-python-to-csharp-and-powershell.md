<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# From Python (`zabbix_utils` / `pyzabbix`) to clean C# and PowerShell

Most production Zabbix automation starts as Python scripts built on [`zabbix_utils`](https://github.com/zabbix/python-zabbix-utils)
or legacy `pyzabbix`. This guide translates **14 real-world automation tasks** side by side into:

- **Idiomatic C#** (compile-time LINQ queries, named resource methods, implicit ID/tuple conversions, `ZabbixBatch` + `ZabbixBatchProgress`, typed `ZabbixItemKey<T>`, Native AOT compatibility, and automatic `Authorization: Bearer` headers), and
- **PowerShell 7.6 one-liners and pipelines** (flat `-Filter` folding, `-Tag` hashtable shorthand, parameter aliases, `-WhatIf` previews, `-BatchSize` / `-ThrottleLimit`, native `-ProgressAction` tracking, and `Import-Csv` / `Export-Csv`).

- **Target versions:** Zabbix `7.0.33`, `7.4.17`, and `8.0.1`

## Quick translation map

| Python (`zabbix_utils` / `pyzabbix`) | C# (.NET SDK) | PowerShell (one-liner / pipeline) |
| --- | --- | --- |
| `zabbix_utils.ZabbixAPI(url)` + `login(token=...)` | `new ZabbixClient(url, token)` | `Connect-ZbxServer -Uri ... -ApiToken ...` |
| `api.api_version()` | `await zabbix.GetApiVersionAsync()` | `Get-ZbxContext` |
| `api.host.get({'selectInterfaces': ...})` | `zabbix.Hosts.Where(...).Select(...).ToListAsync()` | `Get-ZbxHost -Status Enabled -Include Tags` |
| Chunked `api.host.create(...)` loop | `zabbix.Hosts.CreateAsync(requests, options)` | `Import-Csv \| New-ZbxHost -BatchSize 50 -ThrottleLimit 4` |
| `api.host.massupdate` / `massadd` | `Query.UpdateAsync(...)` / `Query.MassAddAsync(...)` | `Get-ZbxHost \| Disable-ZbxHost` / `Add-ZbxHostTemplate` |
| `api.maintenance.create(...)` | `zabbix.Maintenances.CreateAsync(...)` | `New-ZbxMaintenance` |
| `api.problem.get` + `event.acknowledge` | `zabbix.Problems.Where(...).AcknowledgeAsync(...)` | `Get-ZbxProblem \| Confirm-ZbxProblem` |
| `Sender(...).send([ItemValue(...)])` | `wire.SendAsync(b => b.Add(...).Add(...))` | `Send-ZbxData` |
| `api.history.push(...)` (7.0+) | `zabbix.History.PushAsync(...)` | `Send-ZbxHistory` |
| `Getter(host, 10050).get(key)` | `wire.GetAgentItemAsync(host, key)` | `Get-ZbxAgentItem` |
| `api.configuration.export` / `importcompare` | `zabbix.Configuration.ExportAsync` / `ImportCompareAsync` | `Export-ZbxConfiguration` / `Compare-ZbxConfiguration` |
| `api.item.get` (unsupported audit) | `zabbix.Items.Where(...).Include(i => i.Hosts)` | `Get-ZbxItem -State NotSupported \| Export-Csv` |
| `api.trend.get` / `api.sla.getsli` | `EnumerateTrendsAsync(...)` / `Slas.GetSliAsync(...)` | `Get-ZbxTrend` / `Get-ZbxSli` |
| `api.role.create` / `correlation.create` / `proxygroup.get` | `Roles.CreateAsync` / `Correlations.CreateAsync` / `ProxyGroups.AsQuery()` | `New-ZbxRole` / `New-ZbxCorrelation` / `Get-ZbxProxyGroup` |

> [!TIP]
> Migrating legacy `pyzabbix` scripts to Zabbix 7.0+? Two breaking changes hit almost every script:
> 1. **Auth header:** Zabbix replaced the JSON body `auth` field with `Authorization: Bearer <token>`. Community Zabbix sends the header automatically and strips any `user:pass@` user info from URLs.
> 2. **Template groups:** Templates live in `templategroup` rather than `hostgroup`.

## Shared setup

All C# fragments below reuse these two clients (create once and reuse). The final standalone snippets (`ZabbixPushAgent.CreateBuilder` and `WebApplication.CreateBuilder`) include their own `using` lines so they run directly as `Program.cs`.

```csharp
using Community.Zabbix;

await using var zabbix = new ZabbixClient("https://zabbix.example/", Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);
await using var wire = new ZabbixWireClient("zabbix.example");
```

All PowerShell one-liners assume an active session:

```powershell
Import-Module Community.Zabbix
Connect-ZbxServer -Uri https://zabbix.example/ -ApiToken (Read-Host -AsSecureString 'API token')
```

---

## 1. Authenticate with API tokens and check the server version

### Python (`zabbix_utils`)

```python
import os
from zabbix_utils import ZabbixAPI

api = ZabbixAPI(url="https://zabbix.example/")
api.login(token=os.environ["ZABBIX_API_TOKEN"])
print(api.api_version())
```

### C#

```csharp
Version version = await zabbix.GetApiVersionAsync();
Console.WriteLine($"Connected to Zabbix {version}");
```

### PowerShell

```powershell
Get-ZbxContext
```

**Why it's cleaner:** No manual `logout()` boilerplate for token auth, strongly typed `System.Version` in C#, and a single `Get-ZbxContext` check in PowerShell. Secrets in PowerShell are accepted only as `SecureString` or `PSCredential`.

---

## 2. Search enabled hosts with tags and interfaces (and export CSV)

### Python (`zabbix_utils`)

```python
import csv

hosts = api.host.get(
    output=["hostid", "host", "name", "status"],
    filter={"status": 0},
    search={"name": "web"},
    selectInterfaces=["ip"],
    selectTags=["tag", "value"],
    sortfield="host",
)
with open("hosts-report.csv", "w", newline="") as f:
    w = csv.writer(f)
    w.writerow(["HostName", "VisibleName", "IP", "Tags"])
    for h in hosts:
        ip = h["interfaces"][0]["ip"] if h["interfaces"] else ""
        tags = "; ".join(f"{t['tag']}={t['value']}" for t in h["tags"])
        w.writerow([h["host"], h["name"], ip, tags])
```

### C#

```csharp
var hosts = await zabbix.Hosts
    .Where(h => h.Status == ZabbixHostStatus.Enabled && h.VisibleName.Contains("web"))
    .OrderBy(h => h.HostName)
    .Select(h => new { h.HostName, h.VisibleName, h.Tags, h.Interfaces })
    .ToListAsync();

await File.WriteAllLinesAsync("hosts-report.csv",
[
    "HostName,VisibleName,IP,Tags",
    .. hosts.Select(h =>
    {
        string ip = h.Interfaces?.FirstOrDefault()?.IP ?? "";
        string tags = string.Join("; ", (h.Tags ?? []).Select(t => $"{t.Tag}={t.Value}"));
        return $"{h.HostName},{h.VisibleName},{ip},\"{tags}\"";
    }),
]);
```

### PowerShell

```powershell
Get-ZbxHost -Status Enabled -DisplayName '*web*' -Include Tags -SortField HostName |
    Select-Object HostName, VisibleName, Status, @{ n = 'Tags'; e = { ($_.Tags | ForEach-Object { "$($_.Tag)=$($_.Value)" }) -join ', ' } } |
    Export-Csv ./hosts-report.csv
```

**Why it's cleaner:** C# compiles `.Where(...).OrderBy(...).Select(...)` into **one** JSON-RPC call—automatically translating `h.Tags` and `h.Interfaces` into `selectTags` / `selectInterfaces`—and rejects untranslatable predicates at compile time. In PowerShell, `-Status Enabled` is a condition in the API's `filter`, and combines with `-DisplayName '*web*'`.

---

## 3. Idempotent bulk CSV host provisioning with `Bisect` and live progress

### Python (`zabbix_utils`)

```python
import csv

groups = api.hostgroup.get(filter={"name": ["Linux servers"]})
group_id = groups[0]["groupid"] if groups else api.hostgroup.create(name="Linux servers")["groupids"][0]
existing = {h["host"] for h in api.host.get(output=["host"])}

with open("new-hosts.csv") as f:                 # Name,IP,Env
    rows = [r for r in csv.DictReader(f) if r["Name"] not in existing]

for i in range(0, len(rows), 50):
    payload = [{
        "host": r["Name"],
        "groups": [{"groupid": group_id}],
        "interfaces": [{"type": 1, "main": 1, "useip": 1, "ip": r["IP"], "dns": "", "port": "10050"}],
        "tags": [{"tag": "env", "value": r["Env"]}],
    } for r in rows[i:i + 50]]
    try:
        api.host.create(payload)
    except Exception as exc:
        print(f"Batch {i} failed: {exc}")
```

### C#

```csharp
using System.Net;
using Community.Zabbix.Requests;

ZabbixHostGroupId groupId = (await zabbix.HostGroups.FindByNameAsync("Linux servers"))?.GroupId
    ?? await zabbix.HostGroups.CreateAsync("Linux servers");
IReadOnlySet<string> existing = await zabbix.Hosts.AsQuery()
    .Select(h => h.HostName ?? "")
    .ToHashSetAsync(StringComparer.Ordinal);

List<ZabbixHostCreateRequest> requests =
[
    .. from line in File.ReadLines("new-hosts.csv").Skip(1)     // Name,IP,Env
       let cols = line.Split(',')
       where !existing.Contains(cols[0])
       select new ZabbixHostCreateRequest(cols[0], [groupId])
       {
           Interfaces = [ZabbixInterface.Agent(IPAddress.Parse(cols[1]))],
           Tags = [("env", cols[2])],
       },
];

var progress = new ZabbixBatchProgress();
try
{
    if (requests.Count > 0)     // the server refuses an empty create
    {
        await zabbix.Hosts.CreateAsync(requests, new ZabbixBatchOptions(progress)
        {
            BatchSize = 50,
            MaxDegreeOfParallelism = 4,
            FailurePolicy = ZabbixBatchFailurePolicy.Bisect,
        });
    }
}
catch (ZabbixBatchException<ZabbixHostCreateRequest> batch)
{
    foreach (var (req, err) in batch.Failures)
        Console.Error.WriteLine($"{req.HostName}: {err.Message}");
}
Console.WriteLine($"ok={progress.Succeeded} failed={progress.Failed} unconfirmed={progress.Unconfirmed}");
```

### PowerShell

The columns of a piped CSV file bind to the parameters of the same names, so this file isn't the `Name,IP,Env` one that the
Python and C# programs read:

```powershell
@'
Name,Group,InterfaceType,InterfaceIP
web-01,Linux servers,Agent,10.0.0.11
web-02,Linux servers,Agent,10.0.0.12
'@ | Set-Content ./new-hosts-by-parameter.csv

# Preview first:
Import-Csv ./new-hosts-by-parameter.csv | New-ZbxHost -WhatIf

# Apply in parallel batches with native PowerShell progress tracking (Bisect is the default):
Import-Csv ./new-hosts-by-parameter.csv | New-ZbxHost -BatchSize 50 -ThrottleLimit 4 -ProgressAction Continue
```

> [!NOTE]
> The host group must exist, and a host that exists already is refused and reported, where the other two programs skip it.
> Flat CSV strings like `"env=prod"` do not bind directly to `-Tag` (which expects hashtables or `{ Tag, Value }` objects). Omit `Tag` from plain CSV files or reshape it before piping.

**Why it's cleaner:** Implicit conversions turn `groupId` into a `ZabbixHostGroupRequest` and `("env", cols[2])` into a `ZabbixTagRequest`. `ZabbixBatchFailurePolicy.Bisect` isolates a single bad row instead of rolling back all 50, while `ZabbixBatchProgress` (C#) and `-ProgressAction` (PowerShell) track live progress with zero extra API calls.

---

## 4. Bulk updates: disable stale hosts, add tags safely, link templates, and clone

### Python (`zabbix_utils`)

```python
stale = api.host.get(search={"host": "tmp-"}, output=["hostid"])
if stale:
    api.host.massupdate(hosts=[{"hostid": h["hostid"]} for h in stale], status=1)

host = api.host.get(filter={"host": ["web-01"]}, output=["hostid"], selectTags=["tag", "value"])[0]
tags = host["tags"] + [{"tag": "owner", "value": "platform"}]
api.host.update(hostid=host["hostid"], tags=tags)

tpl_id = api.template.get(filter={"host": ["Linux by Zabbix agent active"]})[0]["templateid"]
web = api.host.get(search={"host": "web-"}, output=["hostid"])
api.host.massadd(hosts=[{"hostid": h["hostid"]} for h in web], templates=[{"templateid": tpl_id}])
```

### C#

```csharp
// Disable matching hosts in batches — no manual host.get loop or *Request import.
await zabbix.Hosts
    .Where(h => h.HostName.StartsWith("tmp-"))
    .WithBatchSize(100)
    .UpdateAsync(h => h.Status = ZabbixHostStatus.Disabled);

// Add a tag without wiping existing tags (Zabbix replaces the whole list on update).
await zabbix.Hosts.ByName("web-01").AddTagsAsync([("owner", "platform")]);

// Link a template directly on the LINQ query (no extra host.get or Requests namespace!).
ZabbixTemplate template = await zabbix.Templates.GetByNameAsync("Linux by Zabbix agent active");
await zabbix.Hosts
    .Where(h => h.HostName.StartsWith("web-"))
    .MassAddAsync(r => r.Templates = [new(template)]);
```

### PowerShell

```powershell
# Disable stale hosts (add -WhatIf to preview):
Get-ZbxHost -Name 'tmp-*' | Disable-ZbxHost

# Add multiple tags using hashtable shorthand without overwriting existing tags:
Add-ZbxTag -Host 'web-01' -Tag @{ team = 'platform'; tier = 'frontend' }

# Link a template to matching hosts:
Get-ZbxHost -Name 'web-*' | Add-ZbxHostTemplate -Template 'Linux by Zabbix agent active'

# Clone a host:
Copy-ZbxHost -Name 'web-01' -NewName 'web-03' -PassThru
```

**Why it's cleaner:** Notice **zero** `using Community.Zabbix.Requests;` in C#! `UpdateAsync` and `MassAddAsync` run straight on the LINQ query, `AddTagsAsync` keeps the tags a host has, and PowerShell's `-Tag @{ ... }` shorthand adds multiple tags in one call.

---

## 5. Schedule (one-time and recurring) and end maintenance windows

### Python (`zabbix_utils`)

```python
import time

now = int(time.time())
length = 2 * 3600
group_id = api.hostgroup.get(filter={"name": ["Web servers"]})[0]["groupid"]
api.maintenance.create(
    name="Patch web tier",
    active_since=now,
    active_till=now + length,
    groupids=[group_id],
    timeperiods=[{"timeperiod_type": 0, "start_date": now, "period": length}],
)
```

### C#

```csharp
ZabbixHostGroup group = await zabbix.HostGroups.GetByNameAsync("Web servers");
DateTimeOffset start = DateTimeOffset.UtcNow;

// One-time 2-hour window (no Requests namespace or manual tick truncation needed).
await zabbix.Maintenances.CreateAsync(
    "Patch web tier",
    start,
    start.AddHours(2),
    [ZabbixMaintenancePeriod.OneTime(start, TimeSpan.FromHours(2))],
    m => m.Groups = [new(group)]);

// Recurring weekly window: Saturdays at 22:00 for 4 hours.
await zabbix.Maintenances.CreateAsync(
    "Weekly patching",
    start,
    start.AddYears(1),
    [ZabbixMaintenancePeriod.Weekly(new TimeOnly(22, 0), TimeSpan.FromHours(4), ZabbixWeekdays.Saturday)],
    m => m.Groups = [new(group)]);

// Remove by query:
await zabbix.Maintenances.Where(m => m.Name == "Patch web tier").DeleteAsync();
```

### PowerShell

```powershell
$start = Get-Date
New-ZbxMaintenance -Name 'Patch web tier' -Group 'Web servers' -ActiveSince $start -ActiveTill $start.AddHours(2) `
    -TimePeriod (New-ZbxMaintenanceTimePeriod OneTime -StartDate $start -Period 2h)

# Tag-scoped maintenance (hashtable shorthand works here too):
New-ZbxMaintenance -Name 'Release window' -Host 'web-01' -Tag @{ env = 'prod' } -ActiveSince $start -ActiveTill $start.AddHours(1) `
    -TimePeriod (New-ZbxMaintenanceTimePeriod OneTime -StartDate $start -Period 1h)

# End it early:
Get-ZbxMaintenance -Name 'Patch web tier' | Remove-ZbxMaintenance -Confirm:$false
```

**Why it's cleaner:** `TimeSpan`, `DateTimeOffset`, `TimeOnly`, `ZabbixWeekdays.Saturday`, and `-Period 2h` replace Unix epoch math and integer `timeperiod_type` codes.

---

## 6. Triage open unacknowledged High/Disaster problems by tag

### Python (`zabbix_utils`)

```python
problems = api.problem.get(
    severities=[4, 5],
    acknowledged=False,
    tags=[{"tag": "team", "value": "web", "operator": 1}],
)
if problems:
    api.event.acknowledge(
        eventids=[p["eventid"] for p in problems],
        action=2 | 4,   # acknowledge + message
        message="Investigating incident",
    )
```

### C#

```csharp
await zabbix.Problems
    .Where(p => p.Tags["team"] == "web"
        && !p.Acknowledged
        && p.Severities.In(ZabbixSeverity.High, ZabbixSeverity.Disaster))
    .WithBatchSize(100)
    .AcknowledgeAsync(
        ZabbixEventActions.Acknowledge | ZabbixEventActions.Message,
        r => r.Message = "Investigating incident");
```

### PowerShell

```powershell
Get-ZbxProblem -Severity High, Disaster -Tag @{ team = 'web' } -Acknowledged:$false |
    Confirm-ZbxProblem -Message 'Investigating incident'
```

**Why it's cleaner:** All three filters—severity, tag equality, and unacknowledged status—execute server-side in one `problem.get` call. Acknowledging is a second call, `event.acknowledge`, which C# splits here into batches of 100. There are zero magic integers (`4`, `5`, `operator: 1`, `action: 6`).

---

## 7. Push metrics (single & batched Trapper, HTTP `history.push`) and poll agents

### Python (`zabbix_utils`)

```python
from zabbix_utils import Sender, Getter, ItemValue

sender = Sender(server="zabbix.example", port=10051)
sender.send([
    ItemValue("web-01", "app.requests", 42),
    ItemValue("web-01", "system.cpu.load[all,avg1]", 0.73),
])

api.history.push([{"host": "web-01", "key": "app.requests", "value": 42}])

uname = Getter(host="web-01", port=10050).get("system.uname")
print(uname.value)
```

### C#

```csharp
ZabbixItemKey<ulong> requests = new("app.requests");

// Single trapper push
await wire.SendAsync("web-01", requests, 42UL);

// Fluent batched trapper push (auto-framed by BatchSize / MaxBatchBytes)
await wire.SendAsync(b => b
    .Add("web-01", requests, 42UL)
    .Add("web-01", ZabbixItemKeys.Cpu.Load(), 0.73));

// HTTP API history.push (Zabbix 7.0+ — no TCP 10051 firewall rule needed)
await zabbix.History.PushAsync("web-01", requests, 42UL);

// Typed passive agent poll (like zabbix_get)
string uname = await wire.GetAgentItemAsync("web-01", ZabbixItemKeys.Host.Uname);
Console.WriteLine(uname);
```

### PowerShell

```powershell
# Trapper push (no API connection required when -Server is given):
Send-ZbxData -Server 'zabbix.example:10051' -Host 'web-01' -Key 'app.requests' -Value 42

# HTTP API history.push (Zabbix 7.0+; -Clock is mandatory):
Send-ZbxHistory 'web-01' 'app.requests' 42 -Clock (Get-Date)

# Passive agent read (multiple keys in one call):
Get-ZbxAgentItem 'web-01' 'system.cpu.load[all,avg1]', 'agent.ping'
```

**Why it's cleaner:** `ZabbixSendBatch.Add` chains fluently, `GetAgentItemAsync<T>` returns the typed value directly (`Task<string>`), and `ZabbixItemKeys` removes error-prone key strings.

---

## 8. Low-Level Discovery (LLD): master JSON snapshot + dependent prototypes

### Python (`zabbix_utils`)

```python
import json

host_id = api.host.get(filter={"host": ["web-01"]})[0]["hostid"]
master_id = api.item.create(
    hostid=host_id,
    name="Queues JSON snapshot",
    key_="queues.raw",
    type=2,
    value_type=4,
    trapper_hosts="10.0.0.0/8",
)["itemids"][0]
rule_id = api.discoveryrule.create(
    hostid=host_id,
    name="Discover queues",
    key_="queues.discovery",
    type=18,
    master_itemid=master_id,
    lld_macro_paths=[{"lld_macro": "{#QUEUE}", "path": "$.name"}],
)["itemids"][0]
api.itemprototype.create(
    hostid=host_id,
    ruleid=rule_id,
    name="Queue depth ({#QUEUE})",
    key_="queues.depth[{#QUEUE}]",
    type=18,
    value_type=0,
    master_itemid=master_id,
    preprocessing=[{"type": 12, "params": "$[?(@.name=='{#QUEUE}')].depth.first()", "error_handler": 1}],
)
Sender("zabbix.example", 10051).send([ItemValue("web-01", "queues.raw", json.dumps([{"name": "orders", "depth": 14}]))])
```

### C#

```csharp
using System.Net;
using Community.Zabbix.Requests;

ZabbixItemKey<string> raw = new("queues.raw");
ZabbixHost host = await zabbix.Hosts.GetByNameAsync("web-01");
if (host.HostId is { } hostId)
{
    ZabbixItemId masterId = await zabbix.Hosts.ById(hostId).Items.CreateAsync(
        raw, ZabbixItemType.Trapper,
        i => i.TrapperHosts = [IPNetwork.Parse("10.0.0.0/8")]);

    ZabbixDiscoveryRuleId ruleId = await zabbix.DiscoveryRules.CreateAsync(
        hostId, "Discover queues", ZabbixItemType.Dependent, ZabbixItemKey.Parse("queues.discovery"),
        r =>
        {
            r.MasterItemId = masterId;
            r.LowLevelDiscoveryMacroPaths = [new("{#QUEUE}", "$.name")];
        });

    await zabbix.ItemPrototypes.CreateAsync(new(
        hostId, ruleId, "Queue depth ({#QUEUE})",
        ZabbixItemType.Dependent, ZabbixItemKey.Parse("queues.depth[{#QUEUE}]"), ZabbixItemValueType.Float)
    {
        MasterItemId = masterId,
        Preprocessing =
        [
            new(ZabbixPreprocessingType.JsonPath)
            {
                Parameters = "$[?(@.name=='{#QUEUE}')].depth.first()",
                ErrorHandler = ZabbixPreprocessingErrorHandler.DiscardValue,
            },
        ],
    });
}

await wire.SendAsync("web-01", raw, """[{"name":"orders","depth":14},{"name":"billing","depth":3}]""");
```

### PowerShell

```powershell
$master = New-ZbxItem -Host 'web-01' -Name 'Queues JSON snapshot' -Type Trapper -Key 'queues.raw' -ValueType Text -TrapperHosts '10.0.0.0/8'
$rule = New-ZbxDiscoveryRule -Host 'web-01' -Name 'Discover queues' -Type Dependent -Key 'queues.discovery' -MasterItemId $master.ItemId `
    -LowLevelDiscoveryMacroPath (New-ZbxLldMacroPath -LowLevelDiscoveryMacro '{#QUEUE}' -Path '$.name')
New-ZbxItemPrototype -Host 'web-01' -RuleId $rule.ItemId -Name 'Queue depth ({#QUEUE})' -Type Dependent -Key 'queues.depth[{#QUEUE}]' `
    -ValueType Float -MasterItemId $master.ItemId `
    -Preprocessing (New-ZbxPreprocessingStep JsonPath '$[?(@.name==''{#QUEUE}'')].depth.first()' -ErrorHandler DiscardValue)
```

**Why it's cleaner:** `zabbix.Hosts.ById(hostId).Items.CreateAsync(raw, ...)` infers the value type from `ZabbixItemKey<string>`, `"{#QUEUE}"` converts implicitly to `ZabbixLldMacroName`, and numeric enum codes become readable names. Single quotes around the JSONPath in PowerShell keep `$` strictly literal. Full walkthrough: [LLD and dependent items](lld-and-dependent-items.md).

---

## 9. GitOps configuration-as-code: export YAML, validate, diff, and dry-run import

### Python (`zabbix_utils`)

```python
tpl_id = api.template.get(filter={"host": ["Linux by Zabbix agent"]})[0]["templateid"]
yaml_text = api.configuration.export(format="yaml", options={"templates": [tpl_id]})
with open("linux.yaml", "w") as f:
    f.write(yaml_text)

diff = api.configuration.importcompare(
    format="yaml",
    source=yaml_text,
    rules={"templates": {"createMissing": True, "updateExisting": True}},
)
print("Drift detected" if diff else "No changes")
```

### C#

```csharp
using Community.Zabbix.Requests;

ZabbixTemplate tpl = await zabbix.Templates.GetByNameAsync("Linux by Zabbix agent");
if (tpl.TemplateId is { } templateId)
{
    string yaml = await zabbix.Configuration.ExportAsync(
        new(ZabbixConfigurationFormat.Yaml, new() { Templates = [templateId] }));
    await File.WriteAllTextAsync("linux.yaml", yaml);

    var import = new ZabbixConfigurationImportRequest(
        ZabbixConfigurationFormat.Yaml,
        await File.ReadAllTextAsync("linux.yaml"),
        ZabbixConfigurationImportRuleRequest.CreateAndUpdate);

    ZabbixConfigurationComparison diff = await zabbix.Configuration.ImportCompareAsync(import);
    Console.WriteLine($"Templates added={diff.Templates?.Added?.Count ?? 0} updated={diff.Templates?.Updated?.Count ?? 0}");

    await zabbix.Configuration.ImportAsync(import);
}
```

### PowerShell

```powershell
$rules = New-ZbxImportRule -CreateMissing All -UpdateExisting All
Export-ZbxConfiguration -Template 'Linux by Zabbix agent' -Path ./linux.yaml
Test-ZbxConfiguration ./linux.yaml
Compare-ZbxConfiguration ./linux.yaml -Rules $rules
Import-ZbxConfiguration ./linux.yaml -Rules $rules -WhatIf
```

**Why it's cleaner:** `ZabbixConfigurationImportRuleRequest.CreateAndUpdate` gives you a safe non-destructive preset (tweakable via `with { ... }`), and PowerShell's positional `-Path` plus `Test-` / `Compare-` / `-WhatIf` compose cleanly in CI pipelines.

---

## 10. Hygiene audit: stream unsupported items without exhausting memory

### Python (`zabbix_utils`)

```python
items = api.item.get(
    output=["hostid", "key_", "error"],
    filter={"state": 1},
    selectHosts=["host"],
)
for item in items:
    print(f"{item['hosts'][0]['host']}\t{item['key_']}\t{item['error']}")
```

### C#

```csharp
await foreach (ZabbixItem item in zabbix.Items
    .Where(i => i.State == ZabbixItemState.NotSupported)
    .Include(i => i.Hosts))
{
    Console.WriteLine($"{item.HostName}\t{item.Key}\t{item.Error}");
}
```

### PowerShell

```powershell
Get-ZbxItem -State NotSupported -Include Hosts |
    Select-Object @{ n = 'Host'; e = { $_.Hosts.HostName } }, Key, Error |
    Export-Csv ./unsupported-items.csv
```

**Why it's cleaner:** `ZabbixQuery` implements `IAsyncEnumerable` paging automatically (5,000 items at a time by ID), keeping one page of full records in memory plus the matching IDs. In PowerShell, `-State NotSupported` and member enumeration (`$_.Hosts.HostName`) need no nested hashtable and no `[0]`. *(Need even smaller payloads in C#? Replace `.Include(i => i.Hosts)` with `.Configure(q => { q.Output = [ZabbixItemFields.Key, ZabbixItemFields.Error]; q.SelectHosts = [ZabbixHostFields.HostName]; })`.)*

---

## 11. Capacity and SLA reporting: 7-day hourly trends and `sla.getsli`

### Python (`zabbix_utils`)

```python
import time

item_id = api.item.get(host="web-01", search={"key_": "system.cpu.load[all,avg1]"})[0]["itemid"]
trends = api.trend.get(itemids=[item_id], time_from=int(time.time()) - 7 * 86400)

sla_id = api.sla.get(filter={"name": ["Business hours SLA"]})[0]["slaid"]
sli = api.sla.getsli(slaid=sla_id, periods=4)
print(len(trends), len(sli["periods"]))
```

### C#

```csharp
await foreach (ZabbixTrend trend in zabbix.Hosts.ByName("web-01").Items.ByKey(ZabbixItemKeys.Cpu.Load())
    .EnumerateTrendsAsync(TimeSpan.FromDays(7)))
{
    Console.WriteLine($"{trend.Hour:u} avg={trend.Average:F2} max={trend.Maximum:F2}");
}

if ((await zabbix.Slas.Where(s => s.Name == "Business hours SLA").FirstOrDefaultAsync())?.SlaId is { } slaId)
{
    ZabbixSliReport report = await zabbix.Slas.GetSliAsync(new(slaId) { Periods = 4 });
    foreach (var (period, service, entry) in report.Cells())
        Console.WriteLine($"{period.PeriodFrom:d} service={service} SLI={entry.Sli:F2}% downtime={entry.Downtime} budget={entry.ErrorBudget}");
}
```

### PowerShell

```powershell
# Export 7 days of hourly trends:
Get-ZbxItem -Host 'web-01' -Key 'system.cpu.load[all,avg1]' |
    Get-ZbxTrend -From (Get-Date).AddDays(-7) |
    Export-Csv ./trends.csv

# Executive SLA compliance / error budget:
Get-ZbxSla -Name 'Business hours SLA' | Get-ZbxSli -Periods 4
```

**Why it's cleaner:** Zero timestamp arithmetic, typed `TimeSpan` downtime/error-budget fields in C#, and two-line reporting pipelines in PowerShell.

---

## 12. Least-privilege RBAC: API allow-list role, tag-filtered group, and expiring token

### Python (`zabbix_utils`)

```python
role_id = api.role.create(
    name="Read-only API triage",
    type=1,
    rules={"api.access": 1, "api.mode": 1, "api": ["host.get", "problem.get"]},
)["roleids"][0]

bot_id = api.user.get(filter={"username": "triage-bot"})[0]["userid"]
api.user.update(userid=bot_id, roleid=role_id)
token_id = api.token.create(name="triage-ci-token", userid=bot_id)["tokenids"][0]   # without userid: the caller's token
secret = api.token.generate([token_id])[0]["token"]
```

The dedicated account `triage-bot` must exist. The role and the group limit whoever holds them, and a token acts as the user
it belongs to, so the account gets both and the token is created for the account. Left without a user, a token belongs to the
caller: here an administrator's, which the limited role never applies to.

### C#

```csharp
ZabbixRoleId roleId = await zabbix.Roles.CreateAsync("Read-only API triage", ZabbixRoleType.User, r => r.Rules = new()
{
    ApiAccess = true,
    ApiMode = ZabbixRoleRuleApiMode.Allow,
    Api = [ZabbixApiMethod.HostGet.Name, ZabbixApiMethod.ProblemGet.Name],
});

ZabbixHostGroupId groupId = (await zabbix.HostGroups.GetByNameAsync("Web servers")).GroupId!.Value;
ZabbixUserGroupId userGroupId = await zabbix.UserGroups.CreateAsync("Triage automation", g =>
{
    g.HostGroupRights = [new(groupId, ZabbixPermissionLevel.Read)];
    g.TagFilters = [new(groupId) { Tag = "team", Value = "platform" }];
});

// The account gets the role, and this group in place of the groups it was in.
ZabbixUserId botId = (await zabbix.Users.GetByNameAsync("triage-bot")).UserId!.Value;
await zabbix.Users.ById(botId).UpdateAsync(u =>
{
    u.RoleId = roleId;
    u.UserGroups = [userGroupId];
});

ZabbixTokenId tokenId = await zabbix.Tokens.CreateAsync("triage-ci-token", t =>
{
    t.UserId = botId;                                    // without it, the token is the caller's
    t.ExpiresAt = DateTimeOffset.UtcNow.AddDays(90);
});
string secret = (await zabbix.Tokens.GenerateAsync(tokenId)).Token
    ?? throw new InvalidDataException("No token returned.");
Console.WriteLine($"Created role {roleId} and token {tokenId} (secret length {secret.Length})");
```

### PowerShell

```powershell
$rules = New-ZbxRoleRule -ApiAccess -ApiMode Allow -Api 'host.get', 'problem.get'
New-ZbxRole -Name 'Read-only API triage' -Type User -Rules $rules

$group = Get-ZbxHostGroup -Name 'Web servers'
New-ZbxUserGroup -Name 'Triage automation' `
    -HostGroupRight ($group | New-ZbxUserGroupRight -Permission Read) `
    -TagFilter (New-ZbxUserGroupTagFilter -GroupId $group.GroupId -Tag 'team' -Value 'platform')

# The account gets the role, and this group in place of the groups it was in:
Set-ZbxUser -Name 'triage-bot' -Role 'Read-only API triage' -UserGroup 'Triage automation'

# Without -User, the token is the caller's:
$token = New-ZbxToken -User 'triage-bot' -Name 'triage-ci-token' -ExpiresAt (Get-Date).AddDays(90) -Generate
# $token.Secret is a SecureString ready for Connect-ZbxServer -ApiToken $token.Secret
```

**Why it's cleaner:** Notice **zero** `using Community.Zabbix.Requests;` in C#, `ZabbixApiMethod.HostGet.Name` avoids string typos, and `New-ZbxToken -Generate` returns a `SecureString` `.Secret` ready for `Connect-ZbxServer`. Deep dive: [Least-privilege automation](least-privilege-automation.md).

---

## 13. Alert noise reduction and HA ops: global event correlation and proxy groups

### Python (`zabbix_utils`)

```python
proxy_groups = api.proxygroup.get(selectProxies=["name", "state"])
print(len(proxy_groups))
```

### C#

```csharp
using Community.Zabbix.Requests;

await zabbix.Correlations.CreateAsync(
    "Close superseded scope alerts",
    new(ZabbixConditionEvaluationType.And,
    [
        new(ZabbixCorrelationConditionType.OldEventTag) { Tag = "scope" },
        new(ZabbixCorrelationConditionType.EventTagPair) { OldTag = "scope", NewTag = "scope" },
    ]),
    [new(ZabbixCorrelationOperationType.Old)]);

foreach (ZabbixProxyGroup pg in await zabbix.ProxyGroups.AsQuery().Include(p => p.Proxies).ToListAsync())
    Console.WriteLine($"{pg.Name}: {pg.State} ({pg.Proxies?.Count ?? 0} proxies, min online {pg.MinOnline})");
```

### PowerShell

```powershell
# Global event correlation:
$cond = New-ZbxCorrelationCondition EventTagPair -OldTag 'scope' -NewTag 'scope'
New-ZbxCorrelation -Name 'Close superseded scope alerts' `
    -Filter (New-ZbxCorrelationFilter And -Condition $cond) `
    -Operation (New-ZbxCorrelationOperation Old)

# Smoke-test an email media type without waiting for a real alert (a webhook also needs -Parameter):
Test-ZbxMediaType 'Email' -SendTo 'ops@example.com' -Subject 'Test' -Message 'Hello' -Server 'zabbix.example:10051' -WhatIf

# Inspect proxy groups (Zabbix 7.0+ HA load balancing):
Get-ZbxProxyGroup -Include Proxies | Select-Object Name, FailoverDelay, MinOnline
```

**Why it's cleaner:** Target-typed `new(...)` expressions eliminate verbose request type names in C#, and inline PowerShell builders keep rules readable on a few lines. Deep dive: [Alert noise and correlation](alert-noise-and-correlation.md).

---

## 14. Real-time streaming, multi-call JSON-RPC batching, and embedded hosts

### C#: multi-call JSON-RPC batch (`ZabbixBatch`)

```csharp
await using ZabbixBatch batch = zabbix.CreateBatch();
var host = batch.Add(z => z.Hosts.FindByNameAsync("web-01"));
var groups = batch.Add(z => z.ProxyGroups.ListAsync());
await batch.SendAsync();

Console.WriteLine($"{host.Value?.HostName}: {groups.Value.Count} proxy groups");
```

### C#: real-time polling watcher (`ZabbixWatcher`)

```csharp
await using ZabbixWatcher watcher = zabbix.Hosts.ByName("web-01").Watch(
    new ZabbixWatchPlan(TimeSpan.FromSeconds(10)) { StartsOnFirstReader = true });
await foreach (ZabbixValue value in watcher)
    Console.WriteLine($"{value.Clock:O} {value.HostName} {value.Key} = {value.Value}");
```

### C#: embedded push agent (standalone `Program.cs`)

```csharp
using Community.Zabbix;

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, press) => { press.Cancel = true; stop.Cancel(); };

ZabbixItemKey<long> memory = new("app.memory");
await using ZabbixPushAgent agent = ZabbixPushAgent.CreateBuilder("web-01")
    .AddServerActive("zabbix.example")
    .AddPoll(memory, TimeSpan.FromSeconds(30), () => GC.GetTotalMemory(false))
    .Build();
await agent.RunAsync(stop.Token);                        // starts the agent, and stops it at Ctrl+C
```

`RunAsync` sends what the agent still holds before it returns. After `StartAsync` alone, the program would end at once.

### C#: HTTP connector receiver (standalone ASP.NET Core `Program.cs`)

```csharp
using System.Threading.Channels;
using Community.Zabbix;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();
var records = Channel.CreateBounded<ZabbixConnectorRecord>(1024);

app.MapZabbixConnector("/zabbix/connector", records.Writer, new ZabbixConnectorOptions
{
    BearerToken = Environment.GetEnvironmentVariable("ZABBIX_CONNECTOR_TOKEN"),
});
app.Lifetime.ApplicationStopping.Register(() => records.Writer.TryComplete());   // Ctrl+C ends the loop below

await app.StartAsync();
await foreach (ZabbixConnectorRecord record in records.Reader.ReadAllAsync())
    Console.WriteLine($"{record.Clock:O} {record.GetType().Name}");
await app.StopAsync();
```

Set `ZABBIX_CONNECTOR_TOKEN` to the bearer token the connector has in Zabbix. When it's unset, `MapZabbixConnector` throws
`ArgumentException` by design: an endpoint with no token, no `AllowedPeers` and no explicit `AllowAnonymous` would take records
from anyone, so the program doesn't start.

### PowerShell: watches, NDJSON connectors, embedded agent/proxy, and raw API escape hatch

```powershell
# Live item watch:
$watch = Start-ZbxWatch 'requests' 'web-01' 'app.requests' -Interval '30s'
Receive-Job $watch -Wait | Select-Object -First 5

# Real-time NDJSON connector stream (Community.Zabbix.Proxy):
Get-Content connector.ndjson -Wait | Read-ZbxConnectorStream `
    -ItemHandler { "ITEM $($_.Host.HostName): $($_.Name) = $($_.Value)" } `
    -EventHandler { "EVENT [$($_.Severity)] $($_.Name)" }

# Embedded active agent (Community.Zabbix.Agent) & active proxy (Community.Zabbix.Proxy):
Start-ZbxActiveAgent 'web-agent' 'zabbix.example:10051' -HostName 'web-01' -NoWait -PassThru
Start-ZbxActiveProxy 'uplink' 'proxy-01' 'zabbix.example:10051' -BufferMode Hybrid -BufferPath ./proxy-buffer -NoWait -PassThru

# Raw API escape hatch:
Invoke-ZbxApi 'apiinfo.version'
```

---

## Where a snippet needs an extra step

| Side | Why | What to write |
| --- | --- | --- |
| **C#** | `ZabbixRoleRuleRequest.Api` takes `IReadOnlyList<string>` | Use `ZabbixApiMethod.HostGet.Name` |
| **PowerShell** | `New-ZbxItemPrototype -RuleId` has no `ItemId` alias | Pass `-RuleId $rule.ItemId` explicitly |
| **PowerShell** | `Send-ZbxHistory -Clock` is mandatory | Always pass `-Clock (Get-Date)` |

## Choosing between PowerShell one-liners and C#

| Scenario | Prefer |
| --- | --- |
| Ad-hoc ops, CSV imports/exports, scheduled admin jobs, `-WhatIf` safety, interactive progress | **PowerShell 7.6 (`Community.Zabbix`)** |
| Long-running services, embedded agents/proxies, compile-time LINQ queries, Native AOT binaries, high-throughput custom collectors | **C# (.NET SDK)** |
| Existing Linux cron scripts or teams standardized on Python | **Python (`zabbix_utils`)** |

## Read next

- [The .NET path](../sdk/README.md) · [.NET recipes](https://github.com/schroeder247/community-zabbix/wiki/DotNet-recipes)
- [The PowerShell path](../powershell/README.md) · [PowerShell recipes](https://github.com/schroeder247/community-zabbix/wiki/PowerShell-recipes)
- [Coming from Zabbix's tools](https://github.com/schroeder247/community-zabbix/wiki/Coming-from-Zabbix-tools)
- [Track progress in a pipeline](../powershell/03-manage-objects.md#track-progress-in-a-pipeline)
- [Specifications](../specs/README.md)
