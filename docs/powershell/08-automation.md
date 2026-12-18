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
| Encrypt every Zabbix protocol command | [Encrypt the Zabbix protocol](#encrypt-the-zabbix-protocol) |
| Export logs, traces and metrics | [Logs and telemetry](#logs-and-telemetry) |

## Encrypt the Zabbix protocol

These commands take the parameters in the [options table](../sdk/14-tls-and-psk.md#set-options): `Send-ZbxData`, `Get-ZbxAgentItem`, the server's commands
(`Get-ZbxQueue`, `Get-ZbxServerStatus`, and others), `Start-ZbxActiveAgent`, and the proxy commands.

```powershell
Send-ZbxData -Server 'zabbix.example:10051' -HostName 'web-01' -Key 'app.status' -Value 'ok' `
    -PskIdentity 'web-01' -Psk ./web-01.psk
Get-ZbxAgentItem -Agent 'web-01' -Key 'agent.ping' -Certificate ./client.crt -CertificateKey ./client.key `
    -CertificateAuthority ./ca.crt -ServerSubject 'CN=web-01,O=Example'
```

- `-Psk` takes a `SecureString` or the path of a key file. It's never written to a stream, a log, or an error.
- `-Tls` is needed only when you give both a key and a certificate. Otherwise a PSK parameter means pre-shared key, a certificate
  parameter means certificates, and none means unencrypted.
- `Connect-ZbxServer` takes the trapper's settings once (`-TrapperTls`, `-TrapperPskIdentity`, `-TrapperPsk`, `-TrapperCertificate`, and so
  on). Every command that sends to the connection's trapper uses them, unless you give it TLS parameters of its own.
- The listeners, `Start-ZbxPassiveAgent` and `Start-ZbxPassiveProxy`, take the same credential parameters, and `-TlsAccept` in place of
  `-Tls` (`-TlsAccept Unencrypted,Psk`). Without it, they accept the kinds the credentials given allow, and unencrypted connections only
  when you give none.
- A wire command releases the key it read when its call ends. An agent or proxy session releases it when it stops.

## Logs and telemetry

The modules write the SDK's log to PowerShell's streams:

| Stream | What it shows |
| --- | --- |
| Verbose | Trace records, and the `Polly` lines, so an unreachable server is one error record and not a warning per try |
| Debug | Debug records |
| Information | Information records |
| Warning, error | Warnings and errors |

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

- A collector that asks for a key takes it as a header: `-Headers @{ 'api-key' = $key }`. `Get-ZbxTelemetry` shows header names only.
- What a parameter leaves out, the `OTEL_*` environment variables give, as for any .NET application. Setting
  `OTEL_EXPORTER_OTLP_ENDPOINT` before `Import-Module` turns export on at load without the command, as in a container.
- One set of exporters serves the process and every connection and session in it, so `Enable-ZbxTelemetry` refuses another
  endpoint while connections or sessions still export: close them first.
- Exported logs start at `Information`. Configure them with `Logging__LogLevel__Default` and `Logging__LogLevel__<category>` in the environment.
- Pending telemetry is flushed when a connection closes (`Disconnect-ZbxServer`, a closing runspace, `Remove-Module`), within 10 seconds.

## Try it

**Exercise 8.1: Count items in parallel.** Count the items of every lab host, four hosts at a time. Start from a new shell, or run
`Disconnect-ZbxServer` first, so the connection you keep is the one you pass in.

<details>
<summary>Solution</summary>

```powershell
$zbx = Connect-ZbxServer -Uri http://localhost:8080/ -ApiToken $token -Trapper localhost:10051 -PassThru
Get-ZbxHost -Name 'lab-*' | ForEach-Object -Parallel {
    [pscustomobject]@{ Host = $_.HostName; Items = Get-ZbxItem -Host $_ -CountOutput -Connection $using:zbx }
} -ThrottleLimit 4
```

Each parallel runspace starts unconnected. Pass the connection in with `$using:` rather than connecting again in each one.

</details>

**Exercise 8.2: Make a script safe to schedule.** Write a script that connects with a token from a secret store, retries what can be
retried, stops at the first error with a clear exit code, and always disconnects.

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

</details>

## Check yourself

- Your scheduled scripts hold no secret, and fail with an exit code a scheduler sees.
- You can pass a connection into parallel runspaces.
- You can turn on the module's logging, or export it, when something goes wrong.

## Next

You've finished the PowerShell path. From here:

- The command references: [Community.Zabbix](../reference/Community.Zabbix/README.md),
  [Community.Zabbix.Agent](../reference/Community.Zabbix.Agent/README.md), and
  [Community.Zabbix.Proxy](../reference/Community.Zabbix.Proxy/README.md).
- [The .NET path](../sdk/README.md): write item providers, plugins and proxies in C#, which a session can load.
- [Troubleshooting](../reference/troubleshooting.md#the-powershell-modules) and [Known limitations](../reference/known-limitations.md#powershell).
