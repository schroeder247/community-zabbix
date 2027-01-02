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
| `AllowKey`, `DenyKey` | The lines of an agent's configuration that decide which item keys it answers, tried in order. See [On, off, and restricted](bundled-items.md#on-off-and-restricted). |
| Active check | An item an agent collects on its own schedule and sends to the server. The agent asks the server which items it has. |
| Agent | A program on a monitored machine that collects values: Zabbix's own `zabbix_agentd` or `zabbix_agent2`, or an agent you run with the SDK. |
| API token | A secret that authenticates calls to the API without a user name and password. You create one in the frontend under *Users > API tokens*. |
| Autoregistration | An active agent introduces itself to the server or proxy so an action can create its host automatically. |
| Connector | An outbound HTTP/HTTPS stream (NDJSON) where Zabbix pushes collected values to an external receiver in real time. |
| CUID | A 25-character string id Zabbix uses for `auditlog` and `ha_node` records instead of a numeric id. |
| Dependent item | An item that receives its value from a master item instead of polling on its own, usually after preprocessing. |
| Discovery | Rules that find things to monitor, such as disks or services, and create items, triggers and hosts from prototypes for each one found. |
| Event | A record that something happened, such as a trigger turning into a problem, or a host registering itself. |
| Event correlation | Rules that match tags across triggers or problems to suppress duplicate alerts or close related problems automatically. |
| Frontend | Zabbix's web interface. The API is part of it, at `api_jsonrpc.php`. |
| HA | High availability: several Zabbix server nodes, of which one is active and another takes over when it stops. See [HA nodes and redirects](../sdk/05-wire-client.md#ha-nodes-and-redirects). |
| Host | Anything Zabbix monitors: a server, a device or an application. A host has items, triggers and interfaces. |
| Host inventory | Asset metadata attached to a host (OS, serial number, location, rack, contact), set manually, from items, or from a CMDB. |
| Item | One value Zabbix collects from a host, such as free disk space, named by its key. |
| Item key | The text that names what an item collects, such as `system.cpu.load[all,avg1]`. |
| IT service | A node in a business-service tree whose status rolls up from problem tags and feeds SLA calculations. |
| Low-level discovery (LLD) | A discovery rule inside one host that generates items, triggers, graphs, or host prototypes from discovered rows. |
| Maintenance window | A scheduled period that suppresses notifications (and optionally pauses collection) for hosts, groups, or tags. |
| Media type | A delivery channel for alerts, such as email, SMS, script, webhook, or push notification (8.0+). |
| Network discovery | A rule where the server or proxy scans IP ranges and services to create hosts automatically. |
| OTLP | The OpenTelemetry protocol, which carries traces, metrics and logs. The SDK's telemetry can be exported over it, and a Zabbix 8.0 proxy receives it. See [Telemetry](../sdk/15-telemetry.md). |
| Passive check | An item the server or a proxy asks the agent for, on the agent's port (10050). |
| Preprocessing | Steps (such as JSONPath, regex, multipliers, or JavaScript) that transform or filter an item's raw value before storage. |
| Problem | An event that is still open: a trigger that is in the problem state. |
| Proxy | A program that collects values for the server, usually at a remote site, and forwards them. |
| Proxy group | A Zabbix 7.0+ pool of proxies sharing hosts with automatic load balancing and failover. |
| PSK | Pre-shared key: a symmetric secret identity and hex key used to encrypt Zabbix protocol connections with TLS. |
| SLA and SLI | Service level agreement (target availability) and service level indicator (measured uptime, downtime, and error budget). |
| Tag filter | A rule on a user group that limits which problems and events its members can see, based on matching tags. |
| Template | A set of items, triggers and other objects that many hosts link to and share. |
| Trapper | The server's port (10051) for values that are sent to it. A trapper item takes those values. |
| Trend | Hourly summaries (min, average, max, count) Zabbix keeps for numeric items after raw history ages out. |
| Trigger | An expression over item values that decides whether a host has a problem. |
| User macro | A named value, written `{$NAME}`, that Zabbix fills in where it's used. It's set globally, on a template, or on a host. |
| Value map | A table on a host or template that shows an item's raw value as a text, such as `1` as `Up`. |
| Webhook | A JavaScript-based media type that sends alerts to external HTTP APIs (such as Jira, ServiceNow, Slack, or Teams). |
| ZBXD | The four bytes that open every message of the Zabbix protocol over TCP, and the name of that framing. See [Wire and API protocols](../specs/wire-and-api-protocols.md). |

## SDK and module terms

| Term | Meaning |
| --- | --- |
| API client | `ZabbixClient`. It talks to the frontend's API over HTTPS, to read and change configuration, history and events. |
| Wire client | `ZabbixWireClient`. It speaks the Zabbix protocol over TCP, to send values, read an agent's item, and ask a server for its status. |
| Door | One of the four ways to create a client, agent or proxy: `new`, `CreateBuilder()`, `services.Add…` on a service collection, or `builder.Add…` on the host builder. Each door takes the same settings. See [Create a client](../sdk/02-api-client.md#create-a-client). |
| Builder | The object `CreateBuilder()` returns. Its `With…` methods set options, and `Build()` makes the client, agent or proxy. |
| Resource | One object in the tree that you reach by name or id, such as `zabbix.Hosts.ByName("web-01")`. Making a resource sends nothing: it calls the API only when you read from it or change it. |
| Tree | The nodes a `ZabbixClient` reaches: the server, its host groups and hosts, and their items. See [The tree and the watcher](../sdk/06-read-and-watch-values.md). |
| Watcher | A running read that returns each new value of a resource's items as it arrives. See [Watch values](../sdk/06-read-and-watch-values.md#watch-values). |
| Typed key | A `ZabbixItemKey<T>`: an item key declared once with the type of its values, so a send or a read of the wrong type doesn't compile. |
| Provider | Your code that answers item keys for an agent: a `ZabbixItemProvider`. See [Items](../sdk/08-custom-items.md). |
| Plugin | A library an agent loads from a folder, holding providers. See [Plugins](../sdk/08-custom-items.md#load-keys-from-plugins). |
| Push agent | `ZabbixPushAgent`. It collects values on your schedule and sends them to a trapper, keeping each one until the server has it. |
| Store | Where an agent or proxy keeps the values it hasn't sent yet: in memory, in segment files, or in a database across restarts. See [Stores](../sdk/09-stores.md) and [Storage and durability](../specs/storage-and-durability.md). |
| File store | The built-in disk-backed queue (`ZabbixFileStore`) writing CRC-32C checksummed segment files (`ZBXSTOR\x01`, `ZBXAGNT\x01`). |
| Hybrid store | `ZabbixHybridStore<T>`: buffers in memory and spills to a durable store at 75% capacity, `MemoryBufferAge`, or shutdown. |
| Optional field | `ZabbixOptional<T>`: distinguishes an omitted JSON field (`Absent`), an explicit JSON `null` (`Null`), and a supplied value. |
| Listener | A port your application opens for values that senders push to it, as the server's trapper does. See [Listeners](../sdk/12-listeners.md). |
| Session | In PowerShell, an agent or proxy that runs in the background of your shell, which `Start-Zbx…` starts and `Stop-Zbx…` stops. |
| Connection | In PowerShell, the server and credential that `Connect-ZbxServer` sets, which the other commands use. |
| `AdditionalFields` | The fields of a record or request that the SDK doesn't name, kept as JSON by their wire names. See [What the SDK doesn't name](../sdk/03-linq-queries.md#what-the-sdk-doesnt-name). |
| LINQ | .NET's query syntax, `Where`, `OrderBy` and `Select`. The SDK turns such a query into a Zabbix `get`. See [Query with LINQ](../sdk/03-linq-queries.md). |
| Redaction | Keeping secrets out of text: a record's `ToString()`, the logs, and an exported configuration. See [Redact logs](../sdk/15-telemetry.md#redact-logs). |
| Typed id | An id type of one API object, such as `ZabbixHostId`, so a group's id doesn't compile where a host's belongs. See [Ids](../sdk/02-api-client.md#ids). |
| `ZabbixBatch` | Several API calls sent in one request, each with its own outcome. It isn't a transaction. See [Send several calls in one request](../sdk/04-api-at-scale.md#send-several-calls-in-one-request). |
| `ZabbixServerVersion` | The project property that names your server's version, so the compiler warns about members that version lacks. See [Analyzer diagnostics](../analyzer-diagnostics.md). |

Provided "as is", without warranty of any kind: use at your own risk.
