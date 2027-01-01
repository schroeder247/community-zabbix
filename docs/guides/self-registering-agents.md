<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Let agents register themselves

Each instance of an application runs an agent of yours. A new instance appears in Zabbix by itself, in the right group and with the
right template, a few seconds after it starts.

## Why do it this way

Containers and scaled-out workers get new names at every deployment. Network discovery finds addresses, but not which application
answers there. Creating the host from a deployment pipeline needs an API token in every pipeline.

With autoregistration, the agent introduces itself. It sends a name and a line of metadata, and an action on the server decides what
that makes it. The application holds one pre-shared key and no API token.

Use a [push agent](../sdk/07-agents.md#send-values-on-a-schedule) and one fixed host instead when you care about the application as a
whole and not about each instance. A host per short-lived container leaves many dead hosts behind.

## How it works

An active agent asks the server for its items. When the server doesn't know the name, it refuses, and raises an autoregistration
event with the name, address and metadata. An action that matches the metadata adds the host. The agent keeps asking, and the next
answer holds the template's items.

## Set up the server

You need a Zabbix server you may change, such as the [lab server](../start/lab.md), with `ZABBIX_URL`, `ZABBIX_API_TOKEN` and
`ZABBIX_SERVER` set as [the lab page shows](../start/lab.md#point-the-samples-and-scripts-at-it).

> [!CAUTION]
> The last statement changes the encryption of autoregistration for the whole server. Agents that register without the key are
> refused from then on. On a server that others use, agree on it first.

```csharp
using System.Security.Cryptography;
using Community.Zabbix;
using Community.Zabbix.Requests;

await using var zabbix = new ZabbixClient(Environment.GetEnvironmentVariable("ZABBIX_URL")!, Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

ZabbixHostGroupId groupId = await zabbix.HostGroups.CreateAsync("Orders workers");
ZabbixTemplateGroupId templateGroupId = await zabbix.TemplateGroups.CreateAsync("Orders templates");
ZabbixTemplateId templateId = await zabbix.Templates.CreateAsync("Orders worker", [templateGroupId]);
await zabbix.Items.CreateAsync(templateId.Value, new ZabbixItemKey<long>("orders.pending"), ZabbixItemType.ZabbixActive, item => item.Delay = TimeSpan.FromSeconds(30));

await zabbix.Actions.CreateAsync("Register orders workers", ZabbixEventSource.Autoregistration, action =>
{
    action.Filter = new(ZabbixConditionEvaluationType.And)
    {
        Conditions = [new(ZabbixActionConditionType.HostMetadata) { Operator = ZabbixConditionOperator.Like, Value = "app=orders;" }],
    };
    action.Operations =
    [
        new(ZabbixOperationType.HostAdd),
        new(ZabbixOperationType.GroupAdd) { OperationGroup = [groupId] },
        new(ZabbixOperationType.TemplateAdd) { OperationTemplate = [templateId] },
    ];
});

string key = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
await zabbix.Autoregistration.UpdateAsync(new ZabbixAutoregistrationUpdateRequest
{
    TlsAccept = ZabbixTlsAcceptModes.Psk,              // an agent without the key can't register
    TlsPskIdentity = "orders-autoregistration",
    TlsPsk = key,
});
Console.WriteLine(key);
```

It prints the key once. Give it to the application as a secret, here in the environment variable `ORDERS_PSK`.

## Write the agent

```bash
dotnet add package Community.Zabbix.Agent --prerelease
```

```csharp
using Community.Zabbix;

ZabbixItemKey<long> pending = new("orders.pending");
string name = $"orders-{Environment.MachineName}";

await using ZabbixActiveAgent agent = ZabbixActiveAgent.CreateBuilder(name)
    .AddServerActive(Environment.GetEnvironmentVariable("ZABBIX_SERVER")!)
    .WithPsk("orders-autoregistration", Convert.FromHexString(Environment.GetEnvironmentVariable("ORDERS_PSK")!))
    .Configure(o => o.HostMetadata = "app=orders;env=prod;")
    .AddItem(pending, () => Random.Shared.NextInt64(100))
    .Build();
await agent.StartAsync();
await Task.Delay(Timeout.Infinite);
```

- **Metadata is a contract.** Write it as `name=value;` pairs, and match a whole pair: `app=orders;` doesn't match `app=orders-test;`.
- **The name is the identity.** An instance that comes back with its old name gets its old host and history. A machine or container name
  is right for that. A random name makes a new host at every start.
- **Metadata isn't a secret.** Anyone who can reach the trapper can send it. The key is what keeps strangers out.
- **The action works through proxies too**, the SDK's included. The new host is then monitored by the proxy the agent reached.

## See it work

The first request is refused, and a few seconds later the agent has its item. `agent.Status` shows both:

| | `LastRefusal` | `LastConfigured` | `DeliveredCount` |
| --- | --- | --- | --- |
| At the start | `host [orders-7f9c] not found` | `null` | 0 |
| Five seconds later | `null` | 06:20:49 | 1 |

The host is in *Orders workers* and accepts only connections with the key it registered with. An agent with a wrong key stays without
configuration and never becomes a host.

### What was tested

The live tests register an agent by its metadata, and upload a registration through an SDK proxy, on Zabbix 7.0, 7.4 and 8.0.
They use no pre-shared key, so try that part on your own server version first.

## Remove instances that are gone

Zabbix adds hosts through autoregistration and never removes them. An instance that stops for good must delete its host, or
something else must. This removes the workers whose active agent the server no longer hears. Run it on a schedule, with a token that may
delete hosts:

```csharp
ZabbixHostGroupId workers = (await zabbix.HostGroups.GetByNameAsync("Orders workers")).GroupId!.Value;
foreach (ZabbixHost host in await zabbix.Hosts.ListAsync(q => q.GroupIds = [workers]))
{
    if (host.ActiveAvailability != ZabbixAvailability.False) continue;
    Console.WriteLine($"removing {host.HostName}");
    await zabbix.Hosts.DeleteAsync(host.HostId!.Value);          // its history goes with it
}
```

An agent that loses the network for a few minutes looks the same as one that is gone. In production, delete a host only when it has been
unavailable for longer than any outage you expect.

## Before production

- **Agree on the encryption first.** The autoregistration setting holds for the whole server. To let other agents go on registering
  without a key, accept both: `TlsAccept = ZabbixTlsAcceptModes.Unencrypted | ZabbixTlsAcceptModes.Psk`.
- **Plan for the key's rotation.** Every instance shares it, and each host keeps the key it registered with. A changed key in
  autoregistration reaches instances registered afterwards only, so change the hosts' keys too
  ([Rotate a pre-shared key](secrets-and-rotation.md#rotate-a-pre-shared-key)).
- **Remove instances on a schedule,** with the program above, or the list of hosts only grows.
- **Alert on an agent without items.** Its health check stays degraded, and its log has event 3201 with each refusal
  ([Add a health check](../sdk/07-agents.md#add-a-health-check)).
- **Keep values over a restart** with `UseHybridStore` when an instance comes back under its old name.

## Clean up

```csharp
foreach (ZabbixAction action in await zabbix.Actions.ListAsync(q => q.Filter.Name = ["Register orders workers"]))
    await zabbix.Actions.DeleteAsync(action.ActionId!.Value);
await zabbix.Autoregistration.UpdateAsync(new ZabbixAutoregistrationUpdateRequest { TlsAccept = ZabbixTlsAcceptModes.Unencrypted });
foreach (ZabbixHost host in await zabbix.Hosts.ListAsync(q => q.GroupIds = [workers]))
    await zabbix.Hosts.DeleteAsync(host.HostId!.Value);
await zabbix.Templates.ByName("Orders worker").DeleteAsync();
foreach (ZabbixTemplateGroup group in await zabbix.TemplateGroups.ListAsync(q => q.Filter.Name = ["Orders templates"]))
    await zabbix.TemplateGroups.DeleteAsync(group.GroupId!.Value);
await zabbix.HostGroups.ByName("Orders workers").DeleteAsync();
```

`UpdateAsync` sets autoregistration back to unencrypted, Zabbix's default. If your server had another setting, restore that one.

Related: [7. Agents](../sdk/07-agents.md) · [8. Custom items](../sdk/08-custom-items.md) · [TLS and PSK](../sdk/14-tls-and-psk.md)
