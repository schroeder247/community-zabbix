<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Community Zabbix documentation

A .NET SDK and PowerShell modules for Zabbix 7.0, 7.4 and 8.0. The documentation is organized as two learning paths,
one for C# developers and one for PowerShell administrators, plus reference material. Read it here on GitHub, or on the
[documentation site](https://schroeder247.github.io/community-zabbix/), which adds search and the .NET API reference. For a
recipe or a quick answer, use the [wiki](https://github.com/schroeder247/community-zabbix/wiki).

## Start

| Page | What it covers |
| --- | --- |
| [Overview](start/overview.md) | Why the project exists, what each package and module is for, and how they fit together |
| [Zabbix concepts](start/zabbix-concepts.md) | Hosts, items, keys, templates, triggers and the two protocols, for readers new to Zabbix |
| [Install](start/install.md) | Supported versions, and installing from nuget.org, the PowerShell Gallery, a release or source |
| [Run a lab server](start/lab.md) | A Zabbix server to practise on, in a codespace or in containers on your machine |

## Learn

The two paths teach the same things, each in its own language:

| To | In C# | In PowerShell |
| --- | --- | --- |
| Create a host, send a value and read it back | [1. Your first program](sdk/01-quickstart.md) | [1. Your first commands](powershell/01-quickstart.md) |
| Connect, and read any object | [2. The API client](sdk/02-api-client.md), [3. Query with LINQ](sdk/03-linq-queries.md) | [2. Connect and read](powershell/02-connect-and-read.md) |
| Create, change and remove objects, in batches | [2. The API client](sdk/02-api-client.md), [4. The API at scale](sdk/04-api-at-scale.md) | [3. Manage objects](powershell/03-manage-objects.md), [4. Administration tasks](powershell/04-admin-tasks.md) |
| Send, read and watch values | [5. The wire client](sdk/05-wire-client.md), [6. Read and watch values](sdk/06-read-and-watch-values.md) | [5. Send, read and watch values](powershell/05-values.md) |
| Run an agent that answers your own keys | [7. Agents](sdk/07-agents.md), [8. Custom items](sdk/08-custom-items.md) | [6. Agents](powershell/06-agents.md) |
| Run a proxy, and read a connector's stream | [11. Proxies](sdk/11-proxies.md), [12. Listeners](sdk/12-listeners.md) | [7. Proxies and connectors](powershell/07-proxies.md) |
| Run unattended, with TLS, logs and telemetry | [13. Configuration](sdk/13-configuration.md), [14. TLS and PSK](sdk/14-tls-and-psk.md), [15. Telemetry](sdk/15-telemetry.md) | [8. Automation](powershell/08-automation.md) |

Each kind of page answers a different question:

| You ask | Read |
| --- | --- |
| "Teach me, step by step" | A path's chapters, in order |
| "How do I solve this problem?" | [The guides](guides/README.md), which use several parts together, and the [samples](../samples/README.md) |
| "Give me the lines to copy" | The [wiki](https://github.com/schroeder247/community-zabbix/wiki)'s recipes and cheat sheet |
| "What does this take and return?" | [Reference](#reference), or `Get-Help` in the shell |
| "Why does it work this way?" | [Zabbix concepts](start/zabbix-concepts.md), and the [architecture](design/architecture.md) |

### The .NET path

| Level | Chapters |
| --- | --- |
| Beginner: manage Zabbix through its API | [1. Your first program](sdk/01-quickstart.md) · [2. The API client](sdk/02-api-client.md) · [3. Query with LINQ](sdk/03-linq-queries.md) · [4. The API at scale](sdk/04-api-at-scale.md) |
| Intermediate: monitoring data and agents | [5. The wire client](sdk/05-wire-client.md) · [6. Read and watch values](sdk/06-read-and-watch-values.md) · [7. Agents](sdk/07-agents.md) · [8. Custom items](sdk/08-custom-items.md) · [9. Stores](sdk/09-stores.md) · [10. .NET applications](sdk/10-dotnet-applications.md) |
| Advanced: extend Zabbix, run in production | [11. Proxies](sdk/11-proxies.md) · [12. Listeners](sdk/12-listeners.md) · [13. Configuration](sdk/13-configuration.md) · [14. TLS and PSK](sdk/14-tls-and-psk.md) · [15. Telemetry](sdk/15-telemetry.md) · [16. Test your code](sdk/16-testing.md) |

[About the .NET path](sdk/README.md) explains how the chapters work.

### Advanced guides

| Guide | The problem it solves |
| --- | --- |
| [About the guides](guides/README.md) | Whether to write an agent or a proxy, and which |
| [Feed your own checks into network discovery](guides/network-discovery.md) | Let Zabbix's discovery actions create hosts from what your code finds |
| [Poll devices Zabbix can't reach](guides/protocol-gateway.md) | One proxy that polls many devices over their own protocol |
| [Run remote commands through a proxy](guides/remote-commands.md) | Act on a remote device from the frontend, without a shell |
| [Let agents register themselves](guides/self-registering-agents.md) | Hosts that appear as instances of an application start |
| [Explore the Zabbix database](guides/explore-the-database.md) | Totals across every item and trigger, with EF Core, in C# and PowerShell |
| [Keep hosts in step with Active Directory](guides/active-directory-hosts.md) | A Windows service that creates a host for each computer in the domain |
| [Manage agents and proxies on a web page](guides/web-ui.md) | A page of your own that sets up, changes and watches the SDK's agents and proxies |
| [Run a service in production](guides/run-in-production.md) | Survive restarts, outages and a container's stop |
| [Move from Zabbix's tools](guides/move-from-zabbix-tools.md) | Replace `zabbix_sender`, `zabbix_get`, `curl` or an agent without a gap |
| [Keep secrets and rotate them](guides/secrets-and-rotation.md) | Change tokens, keys and certificates without an outage |
| [Send a lot of values](guides/high-throughput.md) | Which number to change when values arrive late or get lost |
| [Ship agent plugins](guides/ship-agent-plugins.md) | Teams add item keys to one agent, each with its own releases |
| [LLD and dependent items](guides/lld-and-dependent-items.md) | Discover dynamic entities inside a host from one JSON snapshot |
| [Least-privilege automation](guides/least-privilege-automation.md) | Scoped API roles, tag-filtered user groups, expiring tokens, and secret/vault macros |
| [Alert noise and correlation](guides/alert-noise-and-correlation.md) | Cut duplicate alerts with global event correlation, actions, and webhooks |
| [From Python to C# and PowerShell](guides/from-python-to-csharp-and-powershell.md) | Thirteen tasks of `zabbix_utils` and `pyzabbix` scripts, side by side in the three languages |

### The PowerShell path

| Level | Chapters |
| --- | --- |
| Administer Zabbix | [1. Your first commands](powershell/01-quickstart.md) · [2. Connect and read](powershell/02-connect-and-read.md) · [3. Manage objects](powershell/03-manage-objects.md) · [4. Administration tasks](powershell/04-admin-tasks.md) · [5. Send, read and watch values](powershell/05-values.md) |
| Run agents and proxies | [6. Agents](powershell/06-agents.md) · [7. Proxies and connectors](powershell/07-proxies.md) |
| Automate | [8. Automation](powershell/08-automation.md) |

[About the PowerShell path](powershell/README.md) explains how the chapters work.

## Reference

| Reference | What it is |
| --- | --- |
| [.NET API reference](https://schroeder247.github.io/community-zabbix/api/) | Every public type and member, on the documentation site |
| Command reference: [Community.Zabbix](reference/Community.Zabbix/README.md), [Community.Zabbix.Agent](reference/Community.Zabbix.Agent/README.md), [Community.Zabbix.Proxy](reference/Community.Zabbix.Proxy/README.md) | One page per command, the text `Get-Help -Full` shows |
| [Features](reference/features.md) | Everything each package and module can do |
| [Bundled items](reference/bundled-items.md) | Zabbix's own item keys that every agent answers, by platform |
| [Configuration keys](reference/configuration-keys.md) | Every key of the `Zabbix` configuration section, with its default |
| [Log events](reference/log-events.md) | Every event the libraries log, what it means and what to do |
| [API client options](reference/api-client-options.md) | The API client's builder verbs, exceptions, deadlines and retry defaults |
| [Agent file mapping](reference/agent-file-mapping.md) | What happens to each parameter of a Zabbix agent's configuration file |
| [.NET template catalog](reference/dotnet-template-catalog.md) | The items and triggers of the two .NET templates |
| [Troubleshooting](reference/troubleshooting.md) | What an error means, how to fix it, and how to turn on logging |
| [Known limitations](reference/known-limitations.md) | Known gaps and deliberate limits |
| [Glossary](reference/glossary.md) | Every Zabbix, SDK and module term these pages use |
| [Specifications](specs/README.md) | Normative contracts: wire/API protocols, storage segment format, resilience, and thread safety |
| [Generator diagnostics](generator-diagnostics.md) | The source generator's diagnostics and obsolete-member ids |
| [Analyzer diagnostics](analyzer-diagnostics.md) | Version checks (ZBX2001–ZBX2003), query tags (ZBX2004) and calls on the wrong batch client (ZBX2005) |
| [Samples](../samples/README.md) | Complete programs and scripts, one task each |
| [Changelog](../CHANGELOG.md) | What each release changes |

## The project

| Page | What it covers |
| --- | --- |
| [Contributing](../CONTRIBUTING.md) | Reporting problems, the gates, conventions, pull requests and releases |
| [Building and testing](TESTING.md) | The test suites, the live lab and regenerating the API model |
| [Architecture](design/architecture.md) and [design decisions](design/decisions.md) | How the SDK is built and why |
| [The PowerShell module contract](design/powershell-module.md) and [binding](design/powershell-binding.md) | How the modules are built on the SDK |
| [Security controls](design/security-controls.md) | The safeguards, the tests that hold them, and what to check before you deploy |
| [Platform survey](design/platform-survey.md) | The Microsoft libraries the agents, proxies and listeners are built on |
| [Architecture decision records](adr/README.md) | Every design decision, with its context |
| [The API model extractor](../tools/ZabbixApiExtract/README.md) | How the API model is extracted from Zabbix's source |
| [Security](../SECURITY.md), [License, trademark and warranty](LEGAL.md), [Third-party notices](../THIRD-PARTY-NOTICES.md), [Code of conduct](../CODE_OF_CONDUCT.md) | Policies and legal terms |
