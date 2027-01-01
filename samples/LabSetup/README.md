<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# LabSetup

Creates on a lab server what the other samples send to and answer for, so that each of them runs with no other preparation: a
host group, a host for each kind of sample with its items, a trigger, and the proxies. It creates only what's missing, so you
can run it again at any time, and `--cleanup` deletes everything it created. Every name it uses starts with `sample`, and it
touches nothing else. The program starts at `new ZabbixClient`, and shows the find-or-create pattern with
`HostGroups.FindByNameAsync`, `Hosts.CreateAsync`, `Items.CreateAsync`, `DiscoveryRules.CreateAsync`, `Triggers.CreateAsync` and
`Proxies.CreateAsync`.

## Prerequisites

- A clone of this repository and the .NET 11 SDK, which builds it. The sample targets .NET 10 and runs on .NET 11 where that is
  the runtime installed ([Run a sample](../README.md#run-a-sample)). Run the commands from the repository root.
- A Zabbix server you may change, such as the [lab server](../../docs/start/lab.md), with `ZABBIX_URL` and `ZABBIX_API_TOKEN`
  set as [Point the samples and scripts at it](../../docs/start/lab.md#point-the-samples-and-scripts-at-it) shows. The token's
  user must be allowed to create hosts and proxies: a super admin's token on the lab.

## Run it

```bash
dotnet run --project samples/LabSetup
```

Two samples are connected to by the server: the passive proxy and the passive agent. For those, tell the server where this
machine is, as the server reaches it. The lab's server runs in a container, and reaches your machine at the gateway of the
`zabbix` Docker network, which
[Let the server reach your machine](../../docs/start/lab.md#let-the-server-reach-your-machine) shows how to read:

```bash
dotnet run --project samples/LabSetup -- --address 172.18.0.1
```

Without `ZABBIX_URL` or `ZABBIX_API_TOKEN`, the program prints how to use it and creates nothing.

## Expected output

The first run creates everything, and says what each host is for:

```text
Connected to http://localhost:8080/: Zabbix API 7.0.32
created:  host group SDK samples
created:  host sample-web-01, for SendValues, PushAgent, ActiveAgent, RelayHost, ProxyHost's intake and the single-file programs
created:    item app.requests (Zabbix trapper)
created:    item app.memory (Zabbix trapper)
created:    item app.version (Zabbix agent (active))
created:    item app.disk.free[/] (Zabbix agent (active))
created:  host sample-orders-01, for AppMetrics
created:    item orders.duration.p95[eu] (Zabbix agent (active))
created:    item orders.duration.count[eu] (Zabbix agent (active))
created:    item dotnet.meter.discovery[Orders] (Zabbix agent (active))
created:    item orders.queue.discovery (Zabbix agent (active))
created:  host sample-push-01, for PushWorker
created:    item app.memory (Zabbix trapper)
created:    item orders.placed (Zabbix trapper)
created:    item dotnet.health.status (Zabbix trapper)
created:    item dotnet.health.status[order-desk] (Zabbix trapper)
created:    item dotnet.health.duration[order-desk] (Zabbix trapper)
created:    item dotnet.health.report (Zabbix trapper)
created:    discovery rule dotnet.health.discovery (Zabbix trapper)
created:    discovery rule dotnet.meter.discovery[Orders] (Zabbix trapper)
created:    discovery rule dotnet.meter.discovery[Orders,orders.placed] (Zabbix trapper)
created:  host sample-worker-01, for WorkerService
created:    item app.version (Zabbix agent (active))
created:    item dotnet.process.cpu.count (Zabbix agent (active))
created:  trigger Many requests on sample-web-01 (High), which fires while app.requests is over 40
created:  proxy sample_site (Active)
created:  host sample-branch-01, for ProxyHost
created:    item app.requests (Zabbix trapper)
skipped:  proxy sample_dmz, its host sample-dmz-01 and host sample-passive-01, which the server connects to: add --address <this machine>
The server takes new hosts and items into its cache within its CacheUpdateFrequency, 10 seconds by default.
```

A run with `--address` leaves what exists and adds the rest:

```text
Connected to http://localhost:8080/: Zabbix API 7.0.32
exists:   host group SDK samples
exists:   host sample-web-01
exists:   host sample-orders-01
exists:   host sample-push-01
exists:   host sample-worker-01
exists:   trigger Many requests on sample-web-01
exists:   proxy sample_site
exists:   host sample-branch-01
created:  proxy sample_dmz (Passive)
created:  host sample-dmz-01, for PassiveProxyHost
created:    item app.requests (Zabbix trapper)
created:  host sample-passive-01, for PassiveAgent
created:    item app.version (Zabbix agent)
The server takes new hosts and items into its cache within its CacheUpdateFrequency, 10 seconds by default.
```

A failure is one line with the server's own words, such as `failed: Connection refused (localhost:9)`, and the exit code 1.

## On the server

Under *Data collection > Hosts*, the host group `SDK samples` holds the hosts, and *Administration > Proxies* lists the two
proxies. Wait ten seconds before you start a sample: the server refuses values for an item it hasn't loaded yet. The trapper items
and rules take values from any address, which is right only on a lab server.

| Object | Has | For |
| --- | --- | --- |
| Host `sample-web-01` | Trapper items `app.requests` and `app.memory`; active items `app.version` and `app.disk.free[/]`; the trigger *Many requests on sample-web-01* | SendValues, PushAgent, ActiveAgent, RelayHost, ProxyHost's intake, the single-file programs, TriageProblems |
| Host `sample-orders-01` | Active items `orders.duration.p95[eu]`, `orders.duration.count[eu]`, `dotnet.meter.discovery[Orders]`, `orders.queue.discovery` | AppMetrics |
| Host `sample-push-01` | Trapper items `app.memory`, `orders.placed`, `dotnet.health.status`, `dotnet.health.status[order-desk]`, `dotnet.health.duration[order-desk]` and `dotnet.health.report`; trapper discovery rules `dotnet.health.discovery`, `dotnet.meter.discovery[Orders]` and `dotnet.meter.discovery[Orders,orders.placed]` | PushWorker |
| Host `sample-worker-01` | Active items `app.version` and `dotnet.process.cpu.count` | WorkerService |
| Proxy `sample_site`, active, and host `sample-branch-01` it monitors | Trapper item `app.requests` | ProxyHost |
| Proxy `sample_dmz`, passive, at `<address>:10053`, and host `sample-dmz-01` it monitors | Trapper item `app.requests` | PassiveProxyHost |
| Host `sample-passive-01`, with an agent interface at `<address>:10050` | Agent item `app.version` | PassiveAgent |

The last two rows are the ones `--address` adds. The proxies' names have an underscore where the hosts' have a hyphen: a hosted
proxy's name is also its configuration row, and a name with a hyphen can't be part of an environment variable's name.

## Clean up

```bash
dotnet run --project samples/LabSetup -- --cleanup
```

```text
Connected to http://localhost:8080/: Zabbix API 7.0.32
deleted:  host sample-web-01
deleted:  host sample-orders-01
deleted:  host sample-push-01
deleted:  host sample-worker-01
deleted:  host sample-branch-01
deleted:  host sample-dmz-01
deleted:  host sample-passive-01
deleted:  proxy sample_site
deleted:  proxy sample_dmz
deleted:  host group SDK samples
Nothing of the samples is left on the server.
```

The items, the trigger and the hosts' history go with the hosts. The host group stays, and the program says so, when it holds a
host the program didn't create. The CopyHosts, CustomProxy, ProvisionHosts and MaintenanceWindow samples create objects of their own, and
each has its own `--cleanup`.

> [!CAUTION]
> This sample changes objects on the server it connects to. Run it against a lab server first: see
> [Run a lab server](../../docs/start/lab.md).

## Read next

[Create and update objects](../../docs/sdk/02-api-client.md#create-and-update-objects) explains what this sample uses. The
[samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
