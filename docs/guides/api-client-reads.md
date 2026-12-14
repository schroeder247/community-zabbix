<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
-->
# Read objects: the details

[The API client](api-client.md#read-objects) shows the usual read: a get with a filter, a sort and a limit, or the same as a
[query](linq-queries.md). This page covers what that leaves out.

## Find one object by a name or id

`Templates["Linux by Zabbix agent"]` takes a template's technical name, `Proxies["edge-01"]` and `ProxyGroups["site-a"]` a name,
and `Users["Admin"]` a username. Each gives the node its id gives. The first read is one get filtered by the name. A missing
name throws `ZabbixNotFoundException` there, and `ExistsAsync` returns `false`. The node's `Name` is the name, and its `Id` is
`null`.

`event.get` reads trigger events unless it's told a source and an object. `Events.FindAsync(id)` and `Events[id]` find an event
of any source: they ask for each source and object in turn until one has it. A trigger event costs one call, an internal one two
to four, and an id that no event has eight. `Events.FindAsync(id, source, objectType)` costs one.

## Fields and selects

- Most selects take fewer fields than their record has. A host's `SelectParentTemplates` takes a template's id, technical name,
  visible name, description, UUID and link type, and the server refuses any other. So a list with another field throws
  `ArgumentException` before anything is sent, naming the field and the ones the select takes. Where the list differs between
  versions, the server's version is read first. Each `Select*` member lists its fields in its documentation, and
  `ZabbixApiMethods.TryGetOutputFields(method, option, version, out fields)` returns them.
- A get's reply is always its records. The parameters leave out what would change its shape (`countOutput`, `groupCount`, `groupBy`,
  `preservekeys`, and a select's `count`): `CountAsync` counts.

## Conditions the versions read differently

Zabbix 7.0, 7.4 and 8.0 don't all read the same parameters the same way. The client sends what means the same on each.

- A filter field set to an empty list throws `ArgumentException` before anything is sent. Zabbix 7.0 reads it as no condition and
  returns everything; 7.4 and 8.0 match nothing. Leave the field unset, or don't call when there's nothing to look for. A `Limit`
  below 1 throws `ArgumentOutOfRangeException` for the same reason: 7.x reads it as no limit, and its stricter gets refuse it.
- Some switches, such as `MonitoredHosts`, `WithItems` and a trigger's `ExpandDescription`, are read by the server as there or
  not: it switches one on for any value but null, `false` too. They're sent only when `true`, so `false` means the same as
  unset, on every version. Their documentation says so.

## What the SDK doesn't name

- For a field the SDK doesn't name yet, use the wire name: `q.Filter["a_new_field"] = "x"`, and
  `q.Output = [new ZabbixField<ZabbixHost>("a_new_field")]`. A parameter the SDK doesn't name goes in `AdditionalFields`, which
  refuses the ones that would change the reply's shape.
- A field the server sends that a record doesn't model is kept in its `AdditionalFields` (`IZabbixAdditionalFields`).
- For a method the clients don't name, `zabbix.SendAsync(method, parameters, cancellationToken)` sends raw JSON and returns the raw
  `result`. The parameters are a `JsonElement`, or the JSON text itself, which the client checks and writes as it is, with no
  document to dispose:
  `await zabbix.SendAsync(ZabbixApiMethod.HostGet, """{"output":["hostid","host"]}""")`. The result owns its memory.
- `ZabbixJson.Options`, and its `TypeInfoResolver`, are the contract the SDK reads and writes the API with: ids as strings and enums as
  their numbers. `JsonSerializer.Serialize(host, ZabbixJson.Options)` writes a record as the API takes it.

## Large replies

`GetAsync` reads one reply whole, up to `ZabbixClientOptions.MaxResponseContentBytes` (1 GiB). For a large read, use
`EnumerateAsync`, which reads page by page ([Read large results page by page](api-client.md#read-large-results-page-by-page)).
