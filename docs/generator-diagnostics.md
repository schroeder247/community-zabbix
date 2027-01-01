<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Generator diagnostics

`Zabbix.Generator` turns `schema/zabbix-api.json` into the SDK's records, enums and clients and the PowerShell module's
cmdlets. It never guesses: what it cannot turn into code is a diagnostic at the description's line, and the entry or
member is left out. Each message is a sentence that starts with the entry it is about. Every diagnostic below links here (`helpLinkUri`); the release table is
`src/Zabbix.Generator/AnalyzerReleases.Unshipped.md`.

## ZBX0001

**The API description could not be read** (error). The file is not JSON, or lacks its `versions`, `enums`, `types` or
`services` array. Nothing is generated from it; a JSON syntax error points at its line. Regenerate the description with
`tools/regenerate-schema.sh`.

## ZBX0002

**A kind the generator does not know** (error). A field's, parameter's or result's `kind` is none of `string`, `id`,
`clock`, `clockornone` (zero denotes an absent instant), `date`, `timeofday`, `packedversion` (a release packed into one integer, 70002 for 7.0.2), `int`, `long`,
`ulong`, `double`, `seconds`, `milliseconds`, `nanoseconds`, `nanotime`, `traceid`, `spanid`,
`bool`, `apibool`, `json`, `output`, `filter`, `enum:X`, `object:X`,
`list:K` or `map:K`, or one of the typed grammars (ADR 0013, section 5) that the overlay's `fieldKinds` give a field:

- `interval`: an update interval, a `ZabbixInterval`.
- `duration`: a length of time with Zabbix's suffix, or a macro, a `ZabbixDuration`.
- `port`: a port, or a macro, a `ZabbixPort`.
- `itemkey`: an item key, a `ZabbixItemKey`.
- `color` and `timeperiod` map to `ZabbixColor` and `ZabbixTimePeriod`.
- `usermacro` and `lldmacro` map to `ZabbixMacroName` and `ZabbixLldMacroName`.
- `list:peer`: the hosts that may send to a trapper, a list of `ZabbixPeer` (`peer` is its element).

The generator also writes three forms of its own before it maps a kind; the description doesn't use them. `output:K` is
a get's `output` and `select` options (`output` in the description) and `list:field:K` its `sortfield`, each naming the
fields of `K`: `output:object:Host`, or `output:json` where the SDK reads that object as JSON. `idmap:owner:K` is a reply keyed
by the ids its request named (`idmap:host:list:object:Script` for `script.getscriptsbyhosts`). A method's result can also be one of these:

- `ids:field`: the ids the API answers in `field`.
- `version`: a Zabbix version the API answers as its text (`8.0.0`); the method returns a `System.Version`.
- `true`: a write the API answers with `true` and nothing else; the method returns a `Task`.
- `or-empty:object:X`: the record `X`, which the API answers as `true` or an empty array when it has nothing to say;
  those read as an empty record.
- `or-text:object:X:field`: the record `X`, which the API answers as the text of its field `field` unless the request
  asks for the whole record; the text reads as a record that holds it in that field.

A method's parameters take fewer kinds: `none`, `json`, `list:id`, `list:string`, `object:X` or `list:object:X`.

The member is left out rather than typed as untyped JSON.

## ZBX0003

**A kind names a record or enum the description does not declare** (error). An `object:X`, `list:object:X` or `enum:X`
names a type that is not in the description, or an `or-text:object:X:field` result names a field that `X` does not
declare. The member is left out.

## ZBX0004

**Two fields of a record would get one C# name** (error). Two fields, or a field and the record itself, would be one
C# member. The later field is left out. The message names the field's entry in `schema/overlay.json` as a JSON pointer
(`schema/overlay.json#/types/Host/fields/host/name`): the description is generated from the overlay, so a name given
there survives the next regeneration, and one written into `zabbix-api.json` does not. The location is the field's line
in the description.

## ZBX0005

**Two methods of a client would get one C# name** (error). Two methods of an API object would be one method of its
client. The later method is left out. The message names the method's entry in `schema/overlay.json`
(`schema/overlay.json#/methods/host.get/name`), where it takes a name of its own.

## ZBX0006

**A cmdlet, parameter or nested-record builder the cmdlet generator could not emit** (warning). The PowerShell
generator left out a shape it cannot express (a non-string field whose name reads as a secret, a builder whose record
is not described); the SDK type is still generated. The objects the description's `cmdlets` section leaves out on
purpose (`skip`) raise no diagnostic, so under `-warnaserror` a new omission fails the build. Neither does an object
whose `get` record is not queryable (no `getParameters`: `graphitem`, `hanode`, `httptest`, `task` and `trend`): it gets
no generated cmdlet at all, its commands being hand-written, so a new object of that shape needs its commands written
too.

## ZBX0008

**An entry of the description is malformed or declared twice** (error). An enum, record, field, API object or method
lacks a property it needs, holds a value of the wrong shape (a version that is not `major.minor`, a name that is not a C#
identifier, an enum value that is not an integer), or repeats a name another entry already has (records and enums share
one namespace and one file per name). The optional `references` and `cmdlets` sections are held to the same rules: a
builder's concept, a switch's members, a get switch's parameter and a value form's attributes are C# identifiers, and a
builder's concept is declared once. The entry, or the value, is left out; everything else is generated. An `int` field
whose summary names two or more defines (`<c>ZBX_EVENT_NORMAL</c>`, `<c>ZBX_EVENT_COPIED</c>`) is a closed set of values
the extractor did not type: it is reported here, kept as an `int`, and closed by naming its family in the overlay's
`fieldKinds` or `fieldEnums`.

ZBX0007 is not used: both generators report an unreadable description as ZBX0001.

## Obsolete members of the generated API

The ids below are not the generator's own: the compiler reports them where a caller uses a generated member marked
`[Obsolete]`, in place of CS0618, as the .NET libraries' `SYSLIB` ids are. Each id names one reason, so a caller who must
keep such a member switches off that id alone (`#pragma warning disable ZBX1001`, or `<NoWarn>` in the project) and still
sees every other obsoletion. `ZBX5xxx` is kept for members marked `[Experimental]`.

System.Text.Json's source generator reads and writes every member of the records it serializes, and its output switches
off CS0618 alone, not an `[Obsolete]`'s own id. Neither a `#pragma` nor an `.editorconfig` severity reaches a
source-generated file, so the generator package carries a diagnostic suppressor, `ZabbixGeneratedJsonSuppressor`
(suppressions `ZBXS1001` and `ZBXS1002`), that suppresses the two ids in that generator's output and nowhere else. The SDK's
own project keeps both ids on: a hand-written read of a deprecated member fails its build.

## ZBX1001

**A field Zabbix deprecates** (warning). The field's validation rule in the Zabbix source has `API_DEPRECATED` from the
version the message names. A server of the described range still takes it, so the SDK still sends it where the server
does, and refuses it before sending where a later version removed it (`ZabbixVersionException`). Where the source names
the field that takes its place, the message names the member to set instead (`SelectAlerts` for the event get's
`select_alerts`). Move to that member; switch the id off only for code that must still talk to the older server.

## ZBX1002

**A member renamed after a release** (warning). The member's name changed in a later release, and the old name is kept
as a forwarder to the new one until the next major version. The message names the new member; use it. The old name is
left out of the JSON contract, the text form and the editor's list.
