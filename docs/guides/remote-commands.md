<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Run remote commands through a proxy

An operator picks *Restart device* on a host in the frontend. The command travels to your proxy at the remote site, which runs it
against the device and returns the answer to the operator's screen.

## Why do it this way

Zabbix's proxies can run remote commands too, as shell scripts with the proxy's rights. Turning that on
(`EnableRemoteCommands=1`) means that whoever can edit a script on the server can run anything at the site.

Your proxy decides what a command means. It gets a text and returns a text, and no shell is involved:

- Only the commands you wrote exist. Everything else is refused, with a reason the operator reads.
- The site needs no inbound port. The task arrives in the answer to the proxy's own upload.
- Zabbix keeps the audit log, the permissions and the confirmation dialog.

The same command can be an action's operation, so a trigger can run it. Start with the manual form.

## How it works

```mermaid
sequenceDiagram
    participant Operator
    participant Server as Zabbix server
    participant Proxy as Your proxy
    participant Device
    Operator->>Server: Restart device
    Proxy->>Server: upload, every second or so
    Server-->>Proxy: answer, with the task
    Proxy->>Device: RESTART
    Device-->>Proxy: OK
    Proxy->>Server: the task's result
    Server-->>Operator: The device is restarting.
```

The proxy opens every connection. The server hands it a task in the answer to an upload, and the handler you give `OnTask` turns the
task's text into an action and a result.

## Before you start

This guide uses the server objects, the stand-in devices and the environment variables of
[Feed your own checks into network discovery](network-discovery.md). Leave that guide's proxy stopped.

Create the script:

```csharp
using Community.Zabbix;

await using var zabbix = new ZabbixClient(Environment.GetEnvironmentVariable("ZABBIX_URL")!, Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

ZabbixHostGroupId groupId = (await zabbix.HostGroups.GetByNameAsync("Site 01 devices")).GroupId!.Value;
await zabbix.Scripts.CreateAsync("Restart device", ZabbixScriptScope.ManualHost, script =>
{
    script.Type = ZabbixScriptType.Script;
    script.ExecuteOn = ZabbixScriptExecuteOn.Proxy;
    script.Command = "device.restart";                 // a name the proxy knows, not a shell command
    script.GroupId = groupId;                          // offered on these hosts only
    script.HostAccess = ZabbixPermissionLevel.ReadWrite;
    script.Confirmation = "Restart {HOST.NAME}?";
});
```

The command is a name, `device.restart`. Zabbix expands macros in it before it's sent, so `device.restart {HOST.HOST}` would arrive
with the host's name in it. You rarely need that, because the task carries the host's id.

## Write the handler

The device's protocol, as in the first guide:

```csharp
using System.Net;
using System.Net.Sockets;

static class AcmeDevice
{
    public const int Port = 7100;

    /// <summary>Sends one command and reads the answer; null when the device doesn't answer within two seconds.</summary>
    public static async Task<string?> AskAsync(IPAddress address, string command, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            using var client = new TcpClient(address.AddressFamily);
            await client.ConnectAsync(address, Port, deadline.Token);
            await using var writer = new StreamWriter(client.GetStream());
            using var reader = new StreamReader(client.GetStream());
            await writer.WriteLineAsync(command.AsMemory(), deadline.Token);
            await writer.FlushAsync(deadline.Token);
            return await reader.ReadLineAsync(deadline.Token);
        }
        catch (Exception error) when (error is SocketException or IOException
            || (error is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return null;
        }
    }
}
```

The proxy, with an allowlist of one command:

```csharp
using System.Net;
using Community.Zabbix;

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, press) => { press.Cancel = true; stop.Cancel(); };

// Every command this proxy runs. Anything else is refused.
Dictionary<string, Func<IPAddress, CancellationToken, Task<string>>> commands = new(StringComparer.Ordinal)
{
    ["device.restart"] = async (address, ct) => await AcmeDevice.AskAsync(address, "RESTART", ct) == "OK"
        ? "The device is restarting."
        : throw new IOException("The device did not accept the restart."),
};

ZabbixActiveProxy? running = null;                                                        // the handler reads its configuration
await using ZabbixActiveProxy proxy = ZabbixActiveProxy.CreateBuilder("site-gateway")
    .WithServer(Environment.GetEnvironmentVariable("ZABBIX_SERVER")!)
    .OnTask(RunAsync)
    .Build();
running = proxy;
await proxy.StartAsync(stop.Token);
try { await Task.Delay(Timeout.Infinite, stop.Token); } catch (OperationCanceledException) { }

async ValueTask<ZabbixProxyTaskResult?> RunAsync(ZabbixProxyTask task, CancellationToken cancellationToken)
{
    if (task.Type != ZabbixProxyTaskType.RemoteCommand) return null;                      // check-now has no result
    Console.WriteLine($"{DateTime.Now:T} asked for '{task.Command}' on host {task.HostId}");

    if (task.Command is null || !commands.TryGetValue(task.Command.Trim(), out var command))
        return ZabbixProxyTaskResult.Failed(task, "This proxy does not run that command.");
    if (task.HostId is not { } hostId
        || !running!.Configuration.Hosts.TryGetValue(hostId, out var host)
        || host.Interfaces is not [var first, ..] || !IPAddress.TryParse(first.Address, out IPAddress? address))
        return ZabbixProxyTaskResult.Failed(task, "The host has no address.");

    try
    {
        return ZabbixProxyTaskResult.Completed(task, await command(address, cancellationToken));
    }
    catch (IOException error)
    {
        return ZabbixProxyTaskResult.Failed(task, error.Message);                         // the operator reads this in the frontend
    }
}
```

- **The host's address comes from the proxy's configuration**, which the server sends, so this program needs no API token either.
- **Return `null` for a task that has no result**, such as check-now. For a remote command always return a result: without one, the
  operator waits until the server gives up.
- **`ExecuteOn` isn't a permission.** A script set to run on the agent reaches the handler too, because the proxy speaks for the host.
  Decide by the command alone.
- **Tasks run one at a time.** A command that takes minutes should start the work, answer at once, and report the end as a value.
- **A handler that throws is reported as failed**, and logged (event 7018). Catch what you expect, so the operator reads your words.

## See it work

In *Monitoring > Hosts*, select `reactor-01` and then *Restart device*. Within about two seconds the frontend shows *The device is
restarting.* Stop the stand-in devices and try again, and it shows *The device did not accept the restart.*

From code, the same call and its answer:

```csharp
using Community.Zabbix.Requests;   // names the request

ZabbixScript restart = (await zabbix.Scripts.ListAsync(q => q.Filter.Name = ["Restart device"])).Single();
ZabbixScriptExecuteResult result = await zabbix.Scripts.ExecuteAsync(new ZabbixScriptExecuteRequest(restart.ScriptId!.Value)
{
    HostId = (await zabbix.Hosts.GetByNameAsync("reactor-01")).HostId,
});
Console.WriteLine(result.Value);                        // The device is restarting.
```

A command the proxy refuses throws `ZabbixApiException`, with the proxy's reason in its message.

### What was tested

The live tests run a command on an SDK active agent, from a server's action to its recorded result, on Zabbix 7.0, 7.4 and 8.0.
No live test sends one through a proxy. The proxy's side is tested against a stand-in for the server.

## Before production

- **Match commands exactly.** If one takes an argument, parse it against a strict pattern. Never pass the text to a shell.
- **Encrypt the uplink** ([TLS and PSK](../sdk/14-tls-and-psk.md)), because it now carries orders and not only values.
- **Make commands safe to repeat.** An operator who sees a timeout presses the button again.
- **Log who and what.** The task names the host and, for an action, the alert. The user is in Zabbix's audit log.

## Clean up

```csharp
foreach (ZabbixScript script in await zabbix.Scripts.ListAsync(q => q.Filter.Name = ["Restart device"]))
    await zabbix.Scripts.DeleteAsync(script.ScriptId!.Value);
```

Then follow [the first guide's clean-up](network-discovery.md#clean-up).

Next: [Let agents register themselves](self-registering-agents.md).
