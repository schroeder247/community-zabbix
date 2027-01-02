<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Security controls and their tests

Which safeguards the libraries and modules document, and which tests hold each one. The tests and the source are the evidence:
no penetration test and no security discovery scan has been run on this project. Passing tests don't certify a deployment.

The methods each control needs are listed in `CONTROLS` in [the results checker](https://github.com/schroeder247/community-zabbix/blob/main/tests/checks/check_controls.py), by topic:
HTTP and login, classified data, the generated model, wire trust and limits, incoming connections, agents, plugins and stores,
proxy admission, PowerShell credentials and commands, and the build. Linux CI and the release build
[require every one to pass](../TESTING.md#security-regression-gate), on .NET 10 and on .NET 11, before anything is packed.

## What to verify before deployment

1. **Decide how a peer is identified.** For the framed Zabbix protocols, supply the
   intended CA, issuer and subject. Have a process for updating the CRL and
   rebuilding the client or listener after certificate changes. These options
   are separate from HTTPS configuration for the web API.
2. **Set the listener's peer list and each host's policy.** Check the proxy's
   configuration revision and a value in server history. A connected TCP client,
   an accepted request and a stored sample are three separate observations.
3. **Treat configuration, raw exceptions, diagnostic output and queues as private.**
   Keep unredacted exports and durable monitoring data in access-controlled storage.
   Check the chosen telemetry destination and its access and retention policy.
4. **Decide which code runs in the service process.** Load only reviewed plugins,
   handlers and task providers. Use dedicated identities with access limited to
   the data and actions each role requires.
5. **Verify deployment-specific choices separately.** Test the actual role profiles,
   configured CA and CRL update process, operating system permissions, and applicable
   requirements for stored data before enabling production traffic.

## Evidence by component

The checks below use existing regression assertions and reviewed source paths.
The [project policy](../../SECURITY.md) describes the support and reporting rules.

### API, credentials and generated code

- [SDK HTTP configuration](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.Sdk/ZabbixClientServiceCollectionExtensions.cs)
  disables automatic redirects in its default handler. Confirm the effective settings
  if the application supplies or modifies the handler. The tests check the default
  redirect rule, reply identity and login lifecycle. Asynchronous disposal logs out
  the owned session. A shared container owns the lifetime of a shared session.
- [Classified logging](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.Abstractions/ZabbixRedactionBuilderExtensions.cs)
  and [the transport](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.Sdk/JsonRpcTransport.cs) have different jobs.
  Classified event arguments are protected in both formatted messages and structured
  state. The original API error can still be available to a caller handling an exception.
  Verify the output of any application-specific serializer or exporter before retaining it.
  The [cross-library test](https://github.com/schroeder247/community-zabbix/blob/main/tests/Zabbix.Tests/DesignConformanceTests.Redaction.cs)
  exercises classified parameters with a logger that supplies no redaction of its own.
  Microsoft describes the underlying [redaction model](https://learn.microsoft.com/en-us/dotnet/core/extensions/data-redaction).
- [Generated secret metadata](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.Generator/ZabbixSecretNames.cs) and
  [typed API replies](https://github.com/schroeder247/community-zabbix/blob/main/tests/Zabbix.Tests/ApiReplyModelTests.cs) are checked for
  secret-free display, including generated tokens and device initialization.
  An object can still hold sensitive values that its text representation omits.
  [Configuration exports](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.PowerShell/Commands/ExportZbxConfigurationCommand.cs)
  redact by default. The tests distinguish explicit `-Unredacted` from confirmation
  controls and cover JSON, XML and YAML. As [the export documentation explains](../reference/known-limitations.md#powershell),
  this policy recognizes known fields and names. Treat free text, URLs and
  scripts in an export as private even after redaction.

### Wire, agent and proxy

- [Wire certificate trust](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.Wire/Protocol/ZabbixCertificateTrust.cs)
  uses configured roots and local revocation lists. Hostname matching is outside
  that protocol's policy. The tests cover acceptance by the configured CA, rejection
  by another CA, subject matching, CRL expiry, revocation and certificate lifetime.
  For the required names see [Zabbix certificate configuration](https://www.zabbix.com/documentation/7.4/en/manual/encryption/using_certificates).
  The [routing tests](https://github.com/schroeder247/community-zabbix/blob/main/tests/Zabbix.Tests/RedirectTests.cs) separately verify
  the wire redirect limit, revision order and scope of the selected destination.
- [Agent key rules](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.Agent/ZabbixKeyRules.cs) use the first matching
  rule. The tests check the default command-key policy, file settings and initial
  active configuration. [The runtime integration](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.Agent.DotNet/DotNet/ZabbixDotNetIpcClient.cs)
  has tests for reply lengths and selecting the service name from environment data.
  Access to the monitored process is a deployment decision.
- [Listener peers](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.Proxy/Listening/ZabbixAllowedPeers.cs) restrict
  connections. [Proxy admission](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.Proxy/Proxy/ZabbixProxyAdmission.cs)
  also checks the connection against the monitored host and item. Tests exercise
  active checks and submitted values, per-host connection kinds, identity, sender
  limits and disabled items. Specify allowed senders explicitly. The regression
  for an empty `trapper_hosts` entry uses 7.0 and 8.0 fixtures, which have
  different defaults. A standalone listener has its own rules.
- [The plugin loader](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.Agent.Plugins/Hosting/ZabbixPluginLoader.cs)
  checks Unix write permissions and ownership. Its dependency isolation does
  not give plugins a separate OS identity. Microsoft's
  [plugin guidance](https://learn.microsoft.com/en-us/dotnet/core/tutorials/creating-app-with-plugin-support)
  recommends an OS or virtualization boundary for untrusted code.
- [File store tests](https://github.com/schroeder247/community-zabbix/blob/main/tests/Zabbix.Tests/FileStoreTests.cs) check Unix mode `0700` on
  the store directory and exclusive use of that directory. [Entity Framework tests](https://github.com/schroeder247/community-zabbix/blob/main/tests/Zabbix.Tests/EfStorageTests.cs)
  check persisted sequence order with SQLite and a disposable PostgreSQL database.
  These checks provide no evidence of encryption at rest, backup permissions or a
  production database role policy.

### PowerShell, automation and packaging

- [PowerShell credentials](https://github.com/schroeder247/community-zabbix/blob/main/tests/Zabbix.PowerShell.Tests/CredentialParameterTests.cs)
  and [command logging](https://github.com/schroeder247/community-zabbix/blob/main/tests/Zabbix.PowerShell.Tests/ModuleRedactionTests.cs)
  have separate checks. They cover credential binding, token presentation, session
  redaction and runspace routing. The [OTLP exporter](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.PowerShell.Otlp/ZabbixOtlpExporters.cs)
  has a process-level log threshold check. It does not evaluate a production collector.
- [Server-wire command tests](https://github.com/schroeder247/community-zabbix/blob/main/tests/Zabbix.PowerShell.Tests/ServerCommandsTests.cs)
  require anonymous item and media tests to reject an unencrypted API-discovered remote node before any frame is sent.
  [TLS command tests](https://github.com/schroeder247/community-zabbix/blob/main/tests/Zabbix.PowerShell.Tests/WireTlsCommandsTests.cs)
  keep the same API-discovered item test available over an authenticated pre-shared-key connection.
- [Confirmation tests](https://github.com/schroeder247/community-zabbix/blob/main/tests/Zabbix.PowerShell.Tests/ErrorAndConfirmationTests.cs)
  verify previews and noninteractive behavior. [Import tests](https://github.com/schroeder247/community-zabbix/blob/main/tests/Zabbix.PowerShell.Tests/ImportRuleGateTests.cs)
  exercise the extra question for deletion rules. Use
  [PowerShell's preview and confirmation controls](https://learn.microsoft.com/en-us/powershell/scripting/learn/deep-dives/everything-about-shouldprocess)
  to verify intent. Server permissions govern authorization.
- [Agent module sessions](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.PowerShell.Agent/Commands/ZabbixAgentSession.cs)
  and [passive proxy sessions](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.PowerShell.Proxy/Commands/ZabbixPassiveProxySession.cs)
  are checked for peer and key selection, configuration callbacks, session identity
  and certificate lifetime. A script's runspace manages state and cancellation.
  The script runs with the host process's permissions.
- [Analyzer diagnostics](https://github.com/schroeder247/community-zabbix/blob/main/tests/Zabbix.Tests/VersionAnalyzerTests.cs) check target
  version compatibility. [API fakes](https://github.com/schroeder247/community-zabbix/blob/main/tests/Zabbix.Tests/FakeZabbixApiTests.cs)
  and [server fakes](https://github.com/schroeder247/community-zabbix/blob/main/tests/Zabbix.Tests/FakeZabbixServerTests.cs) check write
  retry behavior and host refusal semantics in the test harness. These checks
  validate the supporting tools used in regression tests.
- [Locked restore](https://learn.microsoft.com/en-us/nuget/consume-packages/package-references-in-project-files)
  checks the committed dependency graph. [Package verification](https://github.com/schroeder247/community-zabbix/blob/main/tools/Test-ZbxPackages.ps1)
  checks metadata, accompanying files, exact family dependency versions and consumer
  behavior. A software bill of materials inventories the components shipped.
  These checks do not establish the security of individual third-party packages.

## Run the plugin tests in isolation

For separate plugin evidence, run the existing `PluginLoaderTests` class in
a disposable rootless Podman container per framework. Copy the corresponding
`tests/Zabbix.Tests/bin/Release/<framework>` output and mount the copy read-only
as `/tests` in the matching .NET SDK container. Disable networking. Run the
following inside the container from its writable temporary directory.

```bash
dotnet /tests/Zabbix.Tests.dll --filter-class Community.Zabbix.Tests.PluginLoaderTests
```
