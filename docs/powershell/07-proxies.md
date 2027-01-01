<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 7. Proxies and connectors

**The PowerShell path** · Chapter 7 of 8 · Before this: [6. Agents](06-agents.md)

## Why it's included

A proxy collects for a server: at a remote site, behind a firewall, or for checks no agent can run. The
`Community.Zabbix.Proxy` module runs the SDK's proxies as sessions, so a script can be a Zabbix proxy whose checks are
scriptblocks, for example checking web sites or querying an internal API. Zabbix 7.0 and later can also stream events and
history to an HTTP endpoint (a connector), and the module parses that stream into objects.

## What it can do

| Task | Where |
| --- | --- |
| Run an active or passive proxy as a session | [Start a proxy](#start-a-proxy) |
| Register the proxy on the server, give it a host, and see values arrive | [Run an active proxy](#run-an-active-proxy), [Run a passive proxy](#run-a-passive-proxy) |
| Upload values from scriptblocks | [What a data provider returns](#what-a-data-provider-returns) |
| Find out why a proxy session gets no configuration or delivers nothing | [Read a proxy session's log](#read-a-proxy-sessions-log) |
| Speak the proxy protocol once, with no session | [Speak the proxy protocol without a session](#speak-the-proxy-protocol-without-a-session) |
| Parse a connector's stream of events and values | [Read a connector stream](#read-a-connector-stream) |
| Find the page for every other command and parameter | [More in the reference](#more-in-the-reference) |

## Start here

The chapter needs the `Community.Zabbix.Proxy` module, which imports `Community.Zabbix` itself, and a connection with the server's
trapper, as in [chapter 1](01-quickstart.md#1-connect). On the [lab server](../start/lab.md) the addresses are
`http://localhost:8080/` and `localhost:10051`, where the samples say `https://zabbix.example/` and `zabbix.example:10051`.

```powershell
Import-Module Community.Zabbix.Proxy
Connect-ZbxServer -Uri https://zabbix.example/ -ApiToken $token -Trapper zabbix.example:10051
$edgeGroup = New-ZbxHostGroup -Name 'Edge' -ErrorAction Stop
$edgeHosts = @()
$edgeProxies = @()
```

The walk-throughs put their hosts into the *Edge* group, which the setup creates. [Clean up](#clean-up) removes everything
again.

## Start a proxy

A proxy has two halves. On the server, a proxy object says that the proxy exists, in which mode it works, and which hosts it
monitors: that is configuration, and you create it with `New-ZbxProxy` and `New-ZbxHost -MonitoredBy Proxy`. On your machine, a
session of the `Community.Zabbix.Proxy` module is the proxy itself, kept under its `-Name`. The mode decides who connects:

| | Active proxy | Passive proxy |
| --- | --- | --- |
| Who connects | The session connects to the server's trapper, so it needs no open port. | The server connects to the session, which listens on a port. |
| The command | `Start-ZbxActiveProxy -ProxyName <the proxy object's name> -Server <trapper>` | `Start-ZbxPassiveProxy -AllowedServer <the server's addresses>` |
| Where values come from | `Write-ZbxProxyHistory`, and scriptblocks you register with `Register-ZbxProxyDataProvider`, asked before each upload, every second. | `Write-ZbxProxyHistory`, and scriptblocks you register with `Register-ZbxProxyDataProvider`. |
| The server's tasks | `Register-ZbxProxyTaskHandler` runs them, such as a remote command. | `Register-ZbxProxyTaskHandler` runs them. |

A session starts without the server, so you can try the commands before anything exists on it:

```powershell
Start-ZbxPassiveProxy -Name 'dmz-proxy' -AllowedServer '127.0.0.1' -Port 30160
Get-ZbxSession -Name 'dmz-proxy' | Format-List Name, Started
Stop-ZbxSession -Name 'dmz-proxy'
```

```text
Name    : dmz-proxy
Started : 12/21/2026 22:02:36 +00:00
```

- `Start-ZbxPassiveProxy` listens on `-Port`, which is 10051 unless you give it. On a machine where a Zabbix server already
  listens on 10051, as the lab's does, the start fails with `Address already in use`: give another port.
- `-Version` is the server's own version, and you rarely give it. No message of the protocol tells a passive proxy which version
  the server runs, and a server configures only a proxy of its own major and minor version, so the session announces the version
  of the server you are connected to (`Connect-ZbxServer`). Without a connection it announces the newest the module knows: give
  `-Version` then. With another version the session starts and listens, and the server polls it, but never sends it a
  configuration: after 30 seconds of that the session's log has a warning that names the version it announces (event 7036),
  and `Get-ZbxProxy` shows the proxy's `Compatibility` as `Unsupported`.
- Only the `-AllowedServer` addresses may push the configuration and pull the data. `-AllowedPeer` admits the agents and senders
  that report to the proxy.
- `Start-ZbxActiveProxy` announces the server's version by itself: it starts at the newest the module knows, and takes the server's from its first answer.
  It pulls the configuration every `-RefreshInterval` (10 s), which `Set-ZbxActiveProxy` changes from the next pull.
  It returns once the server has answered the first pull, waiting up to `-Timeout` (30 s). A refusal returns the session with a
  warning that carries the server's words, and the proxy keeps asking. With no answer by `-Timeout`, the proxy is stopped and the
  command fails with an OperationTimeout error. `-NoWait` returns as soon as the proxy runs.
- An active proxy session doesn't listen, so agents and senders can't report to it. It uploads only what its data providers return.
- A session lives in the PowerShell process that started it, as an agent session does.
  [Keep a session running](08-automation.md#keep-a-session-running) shows the script that a service or a container runs.

## Run an active proxy

An active proxy needs nothing from the network but a way to the server's trapper, so this walk-through runs anywhere the lab does.

1. Create the proxy object, a host it monitors, and an item on the host. A `Trapper` item takes whatever the proxy uploads for
   it.

   ```powershell
   $edgeProxies += New-ZbxProxy -Name 'proxy-01' -OperatingMode Active -ErrorAction Stop
   $edgeProxies[-1] | Format-Table Name, OperatingMode
   $edgeHosts += New-ZbxHost -Name 'edge-01' -Group $edgeGroup -MonitoredBy Proxy -Proxy 'proxy-01' -ErrorAction Stop
   $edgeHosts[-1] |
       New-ZbxItem -Name 'Requests' -Key 'app.requests' -Type Trapper -ValueType Unsigned | Format-Table Name, Key, Type
   ```

   ```text
   Name     OperatingMode
   ----     -------------
   proxy-01        Active

   Name     Key             Type
   ----     ---             ----
   Requests app.requests Trapper
   ```

2. Start the session. `-ProxyName` is the proxy object's name, and `-Name` is the session's.

   ```powershell
   Start-ZbxActiveProxy -Name uplink -ProxyName 'proxy-01' -Server zabbix.example:10051 -RefreshInterval 5s
   ```

   ```text
   WARNING: the server 'zabbix.example:10051' refused proxy 'proxy-01' its configuration, so it has none yet and asks again with
   backoff: the server closed the connection without answering; it does so when it does not know proxy 'proxy-01' (not created
   yet, or not yet in its configuration cache: CacheUpdateFrequency) or does not allow its address or encryption; its log says which
   ```

   Expect this warning right after you create the proxy: the server learns about a new proxy at its next configuration refresh,
   10 seconds later by default. Against a 7.0 server, a few more warnings follow while the session changes to the server's
   version. They stop by themselves.

3. Register a data provider. The session runs the scriptblock before each upload and hands it the configuration it holds. This
   one sends a random number for the item, once the configuration has it:

   ```powershell
   Register-ZbxProxyDataProvider -Session uplink -ScriptBlock {
       param($config)
       $item = $config.Items.Values | Where-Object Key -eq 'app.requests'
       if (-not $item) { return }
       New-ZbxProxyHistoryItem -ItemId $item.ItemId -Value (Get-Random -Maximum 100)
   }
   ```

4. Wait until the session holds the host, then read the value on the server.

   ```powershell
   while ((Get-ZbxSession -Name uplink).Configuration.HostsByName.Count -eq 0) { Start-Sleep -Seconds 5 }
   Get-ZbxSession -Name uplink | Format-List Name, ProxyName, Version, IsHeld, RefreshInterval
   Start-Sleep -Seconds 10
   Get-ZbxItem -Host 'edge-01' -Key 'app.requests' | Format-Table Key, LastValue
   Get-ZbxProxy -Name 'proxy-01' | Format-List Name, Version, Compatibility, State
   ```

   ```text
   Name            : uplink
   ProxyName       : proxy-01
   Version         : 7.0.32
   IsHeld          : False
   RefreshInterval : 00:00:05

   Key          LastValue
   ---          ---------
   app.requests 46

   Name          : proxy-01
   Version       : 7.0.32
   Compatibility : Current
   State         : Online
   ```

   `IsHeld` is true while the server tells the proxy to keep its values, as it does until the proxy's version suits it.

5. Stop the session. The proxy object and the host stay on the server until [Clean up](#clean-up).

   ```powershell
   Stop-ZbxSession -Name uplink
   ```

## Run a passive proxy

The server connects to a passive proxy, so the session must listen where the server can reach it, and admit the address the server
connects from. The lab's server runs in a container: it reaches a session on your machine at the gateway address of the lab's
Docker network, and connects from that network.
[Let the server reach your machine](../start/lab.md#let-the-server-reach-your-machine) has the command that prints both, and what to
use in a codespace or with Docker Desktop. Use your own two values where the steps say `172.18.0.1` and `172.18.0.0/16`.

1. Create the proxy object with the address and port the server connects to, and a host and an item as before.

   ```powershell
   $edgeProxies += New-ZbxProxy -Name 'proxy-02' -OperatingMode Passive -Address 172.18.0.1 -Port 30161 -ErrorAction Stop
   $edgeProxies[-1] | Format-Table Name, OperatingMode, Address, Port
   $edgeHosts += New-ZbxHost -Name 'edge-02' -Group $edgeGroup -MonitoredBy Proxy -Proxy 'proxy-02' -ErrorAction Stop
   $edgeHosts[-1] |
       New-ZbxItem -Name 'Requests' -Key 'app.requests' -Type Trapper -ValueType Unsigned | Out-Null
   ```

   ```text
   Name     OperatingMode Address    Port
   ----     ------------- -------    ----
   proxy-02       Passive 172.18.0.1 30161
   ```

2. Start the session on that port, for that server. It announces the version of the server you are connected to.

   ```powershell
   Start-ZbxPassiveProxy -Name dmz-proxy -AllowedServer 172.18.0.0/16 -Port 30161
   ```

3. Wait until the server has pushed a configuration that names the host. A value written before that is refused, because the
   session's store takes values only for items the server gave it:

   ```powershell
   while (-not (Get-ZbxSession -Name dmz-proxy).Configuration.HostsByName.ContainsKey('edge-02')) { Start-Sleep -Seconds 5 }
   Write-ZbxProxyHistory -Session dmz-proxy -HostName 'edge-02' -Key app.requests -Value 42
   Start-Sleep -Seconds 10
   Get-ZbxItem -Host 'edge-02' -Key 'app.requests' | Format-Table Key, LastValue
   Get-ZbxProxy -Name 'proxy-02' | Format-List Name, Version, Compatibility, State
   ```

   ```text
   Key          LastValue
   ---          ---------
   app.requests 42

   Name          : proxy-02
   Version       : 7.0.32
   Compatibility : Current
   State         : Online
   ```

   If the loop never ends, read the session's log, as the next section shows, and check `-Version`, the port and
   `-AllowedServer`.

4. Stop the session.

   ```powershell
   Stop-ZbxSession -Name dmz-proxy
   ```

## Keep queued values through an outage

```mermaid
flowchart LR
    src["Write-ZbxProxyHistory<br/>& data providers"] --> buf["-BufferMode<br/>Memory · Hybrid · Disk"]
    buf -->|"uploads when reachable"| srv["Zabbix server"]
    buf -.->|"-BufferPath survives restart<br/>(add -NoWait if server is away)"| buf
```

The values you queue with `Write-ZbxProxyHistory` wait in the session until the server has
taken them. By default they wait in memory, so a session that stops while the server is away loses them. `-BufferMode` chooses
otherwise, by the words of a Zabbix proxy's `ProxyBufferMode`:

```powershell
Start-ZbxActiveProxy -Name 'uplink' -ProxyName 'proxy-01' -Server 'zabbix.example' -BufferMode Hybrid -BufferPath '/var/lib/zabbix-proxy' -OfflineBuffer '12h'
```

| `-BufferMode` | Where values wait | What a killed process loses |
| --- | --- | --- |
| `Memory` | In memory | Everything waiting |
| `Hybrid` | In memory, and in files under `-BufferPath` once memory fills or a value has waited `-MemoryBufferAge`, and at the stop | What memory held |
| `Disk` | In files under `-BufferPath`, before they're sent | Nothing written |

The next session of the same proxy sends what is left. To start it while the server is still away, add `-NoWait`: without it the
command waits for the server's configuration, and stops the session when none comes. Such a session keeps what the files hold, but
it takes no new values until the server has answered once, because only the server's configuration says which items it has:
`Write-ZbxProxyHistory` fails with `has no enabled item`. So leave a running session running through an outage.

`-OfflineBuffer` says how long a value is kept, 1 hour unless you set it, and `-MemoryBufferSize` and `-MemoryBufferAge` say when a
hybrid buffer moves to disk. What a data provider writes isn't kept: the session asks the provider again at the next upload.

## What a data provider returns

- A data provider's first argument is the configuration the session holds: `$config.Items.Values` are the items the server gave the
  proxy, each with its `ItemId`, `Key`, `Delay` and `HostId`, and `$config.HostsByName` are its hosts.
- Everything it writes is uploaded: the values `New-ZbxProxyHistoryItem` builds, as step 3 above writes one, the entries of
  `New-ZbxProxyDiscoveryItem`, `New-ZbxProxyAutoregistrationItem`, `New-ZbxProxyAvailabilityItem` and `New-ZbxProxyTaskResult`,
  lists of them, or a whole page from `New-ZbxProxyData`. A provider that writes nothing sends nothing this time. Anything else
  it writes is dropped, with an error in the session's log (event 14305).
- It runs in the session's own runspace, as an agent's handler does ([chapter 6](06-agents.md#how-a-scriptblock-answers)): the
  modules are imported there, but your variables aren't. Hand it what it needs with `-ArgumentList`, which arrives after `$config`,
  or read your variable as `$using:name` ([chapter 6](06-agents.md#hand-a-handler-data)).
- Several providers may be registered, each under its own `-ProviderName`; one registered without a name is `Default`. Each is
  asked before every upload, and what they write is merged. Registering under a name again replaces that provider, and
  `Unregister-ZbxProxyDataProvider -ProviderName` removes one. The session's `DataProviders` lists the names.
- A provider decides itself when a value is due. The
  [PowerShellProxy](https://github.com/schroeder247/community-zabbix/tree/main/samples/PowerShellProxy) sample checks each item
  on the item's own interval.

## Read a proxy session's log

`Get-ZbxSessionLog` reads a session's log, and `Clear-ZbxSessionLog` empties it. Each takes sessions by `-Name`, with wildcards,
or from `Get-ZbxSession`. The log holds every level, down to each connection, so name the level you want:

```powershell
Get-ZbxSessionLog -Name dmz-proxy -Level Information -Tail 5 | Format-List Timestamp, Level, Message
```

```text
Timestamp : 12/21/2026 22:02:36 +00:00
Level     : Information
Message   : Listening on 0.0.0.0:30161, accepting Unencrypted, peers 172.18.0.0/16

Timestamp : 12/21/2026 22:02:45 +00:00
Level     : Information
Message   : Proxy dmz-proxy holds configuration revision 340 (full sync True): 1 host(s), 1 item(s)
```

- A line `holds configuration revision` is the server's configuration arriving. A passive session that listens but never logs
  one has the wrong `-Version`, which a warning in the log then says, or the server can't reach it.
- A log entry shows a server's own words as `[redacted]`. For an active proxy, the warning that `Start-ZbxActiveProxy` writes
  carries them, and `(Get-ZbxSession -Name uplink).Status.LastRefusal` holds the latest.

## Speak the proxy protocol without a session

`Receive-ZbxProxyConfig` and `Send-ZbxProxyData` speak the protocol once, with no session, as the active proxy `-ProxyName` names.
`New-ZbxProxyHistoryItem` builds a value, and `New-ZbxProxyData` a whole page of what a proxy reports. With *proxy-01* and *edge-01* from the walk-through:

```powershell
$item = Get-ZbxItem -Host 'edge-01' -Key 'app.requests'
$entry = New-ZbxProxyHistoryItem -ItemId $item.ItemId -Value 42
Send-ZbxProxyData -ProxyName 'proxy-01' -Server zabbix.example:10051 -History $entry |
    Format-List Response, Info, UploadDisabled
```

```text
Response       : success
Info           :
UploadDisabled : False
```

`Send-ZbxProxyData` announces the newest version the module knows. A server that refuses it for its version, as a 7.0 server
does with `current proxy version is not supported by server`, is asked for its own, and the page is sent again at that. With
`-Version` the command announces that version only.

## Proxy groups (Zabbix 7.0+)

Proxy groups pool multiple proxies behind one logical assignment, balancing hosts across them and failing over automatically
when a proxy goes offline:

```powershell
Get-ZbxProxyGroup -Include Proxies | Format-Table Name, FailoverDelay, MinOnline
```

## Read a connector stream

`Read-ZbxConnectorStream`, in the `Community.Zabbix.Proxy` module, parses a connector's newline-delimited JSON into item values and
events, piped or from a file. It isn't an HTTP listener: a web server of your own receives what the connector posts, and hands
the lines on.

```powershell
$lines = @(
    '{"host":{"host":"web-01","name":"web-01"},"groups":["Linux servers"],"itemid":44457,"name":"CPU utilization","clock":1767225600,"ns":0,"value":12.5,"type":0}'
    '{"clock":1767225660,"ns":0,"value":1,"eventid":1271,"name":"High CPU utilization on web-01","severity":4,"hosts":[{"host":"web-01","name":"web-01"}],"groups":["Linux servers"],"tags":[]}'
)
$lines | Read-ZbxConnectorStream `
    -ItemHandler { "ITEM $($_.Host.HostName): $($_.Name) = $($_.Value)" } `
    -EventHandler { "EVENT [$($_.Severity)] $($_.Name)" }
```

Use `-Path` or `-LiteralPath` to read one file or named pipe until the stream ends. To follow a growing
file, pipe lines from `Get-Content -Wait` as shown below. Press Ctrl+C to stop. A record without a
matching handler passes through unchanged.

```powershell
Get-Content connector.ndjson -Wait | Read-ZbxConnectorStream -ItemHandler { '{0} = {1}' -f $_.Name, $_.Value }
```

## More in the reference

The chapter doesn't show every command. Each has a page in the
[Community.Zabbix.Proxy reference](../reference/Community.Zabbix.Proxy/README.md), which lists the commands by task, with
examples that `Get-Help <command> -Examples` shows in the shell too. The module's concepts are also a help topic in the shell,
`Get-Help about_Community.Zabbix.Proxy`, and `Get-Help about_Community.Zabbix_Examples` says what the examples need before they
run:

| You want to | Command and parameter |
| --- | --- |
| Run the tasks the server gives a proxy, such as a remote command | [`Register-ZbxProxyTaskHandler`](../reference/Community.Zabbix.Proxy/Register-ZbxProxyTaskHandler.md) |
| Change how often an active proxy pulls its configuration | [`Set-ZbxActiveProxy -RefreshInterval`](../reference/Community.Zabbix.Proxy/Set-ZbxActiveProxy.md) |
| Wait longer for the server's first answer, or not at all | [`Start-ZbxActiveProxy -Timeout`, `-NoWait`](../reference/Community.Zabbix.Proxy/Start-ZbxActiveProxy.md) |
| Check or refuse a configuration before a passive proxy takes it | [`Register-ZbxPassiveProxyConfigHandler`](../reference/Community.Zabbix.Proxy/Register-ZbxPassiveProxyConfigHandler.md) |
| Supply a proxy's values from a scriptblock | [`Register-ZbxProxyDataProvider`](../reference/Community.Zabbix.Proxy/Register-ZbxProxyDataProvider.md) |
| Answer the server's statistics and queue requests to a passive proxy | [`Register-ZbxPassiveProxyStatsProvider`](../reference/Community.Zabbix.Proxy/Register-ZbxPassiveProxyStatsProvider.md) |
| Queue a series of values with their own clocks | [`Write-ZbxProxyHistory -Clock`, `-Ns`](../reference/Community.Zabbix.Proxy/Write-ZbxProxyHistory.md) |
| Listen on one address, or encrypt a proxy's connections | [`Start-ZbxPassiveProxy -Address`, `-TlsAccept`](../reference/Community.Zabbix.Proxy/Start-ZbxPassiveProxy.md), [`Start-ZbxActiveProxy -Tls`](../reference/Community.Zabbix.Proxy/Start-ZbxActiveProxy.md), [chapter 8](08-automation.md#encrypt-the-zabbix-protocol) |
| Report an item as not supported, or stamp a value in the past | [`New-ZbxProxyHistoryItem -NotSupported`, `-Clock`, `-Ns`, `-Id`](../reference/Community.Zabbix.Proxy/New-ZbxProxyHistoryItem.md) |
| Pull a configuration once, or only what changed since the one you hold | [`Receive-ZbxProxyConfig`, `-Held`](../reference/Community.Zabbix.Proxy/Receive-ZbxProxyConfig.md) |
| Tell the server that more values wait, and how old they are | [`Send-ZbxProxyData -More`, `-ProxyDelay`](../reference/Community.Zabbix.Proxy/Send-ZbxProxyData.md) |
| Build a page of proxy data: history, network discovery, autoregistration, availability, task results | [`New-ZbxProxyData`](../reference/Community.Zabbix.Proxy/New-ZbxProxyData.md), [`New-ZbxProxyDiscoveryItem`](../reference/Community.Zabbix.Proxy/New-ZbxProxyDiscoveryItem.md), [`New-ZbxProxyAutoregistrationItem`](../reference/Community.Zabbix.Proxy/New-ZbxProxyAutoregistrationItem.md), [`New-ZbxProxyAvailabilityItem`](../reference/Community.Zabbix.Proxy/New-ZbxProxyAvailabilityItem.md), [`New-ZbxProxyTaskResult`](../reference/Community.Zabbix.Proxy/New-ZbxProxyTaskResult.md) |
| Remove a provider or a handler from a running session | [`Unregister-ZbxProxyDataProvider`](../reference/Community.Zabbix.Proxy/Unregister-ZbxProxyDataProvider.md), [`Unregister-ZbxProxyTaskHandler`](../reference/Community.Zabbix.Proxy/Unregister-ZbxProxyTaskHandler.md), [`Unregister-ZbxPassiveProxyConfigHandler`](../reference/Community.Zabbix.Proxy/Unregister-ZbxPassiveProxyConfigHandler.md), [`Unregister-ZbxPassiveProxyStatsProvider`](../reference/Community.Zabbix.Proxy/Unregister-ZbxPassiveProxyStatsProvider.md) |
| Keep a script running while its sessions work | [`Wait-ZbxSession`](../reference/Community.Zabbix/Wait-ZbxSession.md) |
| Handle a connector's events, or read the stream from a file | [`Read-ZbxConnectorStream -EventHandler`, `-Path`](../reference/Community.Zabbix.Proxy/Read-ZbxConnectorStream.md) |
| List, stop, and read the log of a session | [`Get-ZbxSession`](../reference/Community.Zabbix/Get-ZbxSession.md), [`Stop-ZbxSession`](../reference/Community.Zabbix/Stop-ZbxSession.md), [`Get-ZbxSessionLog`](../reference/Community.Zabbix/Get-ZbxSessionLog.md), [`Clear-ZbxSessionLog`](../reference/Community.Zabbix/Clear-ZbxSessionLog.md) |

## Try it

**Exercise 7.1: Run a proxy from a script.** Follow the
[PowerShellProxy](https://github.com/schroeder247/community-zabbix/tree/main/samples/PowerShellProxy) sample. Its `-Setup` step
is configuration: it creates the proxy and what it monitors with `Community.Zabbix` commands. Its `-Server` step starts the
active proxy session that checks the web sites. The sample is a file of the repository, so run the solution from the root of a
clone of it.

<details>
<summary>Solution</summary>

Against the [lab](../start/lab.md), with the sample's own inventory of two sites, `https://example.com/` and the lab's
frontend:

```powershell
Import-Module Community.Zabbix, Community.Zabbix.Proxy
Connect-ZbxServer -Uri http://localhost:8080/ -ApiToken (Read-Host -AsSecureString 'API token')
./samples/PowerShellProxy/CustomProxy.ps1 -Setup
./samples/PowerShellProxy/CustomProxy.ps1 -Server localhost:10051
Start-Sleep -Seconds 120
Get-ZbxItem -Host sample-sites | Format-Table Key, LastValue
Stop-ZbxSession -Name sample_sites
```

```text
Key                        LastValue
---                        ---------
site.http.status[example]  200
site.http.status[frontend] 200
site.http.time[example]    0.214
site.http.time[frontend]   0.031
```

`-Setup` first writes a `created:` line for each object and their ids. After the server takes the new proxy into its
configuration and the session's first discovery, the host `sample-sites` has a status and the seconds to answer for each site.
A status of `0` is a site your machine didn't reach, as `example` is behind a firewall. The `-Server` step first writes the
warning that the server doesn't know the proxy yet, and against a 7.0 server a few more while the session changes to the server's
version, as in [Run an active proxy](#run-an-active-proxy). They stop within a minute.

`-Setup` creates only what the server doesn't have, so it can run again. The solution leaves the proxy `sample_sites`, the
host `sample-sites` and the group `SDK samples/Sites`. Remove them when you're done:

```powershell
./samples/PowerShellProxy/CustomProxy.ps1 -Cleanup
```

```text
deleted: host sample-sites
deleted: proxy sample_sites
deleted: host group SDK samples/Sites
```

</details>

## Clean up

```powershell
$edgeHosts | Remove-ZbxHost -Confirm:$false
$edgeProxies | Remove-ZbxProxy -Confirm:$false
Remove-ZbxHostGroup -Id $edgeGroup.GroupId -Confirm:$false
```

A proxy can be removed only after the hosts it monitors.

## Check yourself

- You can say when a remote site needs a proxy rather than agents that reach the server.
- You can say what must exist on the server before a proxy session gets a configuration, and which version a passive proxy announces.
- You can find, read the log of, and stop each session you started.

## Next

[8. Automation](08-automation.md): run scripts unattended, in parallel, encrypted and observed.
