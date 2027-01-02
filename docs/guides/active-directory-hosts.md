<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Keep hosts in step with Active Directory

Every Windows machine that joins a domain gets a computer account, and loses it when it's retired. This guide turns those accounts
into Zabbix hosts with a Windows service: a new server is monitored a minute after it joins, a renamed one keeps its history, and a
retired one stops raising problems.

The whole program is the
[WindowsHostDiscovery sample](https://github.com/schroeder247/community-zabbix/tree/main/samples/WindowsHostDiscovery). This page
explains the decisions in it, and its README says how to run and install it. You can try it without a domain or Windows.

## Why do it this way

| You could | What it misses |
| --- | --- |
| Scan the network with [network discovery](network-discovery.md) | A machine that's off or behind a firewall, and the difference between retired and rebooting |
| Let [agents register themselves](self-registering-agents.md) | A machine where nobody installed the agent, and a rename, which makes a second host |
| Run a script that lists the computers every night | A day's delay, and a directory read in full each time |

Active Directory is a system of record: it says which machines should exist, not which answered just now. So the service calls the
API and decides about hosts itself, and doesn't report discovery data for actions to interpret.

Use something else when most of your machines aren't in a domain, or when a CMDB overrules the directory. The structure stays the
same then: only the class that reads the computers changes.

## What Windows does for you

| Windows feature | What the service uses it for |
| --- | --- |
| DirSync, a control of Active Directory's LDAP | Asking only for what changed since the last time, down to the attribute |
| Kerberos through the service's own account | Reading the directory with no password to store, over an encrypted connection |
| The service control manager | Starting with the machine, and starting again after a crash |
| A virtual account, `NT SERVICE\WindowsHostDiscovery` | An identity with no password and few rights, which is the computer's account on the network |
| Data protection (DPAPI) | Keeping the API token unreadable away from the machine |
| The event log | A record of every change, where Windows administrators and Zabbix's `eventlog` item look |

## How it works

```mermaid
flowchart LR
    directory["Domain controller"] -- "what changed, every minute<br/>everything, every hour" --> service["Windows service"]
    zabbix["Zabbix API"] -- "hosts with the tag ad.guid" --> service
    service --> plan["Plan: create, update, disable"]
    plan -- "host.create, host.update" --> zabbix
```

The service remembers the computers, reads the hosts it manages, and compares the two. The next sections take one arrow each:
what it asks the directory, how it knows its hosts, what it may change, and how it decides.

## Ask the directory only for what changed

The first DirSync search returns every computer and a cookie. A search with that cookie returns what changed since then. This program
prints both kinds. Run it on a machine in a domain, signed in as any user of the domain:

```bash
dotnet add package System.DirectoryServices.Protocols
```

```csharp
using System.DirectoryServices.Protocols;

// the machine's own domain
using var directory = new LdapConnection(
    new LdapDirectoryIdentifier((string?)null),
    null,
    AuthType.Negotiate);
directory.SessionOptions.ProtocolVersion = 3;
directory.SessionOptions.Signing = true;
directory.SessionOptions.Sealing = true;

var root = (SearchResponse)directory.SendRequest(
    new SearchRequest("", "(objectClass=*)", SearchScope.Base, "defaultNamingContext"));
string domain = (string)root.Entries[0].Attributes["defaultNamingContext"][0];

byte[]? cookie = null;
while (true)
{
    var request = new SearchRequest(
        domain,
        "(objectClass=computer)",
        SearchScope.Subtree,
        "name",
        "dNSHostName",
        "operatingSystem",
        "userAccountControl",
        "isDeleted");
    request.Controls.Add(
        new DirSyncRequestControl(cookie, DirectorySynchronizationOptions.ObjectSecurity));
    var response = (SearchResponse)directory.SendRequest(request);
    foreach (SearchResultEntry entry in response.Entries)
        Console.WriteLine(
            $"{entry.DistinguishedName}: {string.Join(", ", entry.Attributes.AttributeNames.Cast<string>())}");

    DirSyncResponseControl page = response.Controls.OfType<DirSyncResponseControl>().Single();
    cookie = page.Cookie;
    if (!page.MoreData)
        await Task.Delay(TimeSpan.FromMinutes(1));
}
```

- **`ObjectSecurity` is what makes it safe.** With it, any domain account may search, and sees what it may read. Without it, the
  account needs the right to replicate directory changes, which attackers use to copy password hashes. Don't give a service that right.
- **An entry holds only what changed.** Remember the rest yourself. An attribute with no value was cleared.
- **Ask for `name` even if you don't need it.** A move to another unit shows up only as a change of `name`.
- **An ordinary account isn't told about deletions,** because it may not see deleted objects. The service therefore reads every
  computer again each hour, and whatever is gone was deleted.
- **A domain controller may refuse the cookie** of another one. Start again without a cookie.

## Tie each host to its computer

A computer's name changes. Its `objectGUID` doesn't. The service writes it to the host as the tag `ad.guid`, and from then on finds
the host by that tag alone:

```csharp
using Community.Zabbix;

await using var zabbix = new ZabbixClient(
    Environment.GetEnvironmentVariable("ZABBIX_URL")!,
    Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

IReadOnlyList<ZabbixHost> managed = await zabbix.Hosts
    .Where(h => h.Tags["ad.guid"].Exists())
    .Include(h => h.Tags)
    .Include(h => h.HostGroups)
    .Include(h => h.Interfaces)
    .ToListAsync();
Console.WriteLine($"{managed.Count} hosts come from the directory");
```

The tag also draws the line around what the service may touch. A host without it belongs to someone else, even if its name matches a
computer. To hand the service a host you made by hand, give the host the tag.

## Decide what the service owns

A host has two owners: the directory and your operators. The service changes only what the directory knows.

| Part of the host | Who decides |
| --- | --- |
| Name, and the DNS name of the main agent interface | The directory |
| Groups below *Active Directory*, one for each organizational unit | The directory |
| The tags `ad.guid`, `ad.os` and `ad.disabled` | The directory |
| Templates | The configuration when the host is created, then the operators |
| Other groups, tags and interfaces, and the macros | The operators |

`host.update` replaces a whole list, so an update that sends one tag deletes the others. Send back what others put there:

```csharp
ZabbixHost host = managed[0];
await zabbix.Hosts.UpdateAsync(
    new Community.Zabbix.Requests.ZabbixHostUpdateRequest(host.HostId!.Value)
    {
        Tags =
        [
            .. host.Tags!
                .Where(tag => tag.Tag != "ad.os")
                .Select(tag => new Community.Zabbix.Requests.ZabbixTagRequest(
                    tag.Tag!,
                    tag.Value ?? "")),
            ("ad.os", "Windows Server 2025")
        ],
    });
```

## Plan first, then act

The service compares all the computers with all the managed hosts and gets a plan. Only then does it write. That pays off three times:

- The rules are one function without a network, so the tests cover each of them.
- A dry run logs the plan and stops. It's how the service starts out.
- The plan can be judged as a whole before anything happens.

| The directory says | The host is |
| --- | --- |
| A new account, enabled, with a DNS name | Created. An account prepared before the machine joins has no DNS name yet and waits. |
| Another name or unit | Renamed or regrouped, with its history |
| The account was disabled | Disabled, and tagged `ad.disabled` with the reason |
| The account was enabled | Enabled, but only if it has that tag. A host an operator disabled stays disabled. |
| The account is gone | Disabled, never deleted, because deleting a host deletes its history |
| A new account under the name of one that's gone | Kept, and tied to the new account. That's a machine that was installed again. |

**When too many are gone, nothing is disabled.** A lost permission or a mistyped unit looks just like a hundred deleted machines. Above
`MaxMissing` hosts, the service disables none of them and logs an error for a person to read.

## Outlive a failure

- A pass that fails, because the directory or Zabbix is away, is logged, and the next poll repeats it even if nothing else changed.
- Hosts are sent up to 200 a call, with the failure policy `Bisect`. One host Zabbix refuses is logged with the reason, and the others
  are created ([Split a call over many objects into batches](../sdk/04-api-at-scale.md#split-a-call-over-many-objects-into-batches)).
- Nothing is stored between runs. After a restart, the first pass reads everything and finds the hosts it already made.

## See it work

You need no domain: in Development, the sample reads its computers from `computers.json`. From a clone of the repository, with the
[lab server](../start/lab.md) running:

```bash
export Zabbix__Client__ApiToken="$ZABBIX_API_TOKEN"
dotnet run --project samples/WindowsHostDiscovery
```

```text
info: WindowsHostDiscovery.DiscoveryService[120]
      Read 3 computer(s)
info: WindowsHostDiscovery.HostSync[100]
      Created SAMPLE-WEB-01
info: WindowsHostDiscovery.HostSync[100]
      Created SAMPLE-SQL-01
```

The third computer is in a unit the configuration doesn't name. Rename a computer in the file or set its `isEnabled` to `false`, and
the host follows within two seconds of saving.

## Before production

- **Give the token's user only what it needs.** Creating host groups takes a Super admin. If the units' groups exist already, an
  Admin with write access to them and read access to the templates is enough.
- **Start with `DryRun`,** and read the event log before you turn it off.
- **Name the units** in `OrganizationalUnits`. Without them, every workstation becomes a host.
- **Watch the service itself.** Zabbix's agent on that machine can check it with `service.info[WindowsHostDiscovery]`, and read its
  errors with `eventlog[Application,,"Error","^WindowsHostDiscovery$"]`.

## What was tested

The directory side ran against a Samba 4.19 domain controller with an ordinary domain account, and the Zabbix side against Zabbix
7.0.33.

On Windows Server, the script installed and removed the service, and the service kept its token, wrote to the event log and came
back after a crash. There it read Microsoft's own directory server, AD LDS, and picked up new, changed, moved, renamed and deleted
computers. It ran as a local user for that, with a stand-in for Zabbix, because a virtual account has no identity on the network
until its machine joins a domain.

It hasn't run on a member of a Microsoft Active Directory domain. Do the dry run there before you trust it.

## Clean up

Stop the program, and delete what the trial made on the lab:

```bash
dotnet run --project samples/WindowsHostDiscovery -- --cleanup
```

> [!CAUTION]
> `--cleanup` deletes every host with the tag `ad.guid`, and its history. On a production server, that's every host the service manages.

To remove the installed service, its event source and its token, and keep the hosts, run `.\Install-Service.ps1 -Uninstall` in its
folder.

Related: [The API client](../sdk/02-api-client.md) · [The API at scale](../sdk/04-api-at-scale.md) ·
the samples [WindowsServices](https://github.com/schroeder247/community-zabbix/blob/main/samples/WindowsServices/README.md) and
[LdapDirectory](https://github.com/schroeder247/community-zabbix/blob/main/samples/LdapDirectory/README.md), which answer an agent's keys from the same Windows sources
