<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Glossary

The words these docs use, in one place. Zabbix's own terms come first, then the words the SDK and the modules add.
[Zabbix concepts](../start/zabbix-concepts.md) explains how the Zabbix parts fit together.

## Zabbix terms

| Term | Meaning |
| --- | --- |
| Active check | An item an agent collects on its own schedule and sends to the server. The agent asks the server which items it has. |
| Agent | A program on a monitored machine that collects values: Zabbix's own `zabbix_agentd` or `zabbix_agent2`, or an agent you run with the SDK. |
| API token | A secret that authenticates calls to the API without a user name and password. You create one in the frontend under *Users > API tokens*. |
| Discovery | Rules that find things to monitor, such as disks or services, and create items, triggers and hosts from prototypes for each one found. |
| Event | A record that something happened, such as a trigger turning into a problem, or a host registering itself. |
| Frontend | Zabbix's web interface. The API is part of it, at `api_jsonrpc.php`. |
| Host | Anything Zabbix monitors: a server, a device or an application. A host has items, triggers and interfaces. |
| Item | One value Zabbix collects from a host, such as free disk space, named by its key. |
| Item key | The text that names what an item collects, such as `system.cpu.load[all,avg1]`. |
| Passive check | An item the server or a proxy asks the agent for, on the agent's port (10050). |
| Problem | An event that is still open: a trigger that is in the problem state. |
| Proxy | A program that collects values for the server, usually at a remote site, and forwards them. |
| Template | A set of items, triggers and other objects that many hosts link to and share. |
| Trapper | The server's port (10051) for values that are sent to it. A trapper item takes those values. |
| Trigger | An expression over item values that decides whether a host has a problem. |

## SDK and module terms

| Term | Meaning |
| --- | --- |
| API client | `ZabbixClient`. It talks to the frontend's API over HTTPS, to read and change configuration, history and events. |
| Wire client | `ZabbixWireClient`. It speaks the Zabbix protocol over TCP, to send values, read an agent's item, and ask a server for its status. |
| Door | One of the four ways to create a client, agent or proxy: `new`, `CreateBuilder()`, `services.Add…` on a service collection, or `builder.Add…` on the host builder. Each door takes the same settings. See [Create a client](../sdk/02-api-client.md#create-a-client). |
| Builder | The object `CreateBuilder()` returns. Its `With…` methods set options, and `Build()` makes the client, agent or proxy. |
| Node | One object in the tree that you reach by name or id, such as `zabbix.Hosts["web-01"]`. Making a node sends nothing: it calls the API only when you read from it or change it. |
| Tree | The nodes a `ZabbixClient` reaches: the server, its host groups and hosts, and their items. See [The tree and the watcher](../sdk/06-read-and-watch-values.md). |
| Watcher | A running read that returns each new value of a node's items as it arrives. See [Watch values](../sdk/06-read-and-watch-values.md#watch-values). |
| Typed key | A `ZabbixItemKey<T>`: an item key declared once with the type of its values, so a send or a read of the wrong type doesn't compile. |
| Provider | Your code that answers item keys for an agent: a `ZabbixItemProvider`. See [Items](../sdk/08-custom-items.md). |
| Plugin | A library an agent loads from a folder, holding providers. See [Plugins](../sdk/08-custom-items.md#load-keys-from-plugins). |
| Push agent | `ZabbixPushAgent`. It collects values on your schedule and sends them to a trapper, keeping each one until the server has it. |
| Store | Where an agent or proxy keeps the values it hasn't sent yet: in memory, or in a database across restarts. See [Stores](../sdk/09-stores.md). |
| Listener | A port your application opens for values that senders push to it, as the server's trapper does. See [Listeners](../sdk/12-listeners.md). |
| Session | In PowerShell, an agent or proxy that runs in the background of your shell, which `Start-Zbx…` starts and `Stop-Zbx…` stops. |
| Connection | In PowerShell, the server and credential that `Connect-ZbxServer` sets, which the other commands use. |

Provided "as is", without warranty of any kind: use at your own risk.
