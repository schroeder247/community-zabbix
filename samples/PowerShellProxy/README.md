<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# PowerShellProxy

The [CustomProxy](../CustomProxy/README.md) sample as a PowerShell session. `CustomProxy.ps1 -Setup` creates the same proxy,
host, rule and prototypes with the module's commands, and `CustomProxy.ps1 -Server` starts an active proxy session whose data
provider answers the rule from `inventory.json` and checks the sites.

```powershell
Import-Module Community.Zabbix, Community.Zabbix.Proxy
Connect-ZbxServer -Uri https://zabbix.example/ -ApiToken (Read-Host -AsSecureString 'API token')
./samples/PowerShellProxy/CustomProxy.ps1 -Setup
./samples/PowerShellProxy/CustomProxy.ps1 -Server zabbix.example:10051
Get-ZbxActiveProxy -Name sites-proxy
Stop-ZbxActiveProxy -Name sites-proxy
```

The script returns once the session has started. The session stays in the runspace, as every session of the modules does,
until `Stop-ZbxActiveProxy` or the runspace closes.

## How the session differs from the C# proxy

- **It checks at each upload.** The session runs the SDK's active proxy without a trapper. It pulls its configuration every
  `-RefreshInterval`, 5 seconds here, and asks its providers for a page before each upload, every second, and the provider
  checks what's due then. Each item keeps its own schedule through
  `[Community.Zabbix.ZabbixIntervalExtensions]::GetNextCheck`, as the C# proxy's does.
- **It keeps nothing of the provider's.** A provider's page is made when it's sent: an upload that fails asks the provider
  again, and the proxy's retries and its hold while the server disables uploads are the SDK's. The C# proxy's store keeps
  its values until the server takes them.
- **Any ids.** The provider numbers its rows 0. The session numbers each row above every id it has sent, as a proxy must.
- **The provider runs apart.** The session runs it on a runspace of its own, from the scriptblock's text alone, so the
  provider reads and checks the inventory itself, from the path the script hands it with `-ArgumentList`: the file stays
  data, and none of it becomes code. The script runs the provider once first, so a bad file fails at once. `$script:` variables
  keep the sites and the schedule from one run to the next. `GetNextCheck` is in the agent library,
  `Community.Zabbix.Agent.dll`, which `Community.Zabbix.Proxy` loads when it's imported, so that runspace finds it too.
- **Redirects come as exceptions.** `Invoke-WebRequest -MaximumRedirection 0` reports a redirect it doesn't follow, as it does
  an error status, with an `HttpResponseException` that carries the response.

Provided "as is", without warranty of any kind: use at your own risk.
