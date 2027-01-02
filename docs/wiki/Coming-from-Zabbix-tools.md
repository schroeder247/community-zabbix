<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Coming from Zabbix's tools

If you already use `zabbix_sender`, `zabbix_get` or the raw API, this page maps what you know.

## `zabbix_sender`

```bash
zabbix_sender -z zabbix.example -p 10051 -s web-01 -k app.requests -o 42
```

```powershell
Send-ZbxData -Server 'zabbix.example:10051' -HostName 'web-01' -Key 'app.requests' -Value 42
```

```csharp
using Community.Zabbix;

await using var wire = new ZabbixWireClient("zabbix.example:10051");
await wire.SendAsync("web-01", new ZabbixItemKey<long>("app.requests"), 42);
```

| `zabbix_sender` | `Send-ZbxData` | C# |
| --- | --- | --- |
| `-z`, `-p` | `-Server host:port` | The client's constructor |
| `-s`, `-k`, `-o` | `-HostName`, `-Key`, `-Value` | The arguments of `SendAsync` |
| `-i` (a file of values) | Objects from the pipeline, such as `Import-Csv` rows | `SendAsync(batch => batch.Add(…))` |
| `-T`, `-N` (timestamps) | `-Clock`, `-Ns` | `ZabbixValue` with a clock |
| `--tls-connect psk`, `--tls-psk-identity`, `--tls-psk-file` | `-PskIdentity`, `-Psk` | `WithPsk(identity, key)` |
| `--tls-cert-file`, `--tls-key-file`, `--tls-ca-file` | `-Certificate`, `-CertificateKey`, `-CertificateAuthority` | `WithCertificate(certificate, key, ca)` |

As with `zabbix_sender`, a send can succeed and still report failed values. Check `Failed`.

## `zabbix_get`

```bash
zabbix_get -s web-01 -k 'system.cpu.load[all,avg1]'
```

```powershell
Get-ZbxAgentItem -Agent 'web-01' -Key 'system.cpu.load[all,avg1]'
```

```csharp
using Community.Zabbix;

await using var wire = new ZabbixWireClient();
ZabbixAgentAnswer answer = await wire.GetAgentItemAsync("web-01", "system.cpu.load[all,avg1]");
```

The agent's `Server` setting must allow your address, as it must for `zabbix_get`.

## The API with `curl`

```bash
curl https://zabbix.example/api_jsonrpc.php \
  -H 'Content-Type: application/json-rpc' -H "Authorization: Bearer $ZABBIX_API_TOKEN" \
  -d '{"jsonrpc":"2.0","method":"host.get","params":{"filter":{"host":["web-01"]}},"id":1}'
```

```powershell
Get-ZbxHost -Name 'web-01'
Invoke-ZbxApi -Method host.get -Body @{ filter = @{ host = 'web-01' } }     # the same call by its method name
```

```csharp
var hosts = await zabbix.Hosts.Where(h => h.HostName == "web-01").ToListAsync();
```

## Python (`zabbix_utils` and `pyzabbix`)

The same work in the three languages:

```python
from zabbix_utils import ZabbixAPI, Sender, ItemValue

api = ZabbixAPI(url="https://zabbix.example/")
api.login(token=token)
hosts = api.host.get(filter={"host": ["web-01"]}, selectInterfaces=["ip"])
Sender(server="zabbix.example", port=10051).send([ItemValue("web-01", "app.requests", 42)])
```

```csharp
using Community.Zabbix;

await using var zabbix = new ZabbixClient("https://zabbix.example/", token);
await using var wire = new ZabbixWireClient("zabbix.example");
var hosts = await zabbix.Hosts
    .Where(h => h.HostName == "web-01")
    .Include(h => h.Interfaces)
    .ToListAsync();
await wire.SendAsync("web-01", new ZabbixItemKey<long>("app.requests"), 42);
```

```powershell
Connect-ZbxServer -Uri https://zabbix.example/ -ApiToken $token -Trapper zabbix.example:10051
$hosts = Get-ZbxHost -Name 'web-01' -Include Interfaces
Send-ZbxData -HostName 'web-01' -Key 'app.requests' -Value 42
```

[From Python to C# and PowerShell](../guides/from-python-to-csharp-and-powershell.md) compares thirteen whole tasks side by side. This
table maps the calls:

| Python (`zabbix_utils` / `pyzabbix`) | Community Zabbix (.NET) | Community Zabbix (PowerShell) |
| --- | --- | --- |
| `zabbix_utils.ZabbixAPI(url)` + `login(token=...)` | `new ZabbixClient(url, token)` | `Connect-ZbxServer -Uri ... -ApiToken ...` |
| `AsyncZabbixAPI` (`aiohttp`) | Native `async`/`await`, `ZabbixBatch` | `-BatchSize` with `-ThrottleLimit`, or `ForEach-Object -Parallel` |
| `api.host.get({'output': [...], 'selectInterfaces': [...]})` | `zabbix.Hosts.Where(...).Include(h => h.Interfaces).ToListAsync()` | `Get-ZbxHost -Include Interfaces` |
| `api.host.massadd(...)` | `zabbix.Hosts.MassAddAsync(...)` | `Add-ZbxHostTemplate`, `Add-ZbxHostGroupMember` |
| `api.configuration.export` / `import` / `importcompare` | `zabbix.Configuration.ExportAsync` / `ImportAsync` / `ImportCompareAsync` | `Export-ZbxConfiguration`, `Import-ZbxConfiguration`, `Compare-ZbxConfiguration`, `Test-ZbxConfiguration` |
| `api.maintenance.create(...)` | `zabbix.Maintenances.CreateAsync(...)` | `New-ZbxMaintenance` |
| `api.problem.get` + `event.acknowledge` | `zabbix.Problems.Where(...).AcknowledgeAsync(...)` | `Get-ZbxProblem` + `Confirm-ZbxProblem` |
| `api.history.get` / `api.trend.get` | `EnumerateHistoryAsync` / `EnumerateTrendsAsync` | `Get-ZbxHistory` / `Get-ZbxTrend` |
| `api.sla.getsli(...)` | `zabbix.Slas.GetSliAsync(...)` | `Get-ZbxSli` |
| `Sender(server, port, chunk_size=250).send([ItemValue(...)])` | `ZabbixWireClient.SendAsync(...)` | `Send-ZbxData` |
| `Sender(use_config=True)` | `AddZabbixAgentFile(...)` | Explicit connection parameters |
| `Getter(host, 10050).get('...')` | `ZabbixWireClient.GetAgentItemAsync(...)` | `Get-ZbxAgentItem` |
| `api.history.push(...)` (7.0+) | `zabbix.History.PushAsync(...)` | `Send-ZbxHistory` |

> [!TIP]
> An older script can fail on a current server before you move it: Zabbix 8.0 refuses the `auth` field of a request's body, so the token
> goes in the `Authorization: Bearer` header, and template groups are in `templategroup`, not `hostgroup`.

## Choosing between Community Zabbix, Python, Ansible and Terraform

| Tool | Best fit |
| --- | --- |
| **Community Zabbix (.NET)** | Applications, services, embedded agents/proxies, strongly typed LINQ queries, durable stores, and Native AOT binaries |
| **Community Zabbix (PowerShell)** | Windows/Linux ops automation, CSV/pipeline admin scripts, Active Directory sync, and interactive troubleshooting |
| **Python (`zabbix_utils`)** | Existing Python ops tooling, Linux cron scripts, or teams already standardized on Python |
| **Ansible (`community.zabbix`) / Terraform** | Declarative infrastructure-as-code alongside server provisioning and configuration management |

## Names that differ

| The API says | The SDK and the modules say | Why |
| --- | --- | --- |
| `host` | `HostName` | The technical name |
| `name` (of a host) | `VisibleName` | The name the frontend shows |
| `key_` | `Key` | |
| `output: "extend"` | `ZabbixOutput.Extend` | |
| `selectTags` | `SelectTags`, or `-Include Tags` | |

> [!NOTE]
> In PowerShell, `New-ZbxHost -Name` sets the technical name, and `-DisplayName` the visible one.

More: [The wire client](../sdk/05-wire-client.md) · [Connect and read](../powershell/02-connect-and-read.md)
