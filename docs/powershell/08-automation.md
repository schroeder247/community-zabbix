<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 8. Automation

**The PowerShell path** · Chapter 8 of 8 · Before this: [7. Proxies and connectors](07-proxies.md)

## Why it's included

A script that runs from a scheduler has no one watching it. It must read its credentials from a secret store, retry
what can be retried, fail with an exit code a scheduler sees, and leave a trace when something goes wrong. This chapter
collects what the modules provide for that: connections passed into parallel runspaces, retries, TLS for the Zabbix
protocol, and logs, traces and metrics exported over OTLP.

## What it can do

| Task | Where |
| --- | --- |
| Run against several servers, and in parallel runspaces | [Connect to a server](02-connect-and-read.md#connect-to-a-server), [exercise 8.1](#try-it) |
| Retry failed calls safely | [Retry a failed call](03-manage-objects.md#retry-a-failed-call) |
| Run a script with nobody at the keyboard, and report failure with an exit code | [Run a script from a scheduler](#run-a-script-from-a-scheduler) |
| Keep an agent or proxy session running as a service or in a container | [Keep a session running](#keep-a-session-running) |
| Encrypt every Zabbix protocol command | [Encrypt the Zabbix protocol](#encrypt-the-zabbix-protocol), [Try a pre-shared key on the lab](#try-a-pre-shared-key-on-the-lab) |
| See what a command sends, and export logs, traces and metrics | [Logs and telemetry](#logs-and-telemetry) |

## Run a script from a scheduler

A scheduler, a service manager and a CI job all start a script the same way:

```powershell
pwsh -NoProfile -NonInteractive -File ./Update-Hosts.ps1
```

- `-NoProfile` keeps a profile's settings out of the run. `-NonInteractive` turns every prompt into an error. Without it, a
  command that lacks a mandatory parameter, or that asks for confirmation, waits for an answer that never comes.
- The account that runs the job needs the modules: install them for that account, or for all users
  ([Install](../start/install.md)).
- A command that deletes asks for confirmation. Give it `-Confirm:$false` in a script, as the clean-up blocks of this path do.
- A failed API call is a non-terminating error, so a script goes on after it and `pwsh` exits with 0. Set
  `$ErrorActionPreference = 'Stop'` and exit with a code of your own, as [exercise 8.2](#try-it) does. That script exits with 0
  when it succeeds and with 1 when a call or the connection fails, which is what a scheduler reads.
- The token comes from a secret store or from the job's environment, never from the script.

A secret store keeps the token outside the script. With Microsoft's `SecretManagement` and `SecretStore` modules, the account
that runs the job stores it once. [Use the SecretStore in
automation](https://learn.microsoft.com/powershell/utility-modules/secretmanagement/how-to/using-secrets-in-automation)
describes how a job unlocks the vault without a prompt:

```powershell
Install-PSResource Microsoft.PowerShell.SecretManagement, Microsoft.PowerShell.SecretStore
Register-SecretVault -Name SecretStore -ModuleName Microsoft.PowerShell.SecretStore -DefaultVault
Set-Secret -Name ZabbixApiToken -SecureStringSecret (Read-Host -AsSecureString 'API token')
```

A CI system hands a secret to a job as an environment variable instead. `ConvertTo-SecureString` makes it the `SecureString` that
`-ApiToken` takes, as the [lab](../start/lab.md) does:

```powershell
$token = ConvertTo-SecureString $env:ZABBIX_API_TOKEN -AsPlainText -Force
Connect-ZbxServer -Uri https://zabbix.example/ -ApiToken $token
```

In a crontab, the same command line runs the script every night at 02:00 and keeps its output:

```text
0 2 * * * pwsh -NoProfile -NonInteractive -File /opt/zabbix-scripts/Update-Hosts.ps1 >> /var/log/zabbix-scripts.log 2>&1
```

On Windows, the command line is the action of a Task Scheduler task: the program is `pwsh.exe`, and the rest are its arguments.

## Keep a session running

An agent or proxy session ([chapter 6](06-agents.md), [chapter 7](07-proxies.md)) lives in the PowerShell process that started
it. A `Start-` command returns at once, so a script that ends after it ends the session too: `pwsh` exits, and the agent is gone.
A script that is the agent ends with `Wait-ZbxSession`, which keeps the process alive while the sessions work:

```powershell
# agent.ps1: an active agent that runs until the process is stopped
Import-Module Community.Zabbix.Agent
$handlers = New-ZbxAgentHandler -KeyName 'app.health' -ScriptBlock { 'ok' }
Start-ZbxActiveAgent -Name web -HostName web-01 -Server zabbix.example:10051 -Handler $handlers -NoWait
Wait-ZbxSession
```

- `Wait-ZbxSession` is a command of `Community.Zabbix`, which the agent and proxy modules load, so it is there with either
  of them. Without arguments it waits for every session of the PowerShell session, of every kind: a script that starts an
  active agent, a passive agent and a proxy ends with the one command. It returns when the last session has stopped.
- `-Name` takes names and wildcards and selects the sessions of any kind that have the name. `-Kind` narrows them
  to a kind, and `Get-ZbxSession`'s output can be piped instead. `-Timeout` ends the wait
  after that long and leaves the sessions running.
- While it waits, it writes the warnings and errors the sessions log, as they happen, to the script's streams, where a service
  manager or a container's log collects them.
- `-NoWait` on the `Start-` command starts the agent even when the server can't be reached yet, as at boot. The session keeps
  trying. Without it, a server that doesn't answer within `-Timeout` ends the script with an error.
- `Ctrl+C` and a stopped pipeline stop the sessions in order before the command passes the stop on, so the values they still
  hold are sent.
- The terminate signal (`SIGTERM`) that a service manager or a container runtime sends stops the sessions the same way. The
  command then returns, and the script runs to its end. The PowerShell session remembers that the process was asked to
  end: a later `Wait-ZbxSession` in the script stops its sessions and returns at once, so one signal ends a script with
  several waits. A signal that arrives while no `Wait-ZbxSession` runs ends the process at once, as it does without the
  module.
- Run it with the command line of the section above. Under systemd, that is the unit's `ExecStart`, with `Restart=on-failure`.
  In a container, it is the entry point.
- The [PowerShellProxy](https://github.com/schroeder247/community-zabbix/tree/main/samples/PowerShellProxy) sample's README
  shows it for a proxy.

## Encrypt the Zabbix protocol

These commands take the same set of TLS parameters: `Send-ZbxData`, `Get-ZbxAgentItem`, the server's commands
(`Get-ZbxQueue`, `Get-ZbxServerStatus`, and others), the agent commands, and the proxy commands.

| Parameter | What it is | Zabbix's setting |
| --- | --- | --- |
| `-Tls` | How a connection you open is protected: `Unencrypted`, `Psk` or `Certificate`. Inferred from the other parameters when you leave it out. | `TLSConnect` |
| `-TlsAccept` | On a listener, which connections it accepts, one or several: `-TlsAccept Unencrypted,Psk`. | `TLSAccept` |
| `-PskIdentity` | The key's name, which is not a secret. The other end must know the key under the same identity. | `TLSPSKIdentity` |
| `-Psk` | The pre-shared key: a `SecureString`, or the path of a key file. | `TLSPSKFile` |
| `-Certificate`, `-CertificateKey` | Your certificate and its private key, as PEM files. | `TLSCertFile`, `TLSKeyFile` |
| `-CertificateAuthority`, `-CertificateRevocationList` | The CA that signs the other end's certificate, and a list of revoked ones, as PEM files. | `TLSCAFile`, `TLSCRLFile` |
| `-ServerIssuer`, `-ServerSubject` | The issuer and subject the other end's certificate must carry. | `TLSServerCertIssuer`, `TLSServerCertSubject` |

```powershell
Send-ZbxData -Server 'zabbix.example:10051' -HostName 'web-01' -Key 'app.status' -Value 'ok' `
    -PskIdentity 'web-01' -Psk ./web-01.psk
Get-ZbxAgentItem -Agent 'web-01' -Key 'agent.ping' -Certificate ./client.crt -CertificateKey ./client.key `
    -CertificateAuthority ./ca.crt -ServerSubject 'CN=web-01,O=Example'
```

- `-Psk` takes a `SecureString` or the path of a key file. It's never written to a stream, a log, or an error. A key is 32 to
  512 hexadecimal digits, an even number of them, and a key file holds just those digits, as Zabbix's own key files do.
- Give `-PskIdentity` and `-Psk` together. A command that gets only one fails before it connects, with an error that names the
  option it misses, `PskIdentity` or `Psk`. An agent or proxy session is the exception: `-Psk` alone goes by the session's own
  name, an agent's `-HostName`, an active proxy's `-ProxyName` or a passive proxy's `-Name`.
- `-Tls` is needed only when you give both a key and a certificate. Otherwise a PSK parameter means pre-shared key, a certificate
  parameter means certificates, and none means unencrypted.
- `Connect-ZbxServer` takes the trapper's settings once (`-TrapperTls`, `-TrapperPskIdentity`, `-TrapperPsk`,
  `-TrapperCertificate`, and so on). Every command that sends to the connection's trapper uses them, unless you give it TLS
  parameters of its own.
- The listeners, `Start-ZbxPassiveAgent` and `Start-ZbxPassiveProxy`, take the same credential parameters, and `-TlsAccept` in place of
  `-Tls` (`-TlsAccept Unencrypted,Psk`). Without it, they accept the kinds the credentials given allow, and unencrypted connections only
  when you give none.
- A wire command releases the key it read when its call ends. An agent or proxy session releases it when it stops.

### Try a pre-shared key on the lab

A host's encryption is configuration, on the server: the host says which connections it accepts, and under which identity and
key. This walk-through gives a host a key, sends a value under it, and shows what a sender without the key gets. It needs a
connection, as in [chapter 1](01-quickstart.md#1-connect), and uses the lab's trapper, `localhost:10051`.

1. Make a key and keep it in a file. The file is the secret: on a real machine, only the account that runs the script may read it.

   ```powershell
   $hex = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32)).ToLowerInvariant()
   Set-Content -Path ./psk-01.psk -Value $hex
   ```

2. Create a host that connects and accepts only with that key, and a trapper item on it. The server takes the key as a
   `SecureString`.

   ```powershell
   $encryptedGroup = New-ZbxHostGroup -Name 'Encrypted' -ErrorAction Stop
   $encryptedHost = New-ZbxHost -Name 'psk-01' -Group $encryptedGroup -ErrorAction Stop -TlsConnect Psk -TlsAccept Psk -TlsPskIdentity 'psk-01' `
           -TlsPsk (ConvertTo-SecureString $hex -AsPlainText -Force)
   $encryptedHost |
       New-ZbxItem -Name 'Status' -Key 'app.status' -Type Trapper -ValueType Text -TrapperHosts '0.0.0.0/0,::/0' |
       Format-Table Name, Key
   ```

   ```text
   Name   Key
   ----   ---
   Status app.status
   ```

3. Send a value with the identity and the key file. The server learns a host's key at its next configuration refresh, 10
   seconds later by default. Until then it refuses the handshake, so the loop tries again:

   ```powershell
   do {
       $sent = Send-ZbxData -Server localhost:10051 -HostName 'psk-01' -Key 'app.status' -Value 'ok' `
           -PskIdentity 'psk-01' -Psk ./psk-01.psk -ErrorAction SilentlyContinue
       if (-not $sent) { Start-Sleep -Seconds 5 }
   } until ($sent)
   $sent | Format-List Processed, Failed, Total
   ```

   ```text
   Processed : 1
   Failed    : 0
   Total     : 1
   ```

   While the server doesn't know the key yet, each try fails with
   `The pre-shared-key handshake was refused: handshake_failure(40)`.

4. Send without the key. The connection works, because the trapper also takes unencrypted connections, but the server refuses the
   value for this host:

   ```powershell
   Send-ZbxData -Server localhost:10051 -HostName 'psk-01' -Key 'app.status' -Value 'plain' | Format-List Processed, Failed, Total
   ```

   ```text
   WARNING: Zabbix reported 1 of 1 value(s) failed at localhost:10051

   Processed : 0
   Failed    : 1
   Total     : 1
   ```

   A wrong key under the right identity is refused in the handshake:
   `The pre-shared-key handshake was refused: decrypt_error(51)`.

5. Give the connection the key once, and every command that sends to its trapper uses it:

   ```powershell
   Connect-ZbxServer -Uri http://localhost:8080/ -ApiToken $token -Trapper localhost:10051 `
       -TrapperPskIdentity 'psk-01' -TrapperPsk ./psk-01.psk
   Send-ZbxData -HostName 'psk-01' -Key 'app.status' -Value 'from the connection' | Format-List Processed, Failed
   ```

   ```text
   Processed : 1
   Failed    : 0
   ```

6. A session takes the same parameters. An active agent for the host connects with the key, and a passive agent that is given a
   key accepts only connections that use it:

   ```powershell
   Import-Module Community.Zabbix.Agent
   Start-ZbxPassiveAgent -Name psk-agent -HostName 'psk-01' -AllowedPeer 127.0.0.1 -Port 30152 -PskIdentity 'psk-01' -Psk ./psk-01.psk
   Get-ZbxAgentItem -Agent 127.0.0.1:30152 -Key agent.ping -PskIdentity 'psk-01' -Psk ./psk-01.psk
   Get-ZbxAgentItem -Agent 127.0.0.1:30152 -Key agent.ping
   Stop-ZbxSession -Name psk-agent
   ```

   ```text
   Key        Value IsSupported Error
   ---        ----- ----------- -----
   agent.ping 1     True

   Get-ZbxAgentItem: The peer closed the connection without answering.
   ```

   The session's log says why the second read got no answer: `Connection from 127.0.0.1 refused: unencrypted_not_allowed`.

7. Remove what the walk-through created, and connect again without the key:

   ```powershell
   Remove-ZbxHost -Id $encryptedHost.HostId -Confirm:$false
   Remove-ZbxHostGroup -Id $encryptedGroup.GroupId -Confirm:$false
   Remove-Item ./psk-01.psk
   Connect-ZbxServer -Uri http://localhost:8080/ -ApiToken $token -Trapper localhost:10051
   ```

Certificates work the same way, with the certificate parameters in place of the two PSK ones. The lab's server has no
certificates, so that needs a server you have set up for them.

## Logs and telemetry

For [progress in a pipeline](03-manage-objects.md#track-progress-in-a-pipeline), use
`-ProgressAction` or `$ProgressPreference`. A host using the PowerShell SDK can read
`PowerShell.Streams.Progress` separately from command output and errors.

The modules write the SDK's log to PowerShell's streams:

| Stream | What it shows |
| --- | --- |
| Verbose | Trace records, and the `Polly` lines, so an unreachable server is one error record and not a warning per try |
| Debug | Debug records |
| Information | Information records |
| Warning, error | Warnings and errors |

`-Verbose` and `-Debug` on any command show them for that command:

```powershell
Get-ZbxHost -Name 'Zabbix server' -Debug | Out-Null
```

```text
DEBUG: JSON-RPC host.get #4 →
DEBUG: JSON-RPC host.get #4 ← result in 34.2 ms
```

`-Verbose` adds each try of a call (`VERBOSE: Execution attempt. ... Result: '200' ...`), which shows a retry at work.
`$VerbosePreference = 'Continue'` turns the stream on for a whole script. An agent or proxy session logs in the background
instead, into its own log: [Read a session's log](06-agents.md#read-a-sessions-log).

To export over OTLP, call `Enable-ZbxTelemetry` before you connect. The connections and sessions opened after it export;
`Disable-ZbxTelemetry` stops export for the ones opened after it, and `Get-ZbxTelemetry` shows the setting. Until something
exports, the OpenTelemetry SDK is never loaded. When it is, it loads in a load context of the module's own, so another
module's OpenTelemetry, older or newer, doesn't conflict with it.

```powershell
Enable-ZbxTelemetry -Endpoint http://localhost:4317 -ServiceName zabbix-scripts   # gRPC; -Protocol HttpProtobuf for :4318
Connect-ZbxServer -Uri https://zabbix.example/api_jsonrpc.php -ApiToken $token
(Get-ZbxContext).Current.ExportsTelemetry                                          # True
Get-ZbxTelemetry                                                                   # Endpoint, Protocol, ServiceName, Exporting
```

`Get-ZbxTelemetry` shows the setting, and how many connections and sessions export. After the sample:

```text
Enabled     : True
Source      : Enable-ZbxTelemetry
Endpoint    : http://localhost:4317/
Protocol    :
ServiceName : zabbix-scripts
Headers     :
Exporting   : 1
```

`Protocol` is empty for the default, gRPC. To see the export arrive you need an OTLP collector at the endpoint, such as the
OpenTelemetry Collector. Without one, the commands work as before and the export is dropped.

- A collector that asks for a key takes it as a header: `-Headers @{ 'api-key' = $key }`. `Get-ZbxTelemetry` shows header names only.
- What a parameter leaves out, the `OTEL_*` environment variables give, as for any .NET application. Setting
  `OTEL_EXPORTER_OTLP_ENDPOINT` before `Import-Module` turns export on at load without the command, as in a container.
- One set of exporters serves the process and every connection and session in it, so `Enable-ZbxTelemetry` refuses another
  endpoint while connections or sessions still export: close them first.
- Exported logs start at `Information`. Configure them with `Logging__LogLevel__Default` and `Logging__LogLevel__<category>` in
  the environment.
- Pending telemetry is flushed when a connection closes (`Disconnect-ZbxServer`, a closing runspace, `Remove-Module`), within 10
  seconds.
- The exporter subscribes to the `Community.Zabbix*` activity sources and meters (API, wire, agent, proxy, and store signals).
  For the full list of instrument, tag, and event names, see [15. Telemetry](../sdk/15-telemetry.md).

## Try it

**Exercise 8.1: Count items in parallel.** Count the items of every lab host, the three that
[exercise 3.1](03-manage-objects.md#try-it) creates, four hosts at a time. Start from a new shell, or run
`Disconnect-ZbxServer` first, so the connection you keep is the one you pass in. In a new shell, set `$token` first, as
[chapter 1](01-quickstart.md#1-connect) does.

<details>
<summary>Solution</summary>

```powershell
$zbx = Connect-ZbxServer -Uri http://localhost:8080/ -ApiToken $token -Trapper localhost:10051 -PassThru
Get-ZbxHost -Name 'lab-*' | ForEach-Object -Parallel {
    [pscustomobject]@{ Host = $_.HostName; Items = [ulong](Get-ZbxItem -Host $_ -IncludeTotalCount -First 0 -Connection $using:zbx) }
} -ThrottleLimit 4
```

Each parallel runspace starts unconnected. Pass the connection in with `$using:` rather than connecting again in each one. The
solution writes one row per host, with its name and its number of items, in the order the runspaces finish.

</details>

**Exercise 8.2: Make a script safe to schedule.** Write a script that connects with a token from a secret store, retries what can be
retried, stops at the first error with a clear exit code, and always disconnects. The solution reads the token with `Get-Secret`,
so it needs the vault and the secret from [Run a script from a scheduler](#run-a-script-from-a-scheduler). With no vault at hand,
replace its second line with the environment variable's line from that section.

<details>
<summary>Solution</summary>

```powershell
$ErrorActionPreference = 'Stop'
$token = Get-Secret -Name ZabbixApiToken           # Microsoft.PowerShell.SecretManagement returns a SecureString
Connect-ZbxServer -Uri https://zabbix.example/ -ApiToken $token -MaximumRetryCount 3 -RetryIntervalSec 5
try {
    Get-ZbxHost -Group 'Lab' | Set-ZbxHost -Description "Checked $(Get-Date -Format u)"
}
catch {
    Write-Error "$($_.FullyQualifiedErrorId): $($_.Exception.Message)" -ErrorAction Continue
    exit 1
}
finally {
    Disconnect-ZbxServer
}
```

A failed API call is a non-terminating error, so `$ErrorActionPreference = 'Stop'` makes it end the script. `-MaximumRetryCount` sends a
read again after a failure a retry can help, and a change only when it never reached the server.

Save it as `Update-Hosts.ps1` and run it as a scheduler does, then read the exit code. It is 0 after a run that changed the
hosts, and 1 when the group doesn't exist, the token is refused, or the server can't be reached:

```powershell
pwsh -NoProfile -NonInteractive -File ./Update-Hosts.ps1
$LASTEXITCODE
```

</details>

## Check yourself

- Your scheduled scripts hold no secret, and fail with an exit code a scheduler sees.
- You can say what keeps an agent or proxy session alive when a service runs the script, and what stops it in order.
- You can give a host a pre-shared key, and send to it with the identity and the key.
- You can pass a connection into parallel runspaces.
- You can turn on the module's logging, or export it, when something goes wrong.

## Next

You've finished the PowerShell path. From here:

- The command references: [Community.Zabbix](../reference/Community.Zabbix/README.md),
  [Community.Zabbix.Agent](../reference/Community.Zabbix.Agent/README.md), and
  [Community.Zabbix.Proxy](../reference/Community.Zabbix.Proxy/README.md).
- [The .NET path](../sdk/README.md): write item providers, plugins and proxies in C#, which a session can load.
- [Troubleshooting](../reference/troubleshooting.md#agent-and-proxy-sessions-in-powershell), for sessions and for [the
  modules](../reference/troubleshooting.md#the-powershell-modules), and [Known
  limitations](../reference/known-limitations.md#powershell).
