<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Discover entities inside a host with LLD and dependent items

Low-level discovery (LLD) paired with a master trapper item and dependent item prototypes lets a single JSON payload
create and update items, triggers, and graphs for dynamic entities such as message queues, shards, or tenants.

- **Target versions:** Zabbix `7.0.33`, `7.4.17`, and `8.0.1`
- **Prerequisite chapters:** [2. The API client](../sdk/02-api-client.md), [5. The wire client](../sdk/05-wire-client.md) (or PowerShell [3. Manage objects](../powershell/03-manage-objects.md) and [5. Send, read and watch values](../powershell/05-values.md))

## Why (and when not to do it)

Polling N dynamic queues with N separate checks adds load and requires updating configuration every time a queue appears or
disappears. Sending **one JSON snapshot** to a master trapper item lets Zabbix discover rows once and fan values out to
dependent items internally.

- **Don't use this** when the entities are separate servers or network devices that need their own host addresses, maintenance
  windows, or availability icons. Use [network discovery](network-discovery.md) or [self-registering agents](self-registering-agents.md) instead.
- **Don't use this** for a small, fixed set of metrics that never changes; plain items are simpler to inspect and alert on.

## How it works

```mermaid
flowchart LR
    prod["Your app or script<br/>(one JSON push)"] -->|"TCP 10051"| master["Master trapper item<br/>key: queues.raw (Text)"]
    master --> lld["Dependent LLD rule<br/>key: queues.discovery<br/>LLD macro: {#QUEUE}"]
    master --> proto["Dependent item prototype<br/>key: queues.depth[{#QUEUE}]<br/>JSONPath + DiscardValue"]
    lld -.->|"creates per row"| items["Concrete items & triggers"]
```

## Create the master item, LLD rule, and prototype in C#

```csharp
using System.Net;
using Community.Zabbix;
using Community.Zabbix.Requests;

await using var zabbix = new ZabbixClient(
    "https://zabbix.example/",
    Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

ZabbixHost host = await zabbix.Hosts.GetByNameAsync("web-01");
ZabbixHostId hostId = host.HostId!.Value;

// 1. Create the master trapper item that accepts one JSON array.
ZabbixItemId masterId = await zabbix.Items.CreateAsync(
    hostId,
    "Queues JSON snapshot",
    ZabbixItemType.Trapper,
    ZabbixItemKey.Parse("queues.raw"),
    ZabbixItemValueType.Text,
    item => item.TrapperHosts = [IPNetwork.Parse("10.0.0.0/8")]);

// 2. Attach a dependent LLD rule that maps JSON keys to {#QUEUE}.
ZabbixDiscoveryRuleId ruleId = await zabbix.DiscoveryRules.CreateAsync(
    hostId,
    "Discover queues",
    ZabbixItemType.Dependent,
    ZabbixItemKey.Parse("queues.discovery"),
    rule =>
    {
        rule.MasterItemId = masterId;
        rule.LowLevelDiscoveryMacroPaths =
        [
            new(ZabbixLldMacroName.Parse("{#QUEUE}"), "$.name"),
        ];
    });

// 3. Create a dependent item prototype reading each queue's depth from the same snapshot.
await zabbix.ItemPrototypes.CreateAsync(
    new ZabbixItemPrototypeCreateRequest(
        hostId,
        ruleId,
        "Queue depth ({#QUEUE})",
        ZabbixItemType.Dependent,
        ZabbixItemKey.Parse("queues.depth[{#QUEUE}]"),
        ZabbixItemValueType.Float)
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
```

### Push one JSON snapshot

```csharp
using Community.Zabbix;

await using var wire = new ZabbixWireClient("zabbix.example");
const string payload = """[{"name":"orders","depth":14},{"name":"emails","depth":3}]""";
ZabbixSenderResponse sent = await wire.SendAsync(
    "web-01",
    new ZabbixItemKey<string>("queues.raw"),
    payload);
Console.WriteLine($"processed={sent.Processed} failed={sent.Failed}");
```

## Do the same in PowerShell

```powershell
$master = New-ZbxItem -Host 'web-01' -Name 'Queues JSON snapshot' -Type Trapper -Key 'queues.raw' -ValueType Text -TrapperHosts '10.0.0.0/8'
$macro = New-ZbxLldMacroPath -LowLevelDiscoveryMacro '{#QUEUE}' -Path '$.name'
$rule = New-ZbxDiscoveryRule -Host 'web-01' -Name 'Discover queues' -Type Dependent -Key 'queues.discovery' -MasterItemId $master.ItemId -LowLevelDiscoveryMacroPath $macro

$step = New-ZbxPreprocessingStep JsonPath "$[?(@.name=='{#QUEUE}')].depth.first()" -ErrorHandler DiscardValue
New-ZbxItemPrototype -Host 'web-01' -RuleId $rule.ItemId -Name 'Queue depth ({#QUEUE})' -Type Dependent -Key 'queues.depth[{#QUEUE}]' -ValueType Float -MasterItemId $master.ItemId -Preprocessing $step

$json = '[{"name":"orders","depth":14},{"name":"emails","depth":3}]'
Send-ZbxData -Server 'zabbix.example:10051' -HostName 'web-01' -Key 'queues.raw' -Value $json
```

## What you see

After the first push, Zabbix parses `queues.discovery` and creates `queues.depth[orders]` and `queues.depth[emails]`. Subsequent
pushes update both items from the same single TCP message.

## Before production

- **Set `TrapperHosts` on Zabbix 8.0:** An omitted `TrapperHosts` admits only localhost on 8.0, and an empty list denies every sender.
- **Prevent unsupported items on missing rows:** `DiscardValue` on JSONPath preprocessing keeps a temporarily absent queue from flipping an item into `NotSupported` right before LLD retires it.
- **Tune lost-resource lifetime:** Set `Lifetime` on the discovery rule so short restarts do not drop historical data, while retired queues are eventually cleaned up.
- **Store the rule in a template:** Put the master item, discovery rule, and prototypes on a template rather than a single host when multiple services share the shape.

## Clean up

Delete the master item (`queues.raw`) from `web-01`—its dependent LLD rule and item prototypes are removed with it.
