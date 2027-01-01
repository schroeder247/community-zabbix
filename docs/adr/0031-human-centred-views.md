<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 0031. Views for a person, data on the object

- **Status:** Accepted
- **Date:** 2026-12-12; decisions 2 and 4 extended 2026-12-22 (a record names the object it belongs to)

## Context

The three modules' default output was built for the record, not for the reader. Of 113 generated tables, 107 led with an id
column (`HostId`, `ItemId`), and an item's table showed its host's id rather than anything a person could recognise. The
list views showed every modelled field, so a connector's or a media type's `Format-List` printed its password, its token and
its key passphrase. A nested record with no name printed as its id inside its parent's list: a host's interfaces read
`{1, 2}`. Eight types a command writes had no view at all, so PowerShell fell back to a table or list of every property,
ids included, and the queue and server-status rows the trapper keys by proxy or item showed only those ids.

## What the sources say

| Source | Rule | What it decides |
| --- | --- | --- |
| [about_Format.ps1xml](https://learn.microsoft.com/powershell/module/microsoft.powershell.core/about/about_format.ps1xml?view=powershell-7.6) | "The formatting affects the display only. It doesn't affect which object properties are passed down the pipeline." The first view defined for a type is the one PowerShell applies. | A view can leave a property out without taking it from a script; the table is defined first, so it's the default |
| [Formatting File Overview](https://learn.microsoft.com/powershell/scripting/developer/format/formatting-file-overview?view=powershell-7.6) | "When an object is returned to the pipeline, all members of that object are available even if some are not displayed." A view may show a script's value where no property holds it. | Ids, hashes and secrets stay on the object; a view may compute a column, such as a local time |
| [Strongly encouraged development guidelines](https://learn.microsoft.com/powershell/scripting/developer/cmdlet/strongly-encouraged-development-guidelines?view=powershell-7.6#code-guidelines) | "If the display for an object does not provide the expected results, create a custom *YourProductName*.Format.ps1xml file for that object." | Every type a command writes has a view of its own, not PowerShell's fallback |
| [Zabbix's host list](https://www.zabbix.com/documentation/current/en/manual/web_interface/frontend_sections/data_collection/hosts) | The frontend lists hosts by name, with their interfaces, templates, status and availability; no column is an id | The columns a Zabbix administrator already reads, and no database key among them |

## Decision

1. **No view shows machine data.** A table, list or wide view shows no id or list of ids, no uuid or other key the server
   makes (an audit record's `auditid`, a trace's ids), no hash, no secret, no SNMP community (a password in all but
   name, also printed as `***` by a record's `ToString()`) and no raw JSON. `ZabbixTypesEmitter.IsMachineData`
   says which fields of a read record those are, from the description's field kinds and its secret flag. The object keeps every
   one: `$host.HostId`, `Select-Object HostId` and `Format-List *` read it, and so does every command that binds by property.
2. **A table leads with the name, and its columns are chosen record by record.** A read record's table is its name, then up
   to five fields an administrator reads, picked for that record in the reviewed `view` of `schema/overlay.json`: the
   description where it helps tell the rows apart (a host's, a template's, a proxy's, a token's), and what its list in the
   frontend shows, such as an item's host, key and last value with its units, a template's vendor and version, or a
   maintenance's window. A measurement or an alert leads with its time.
   A record with no reviewed view takes the rule over its fields. A record with no name and fewer than two such fields shows
   its first fields a person reads, so its rows can be told apart. A one-document record, such as `Get-ZbxSetting`'s, is a
   list, and every view's list shows every field a person reads.
3. **A nested record reads as what it is.** Where PowerShell shows a nested record as a value, in its parent's list, it prints
   its name, a tag as `tag: value`, and a record with no name as the first fields its table shows, such as an interface's
   `192.0.2.10 10050`. It prints its id only when nothing else was read, or it holds nothing else.
4. **A row keyed by id carries the name.** Where the server answers with ids, the command puts the name beside each one:
   `Get-ZbxQueue -ByProxy` adds `Proxy`, `Get-ZbxQueue -Details` adds `Item` and `Host`, and `Get-ZbxServerStatus` adds each
   proxy's `Proxy`. They come from one `proxy.get` or `item.get` call, best effort: a name the API doesn't return is empty, and
   the rows are written either way. The views show the names.
   A record that belongs to another object names that object in the same way, since its id is not shown: an item, a trigger, a
   problem, an event, a graph, a macro and an interface show their host, and a history value and a trend their host and item.
   - Where the `.get` has a select option for it (`selectHosts`), a `Get-` asks for the object's id, names and status. The
     record's own property holds it (`$item.Hosts`), and `-Include Hosts` still returns every field.
   - Where it has none (`problem.get`, `history.get`, `trend.get`, `graphitem.get`, `token.get`, `valuemap.get`), the command
     looks the names up, best effort, once for each page of 5,000 rows, and adds `Hosts`, `ItemName` or `UserName` to the row.
   - A read whose `-Filter` names its output fields asks for those alone and names nothing, so a script that wants the
     smallest read has it.
5. **Every type a command writes has a view,** and so does every type in one that holds an id or a secret beside fields a
   person reads. A record of ids alone has nothing for a person, so it has no view and shows its ids when a script asks for it.
6. **One number is shown on purpose:** a watch's job `Id`, PowerShell's own handle for `Receive-Job` and `Stop-Job`, which
   `Get-Job`'s view shows too. It is a PowerShell job number, not Zabbix data.
7. **Tests hold the rule.** `ZabbixFormatPs1XmlTests` checks that no generated view shows a field `IsMachineData` names, that no
   hand-written view shows a property whose name reads as an id, a hash or a secret outside a short list of names a person
   reads (a formula's label `FormulaId`, a Windows event's `LogEventId`, the SAML entity ids, an OAuth `ClientId`), that every
   type a command writes has a view, and that the table of each read record leads with its name. `ZabbixViewNamesTests` checks
   the parent's name in the tables, the requests that fetch it, and the reads that must not.

## Consequences

- A script that parsed the default table text for an id breaks. Scripts read properties, which are unchanged.
- A description, where a table has one, is its last column. PowerShell 7.6's table shows the first line of a value of several lines and
  ends a cell that doesn't fit with `…`, so a long description costs one line per row; `Format-List` shows all of it.
- `Get-ZbxQueue` and `Get-ZbxServerStatus` make one more API call when there's anything to name, and so does each page of a read
  whose `.get` has no select for the parent. The other reads carry a few more fields in the call they already make.
- A new read field that's an id, a hash or a secret stays out of every view without a change here; a new hand-written type
  needs its view before the tests pass.

## Rejected

- **`DefaultDisplayPropertySet` in the types file.** It picks the properties of the fallback display only, has no labels or
  computed columns, and doesn't apply where a view exists. The views already exist for every read record.
- **Ids as the last column.** A column a reader never uses still costs width, and the frontend shows none.
- **A switch that shows the ids.** `Format-List *` and `Select-Object` already do, without a parameter on every command.
