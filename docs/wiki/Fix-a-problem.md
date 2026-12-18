<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Fix a problem

Open the line that matches what you see. [Troubleshooting](../reference/troubleshooting.md) has every error, and how to turn
on logging.

## Sending values

<details>
<summary><b>The send works, but <code>Failed</code> is above 0</b></summary>

Check these in order:

1. You created the item moments ago. The server loads it at its next configuration refresh. Send again.
2. The host name or the key doesn't match. Use the host's technical name, not its visible name.
3. The item doesn't accept your address. Set its allowed hosts. On 8.0 the default is localhost only.
4. The value doesn't fit the item's type, such as text for a numeric item.

</details>

<details>
<summary><b>The connection is refused, or times out</b></summary>

Check the address, port 10051 for a server or proxy, and any firewall. The trapper is the Zabbix server, not the web frontend.

</details>

## Connecting to the API

<details>
<summary><b>The credential isn't accepted</b></summary>

- Check that the token is enabled and hasn't expired.
- If the user's group requires multi-factor authentication, use an API token. The API can't complete a second factor.

</details>

<details>
<summary><b>The credential isn't sent over <code>http</code></b></summary>

The SDK sends a credential over plain `http` only to this machine. Use `https`.

</details>

<details>
<summary><b>The reply isn't JSON-RPC</b></summary>

The address points at another page. Pass the frontend's address, such as `https://zabbix.example/`.

</details>

<details>
<summary><b>"No permissions to referred object or it does not exist"</b></summary>

Zabbix gives one message for both. Check the id first, then the user's role and host group permissions.

</details>

## Agents

<details>
<summary><b>An active agent's checks never run</b></summary>

The host must exist under the name you gave the agent, with items of type *Zabbix agent (active)*.

</details>

<details>
<summary><b>The agent closes the connection without a reply</b></summary>

It doesn't allow your address. Add it to the agent's `Server` setting, or to `-AllowedPeer` for a PowerShell session.

</details>

## PowerShell

<details>
<summary><b><code>Import-Module</code> fails with <code>FileLoadException</code></b></summary>

Another module loaded an older copy of a shared library first. Start a new session, and import `Community.Zabbix` before the
other module.

</details>

<details>
<summary><b>A parallel loop says there's no connection</b></summary>

Each runspace starts unconnected. Connect with `-PassThru`, and pass the connection in with `-Connection $using:zbx`.

</details>

**Still stuck?** [Get help](Get-help-and-contribute.md).
