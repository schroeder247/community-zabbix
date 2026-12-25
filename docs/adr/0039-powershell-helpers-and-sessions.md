<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 0039. Helpers that build typed parts, and one command for every kind of session

- **Status:** Accepted
- **Date:** 2026-12-23
- **Amends:** [0003](0003-powershell-module-split.md), for where the session commands are, and [0023](0023-powershell-round-2.md),
  whose one `Register-ZbxAgentHandler` for both kinds of agent this record extends to the proxies.

## Context

A review of the 326 commands before the first release candidate found two kinds of friction.

- **Commands that differ only in the kind of session.** `Get-`, `Stop-`, `Get-…Log` and `Clear-…Log` existed four times, for active and
  passive agents and proxies, with the same parameters. The commands that register a proxy's data provider or task handler, and the
  one that queues history, existed twice. A few others repeated a command that already did the work: `Get-ZbxApiVersion` and
  `Get-ZbxServerInfo`, `Publish-ZbxAgentHost`, `Export-ZbxAgentHost` and `New-ZbxTask`.
- **Parts that only a hashtable could write.** A tag had `New-ZbxTag`, but a preprocessing step, a macro of a new host, a user's media or
  an import's rules had nothing. A hashtable has no completion, no help, and no check until the server answers. The builders that did
  exist wrote hashtables keyed by wire names, so what they built couldn't be read by the names every other object uses.

## Decision

1. **Every part of an object has a `New-` command that builds it.** It writes the SDK's own request record, sends nothing, and needs no
   connection. Most are generated from the `builders` of `schema/overlay.json`; a part whose shape needs more, as an import's rules
   do, is written by hand.
2. **A builder is a pipeline command.** Each input object gives one part, in `ProcessRecord`, from that object's own values: an empty cell
   counts as not given, and nothing is kept for the next one. A Zabbix object gives only its id, or, when it is the same part read back,
   all its fields: the API description pairs each read record with the request records that send it (`ZabbixParts`), so a parameter
   that takes the part takes it as read too. An object that gives nothing is its own error, and the rest go on.
3. **The hashtable stays as a shortcut**, converted by the parameter that takes the part. Help and guides show the builder first. Lists
   that are only names and values, such as HTTP headers, stay hashtables, as in `Invoke-RestMethod`.
4. **A secret in a part is the name of a user macro.** A builder's object can be shown, stored or logged, so `[ZabbixSecretMacro]` refuses
   any other text.
5. **One command serves every kind of session**: `Get-ZbxSession`, `Stop-ZbxSession`, `Get-ZbxSessionLog` and `Clear-ZbxSessionLog`, in
   `Community.Zabbix` beside `Wait-ZbxSession`, over `IZabbixSession`. `-Kind` narrows them, since an agent and a proxy may have the
   same name. The `Start-` commands stay one for each kind, because their parameters differ.
6. **One command serves both kinds of proxy** where both can do the thing. A name is unique among the active and passive proxies of
   a runspace, so `-Session` never means two. What only a passive proxy does keeps `PassiveProxy` in its name.
7. **`Add-ZbxTag` and `Remove-ZbxTag` take any tagged object**, not only a host.

## Consequences

- 326 commands become 355: the merges take 22 away, and the new builders add the rest. A person looks for a builder by the name of the part, and
  the parameter that takes it names it in its help.
- Breaking for scripts, before anything was published: the merged and removed commands, and the names of a built part's properties.
- A built record still goes into an `Invoke-ZbxApi` body, because the module writes a nested record by its own JSON contract.
- `PipelineConformanceTests` holds every command to the pipeline's rules, and `BuilderPipelineTests` runs each builder over rows.

## Alternatives

- **Builders that write hashtables**, as before. They fit an `Invoke-ZbxApi` body as they are, but show wire names and accept any later
  misspelling.
- **Removing the hashtable forms.** `-Tag @{ env = 'prod' }` is shorter than any command and hard to get wrong.
- **`Add-ZbxHostTag`** instead of a tag command for every object. The other tagged objects would each have needed a pair.
- **Aliases for the old names.** Nothing has shipped, so there is no one to keep them for.
