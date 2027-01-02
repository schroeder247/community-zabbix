---
_layout: landing
---
<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->

<div class="czb-hero">

# Community Zabbix

<p class="czb-lead">A .NET SDK and PowerShell modules for Zabbix 7.0, 7.4, and 8.0. Manage Zabbix through its API, send and
read monitoring data over the Zabbix protocol, and run agents, proxies, and listeners inside your own applications and
scripts.</p>

<div class="czb-actions">
<a class="czb-primary" href="docs/powershell/01-quickstart.md">PowerShell quickstart</a>
<a class="czb-primary" href="docs/sdk/01-quickstart.md">.NET quickstart</a>
<a href="docs/start/install.md">Install</a>
<a href="https://github.com/schroeder247/community-zabbix">Source on GitHub</a>
</div>

</div>

<div class="czb-cards">
<div class="czb-card">

### The whole API, typed

Every object and method of the three supported versions is generated from Zabbix's own source. A call the connected
server doesn't support fails before it is sent.

</div>
<div class="czb-card">

### The Zabbix protocol, native

Send values, read agents, and run agents, proxies, and listeners in your own process, without shelling out to
`zabbix_sender` or `zabbix_get`.

</div>
<div class="czb-card">

### One code base, two languages

The PowerShell modules are a layer over the SDK, so a script and a C# program share the same retries, batching, and
error handling.

</div>
</div>

## One task, your language

Acknowledge the open, severe problems of one team, in a Python script and here:

<div class="czb-compare">

**Python**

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

**C#**

```csharp
await zabbix.Problems
    .Where(p => p.Tags["team"] == "web"
        && !p.Acknowledged
        && p.Severities.In(
            ZabbixSeverity.High,
            ZabbixSeverity.Disaster))
    .AcknowledgeAsync("Investigating incident");
```

**PowerShell**

```powershell
Get-ZbxProblem -Severity High, Disaster -Tag @{ team = 'web' } -Acknowledged:$false |
    Confirm-ZbxProblem -Message 'Investigating incident'
```

</div>

[From Python to C# and PowerShell](docs/guides/from-python-to-csharp-and-powershell.md) compares twelve more tasks this way.

## Choose your path

| You are | You use | Start here |
| --- | --- | --- |
| A Zabbix administrator who scripts in PowerShell | The `Community.Zabbix` modules | [The PowerShell path](docs/powershell/README.md): eight chapters, from a first command to unattended scripts |
| A developer who writes C# against Zabbix | The `Community.Zabbix` packages for .NET 10 and .NET 11 | [The .NET path](docs/sdk/README.md): sixteen chapters, from a first program to proxies and listeners in production |

New to Zabbix or to this project? Read [the overview](docs/start/overview.md) and
[Zabbix concepts](docs/start/zabbix-concepts.md), then [run a lab server](docs/start/lab.md).

## Find what you need

| To | Read |
| --- | --- |
| Look up a command | [Community.Zabbix](docs/reference/Community.Zabbix/README.md), [Community.Zabbix.Agent](docs/reference/Community.Zabbix.Agent/README.md), [Community.Zabbix.Proxy](docs/reference/Community.Zabbix.Proxy/README.md) |
| Look up a type or member | [The .NET API reference](api/index.md) |
| See everything each part can do | [Features](docs/reference/features.md) |
| Fix something | [Troubleshooting](docs/reference/troubleshooting.md) and [known limitations](docs/reference/known-limitations.md) |
| Build a custom agent or proxy for a real problem | [The advanced guides](docs/guides/README.md) |
| Replace a Python script | [From Python to C# and PowerShell](docs/guides/from-python-to-csharp-and-powershell.md) |
| Replace `zabbix_sender`, `zabbix_get`, `curl` or an agent | [Move from Zabbix's tools](docs/guides/move-from-zabbix-tools.md) |
| Start from working code | [The samples](samples/README.md) |
| Copy a recipe, or get a quick answer | [The wiki](https://github.com/schroeder247/community-zabbix/wiki) |
| Follow the project | The [changelog](CHANGELOG.md), [security](SECURITY.md), and [contributing](CONTRIBUTING.md) |

Provided "as is", without warranty of any kind: use at your own risk. See the
[LICENSE](https://github.com/schroeder247/community-zabbix/blob/main/LICENSE).

This project is not affiliated with, endorsed by or sponsored by Zabbix LLC. Zabbix is a registered trademark of Zabbix LLC.
