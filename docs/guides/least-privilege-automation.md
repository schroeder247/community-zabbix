<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Run automation with least-privilege roles, tag filters, and expiring tokens

Replace shared Super Admin credentials with a scoped user role, a tag-filtered user group, and an expiring API token so
scripts and CI pipelines can access only the methods, hosts, and events they need.

- **Target versions:** Zabbix `7.0.33`, `7.4.17`, and `8.0.1`
- **Prerequisite chapters:** [2. The API client](../sdk/02-api-client.md), [14. TLS and PSK](../sdk/14-tls-and-psk.md) (or PowerShell [4. Administration tasks](../powershell/04-admin-tasks.md) and [8. Automation](../powershell/08-automation.md))

## Why (and when not to do it)

Sharing an administrator account across scripts makes token leaks catastrophic and blurs audit logs. Zabbix's RBAC lets you
allow-list exact API methods on a **role**, restrict host and event visibility via **user group rights and tag filters**, and
set an expiration on each **API token**.

- **Don't restrict too tightly before testing:** Check every API call a script or module makes (including helper reads like `hostgroup.get` or `item.get`) or it will fail with `ZabbixApiErrorKind.Permission`.
- **Don't embed secrets in scripts or exported YAML:** Use secret user macros or an external vault (HashiCorp Vault or CyberArk) for credentials monitored items need.

## How it works

```mermaid
flowchart LR
    role["User role<br/>API allow-list (ApiMode = Allow)"] --> user["Automation user"]
    group["User group<br/>Host group rights + Tag filter"] --> user
    user --> token["Expiring API token<br/>(Authorization: Bearer)"]
    token --> api["Zabbix API<br/>(least privilege + audit trail)"]
```

## Create a scoped role, user group, and expiring token in C#

```csharp
using Community.Zabbix;
using Community.Zabbix.Requests;

await using var zabbix = new ZabbixClient(
    "https://zabbix.example/",
    Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

// 1. Allow-list only the API methods a read-only triage script needs.
ZabbixRoleId roleId = await zabbix.Roles.CreateAsync(
    "Read-only API triage",
    ZabbixRoleType.User,
    role => role.Rules = new ZabbixRoleRuleRequest
    {
        ApiAccess = true,
        ApiMode = ZabbixRoleRuleApiMode.Allow,
        Api = ["host.get", "item.get", "problem.get", "event.get"],
    });

// 2. Scope host access and event visibility by tag filter.
ZabbixHostGroup group = await zabbix.HostGroups.GetByNameAsync("Linux servers");
ZabbixHostGroupId groupId = group.GroupId!.Value;
ZabbixUserGroupId userGroupId = await zabbix.UserGroups.CreateAsync(
    "Triage automation",
    ug =>
    {
        ug.HostGroupRights = [new(groupId, ZabbixPermissionLevel.Read)];
        ug.TagFilters = [new(groupId) { Tag = "team", Value = "platform" }];
    });

// 3. Assign the dedicated account to this role and group before running this part.
ZabbixUser owner = await zabbix.Users.GetByNameAsync("triage-bot");
ZabbixTokenId tokenId = await zabbix.Tokens.CreateAsync(
    "triage-ci-token",
    t =>
    {
        t.UserId = owner.UserId
            ?? throw new InvalidOperationException("Missing automation user ID.");
        t.ExpiresAt = DateTimeOffset.UtcNow.AddDays(90);
    });
ZabbixGeneratedToken generated = await zabbix.Tokens.GenerateAsync(tokenId);
Console.WriteLine($"Role={roleId} UserGroup={userGroupId} Token={generated.TokenId}");
```

> [!NOTE]
> Replace `triage-bot` with the account that will run the automation. Omitting `UserId` assigns the token to
> the caller. Store `generated.Token` directly in your secret manager. The server returns it only once.

## Do the same in PowerShell

```powershell
$rules = New-ZbxRoleRule -ApiAccess -ApiMode Allow -Api 'host.get', 'item.get', 'problem.get', 'event.get'
New-ZbxRole -Name 'Read-only API triage' -Type User -Rules $rules

$group = Get-ZbxHostGroup -Name 'Linux servers'
$right = New-ZbxUserGroupRight -Id $group.GroupId -Permission Read
$tagFilter = New-ZbxUserGroupTagFilter -GroupId $group.GroupId -Tag 'team' -Value 'platform'
New-ZbxUserGroup -Name 'Triage automation' -HostGroupRight $right -TagFilter $tagFilter

# First assign the dedicated user to the new role and group. Substitute its actual username.
$token = New-ZbxToken -User 'triage-bot' -Name 'triage-ci-token' -ExpiresAt (Get-Date).AddDays(90) -Generate
# Store $token.Secret directly in your secret manager.
```

## Secret macros, vaults, and MFA

- **Secret user macros:** Store credentials needed by items or webhooks as secret macros (write-only via the API; never echoed back on `.get` or configuration exports).
- **External vaults (HashiCorp Vault / CyberArk):** Use vault-secret macro references so Zabbix servers and proxies resolve secrets directly from your vault at runtime.
- **MFA (TOTP / Duo):** Manage multi-factor providers through the API's MFA methods for interactive user logins; API tokens remain the standard credential for headless automation.

## Before production

- **Set an expiry** with `ExpiresAt` and rotate tokens on a fixed schedule (e.g., 30–90 days). To explicitly clear an expiry on an existing token, pass `ZabbixOptional<DateTimeOffset>.Null` (see [the optional value contract](https://github.com/schroeder247/community-zabbix/blob/main/src/Zabbix.Api/ZabbixOptional.cs)).
- **Mind `role_rule.value_str` limits:** Values longer than 255 characters require Zabbix 8.0 (up to 2048 characters).
- **Check audit logs:** Review `auditlog` entries tied to the dedicated automation user to verify no unexpected methods are called.
- **Use HTTPS + `Authorization: Bearer`:** Community Zabbix always sends tokens in the header and strips URL user info automatically.

## Clean up

Remove the `triage-ci-token` token, the `Triage automation` user group, and the `Read-only API triage` role.
