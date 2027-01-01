<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# BlazorConsole

A web page that manages the SDK's own agents and proxies. The application runs them in its process, as many as you add, of all five
kinds. On the page you set one up, start it, stop it, change it while the others run, read an item from it, and see what it reads,
holds and delivers. It starts at each kind's `CreateBuilder`, and changes nothing on the Zabbix server.

| Page | What it does | Where to look |
| --- | --- | --- |
| Agents and proxies | Lists all of them with their state and counts, and starts or stops each | `Management/ComponentState.cs` |
| One agent or proxy | Follows its values to the server, reads an item on request or lists a proxy's hosts and items, and shows its newest values and its log | `Components/Pages/Detail.razor` |
| Settings | Checks new settings, restarts the one they belong to, and saves them | `Management/ManagedComponent.cs` |
| Add an agent or proxy | Asks for what the kind needs, and starts it | `Management/ComponentFactory.cs` |

The items its agents answer, beside Zabbix's own, are in `Management/AppItems.cs`. Add yours there.

It manages the agents and proxies of its own process. Zabbix's own agents and proxies, and SDK agents in other processes, have no
protocol by which a page could start or change them.

## Prerequisites

- A clone of this repository and the .NET 11 SDK, which builds it. The sample targets .NET 10 and runs on .NET 11 where that is
  the runtime installed ([Run a sample](../README.md#run-a-sample)). Run the commands from the repository root.
- The [lab server](../../docs/start/lab.md), with [LabSetup](../LabSetup/README.md)'s objects. The address lets the server poll the
  passive agent, and is your Docker network's gateway
  ([Let the server reach your machine](../../docs/start/lab.md#let-the-server-reach-your-machine)):

  ```bash
  dotnet run --project samples/LabSetup -- --address 172.18.0.1
  ```

- No other program running as `sample-web-01`, `sample-passive-01` or `sample_site`, and ports 5011, 10050 and 10052 free.

## Run it

```bash
dotnet run --project samples/BlazorConsole
```

Open `http://localhost:5011`. In another terminal, send the proxy a value, as an agent at its site would:

```bash
zabbix_sender -z 127.0.0.1 -p 10052 -s sample-branch-01 -k app.requests -o 42
```

Without `zabbix_sender`, open `sample_site` on the page and use *Send a test value*.

`dotnet run` starts the application in the Development environment, where `appsettings.Development.json` has an active agent, a passive
agent and an active proxy. What you save on the page wins over it. Ctrl+C stops them all, and a proxy first sends what it holds, for
up to 5 seconds.

## Expected output

The page lists two agents and a proxy. Within a few seconds each has a green mark: the proxy says "Running, and configured by the
server."

Then try these:

- **Read an item.** Open `sample-web-01`, enter `app.disk.free[/]` and choose *Read now*. The answer is the one the server would get.
- **Add an agent.** Add a push agent named `sample-push-01` with the server `localhost:10051`. Its *values delivered* starts to count.
- **Make a mistake.** In the settings of `sample_site`, enter `10.0.0.0/99` as who may connect. The page shows what's wrong, and the
  proxy that runs isn't touched:

  ```text
  "10.0.0.0/99" isn't a DNS name: pass an IPAddress or an IPNetwork for an address. (Parameter 'hostName')
  ```

- **Use a name the server doesn't know.** The proxy starts, and its state shows the server's refusal.

## On the server

*Monitoring > Latest data* has the values of `sample-web-01`, `sample-passive-01` and `sample-branch-01`. *Administration > Proxies* shows
`sample_site` with *Last seen (age)* of a few seconds.

## Before production

- **The page has no sign-in, so it listens on this machine alone.** `Urls` in `appsettings.json` is a loopback address, and
  `AllowedHosts` refuses requests that name another host. To reach it from elsewhere, use an SSH tunnel, or add a sign-in and HTTPS
  first: whoever opens the page can open ports and read items on this machine.
- **Encrypt the connections.** Set `Psk__<name>` in the environment to an agent's or proxy's pre-shared key in hexadecimal, such as
  `Psk__sample_site`. The PSK identity is its name. The page neither shows nor saves the key.
- **The values are in memory.** What the server hasn't taken is lost when the process ends.
  [9. Stores](../../docs/sdk/09-stores.md) has a store on disk.

## Clean up

Stop the application, and delete the settings file if you saved any. Each *Settings* page names it: `blazor-console.json` in the folder
`community-zabbix-samples` of your user's local application data. `dotnet run --project samples/LabSetup -- --cleanup` deletes the
objects on the server.

## Read next

[Manage agents and proxies on a web page](../../docs/guides/web-ui.md) explains the design, [7. Agents](../../docs/sdk/07-agents.md) the
agents, and [11. Proxies](../../docs/sdk/11-proxies.md) the proxies. The [samples](../README.md) list the others.

Provided "as is", without warranty of any kind: use at your own risk.
