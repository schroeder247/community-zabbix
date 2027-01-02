<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Cut alert noise with event correlation, actions, and webhooks

Combine global event correlation rules with scoped actions and tested webhook media types so Zabbix suppresses duplicate
symptom alerts and routes only actionable incidents to ticketing or chat tools.

- **Tested against:** Zabbix `8.0.1`
- **Prerequisite chapters:** [2. The API client](../sdk/02-api-client.md) (or PowerShell [4. Administration tasks](../powershell/04-admin-tasks.md))

## Why (and when not to do it)

When a core switch, database, or deployment fails, dozens of downstream triggers can fire at once. Choose the right noise-control
mechanism before writing a rule:

| Tool | Best for | Dynamic / tag-based? |
| --- | --- | :---: |
| **Maintenance windows** | Planned patching, deploys, and migrations | Yes (host, group, or tag) |
| **Trigger dependencies** | Known static parent/child topology (e.g., host down → service down) | No (explicit trigger links) |
| **Global event correlation** | Auto-closing related old/new problems sharing tags across hosts or triggers | **Yes** |

- **Don't create broad catch-all correlation rules:** An overly loose tag pair can silently close unrelated production problems. Test rules in a lab first.

## How it works

```mermaid
flowchart LR
    old["Open symptom problem<br/>tag: scope=checkout"] --> corr["Global correlation rule<br/>(Old & new share scope)"]
    new["New root-cause event<br/>tag: scope=checkout"] --> corr
    corr --> close["Close older problem"]
    new --> action["Scoped action<br/>(escalation steps)"]
    action --> hook["Webhook media type<br/>(Jira / ServiceNow / Slack)"]
```

## Create a correlation rule and inspect actions in C#

```csharp
using Community.Zabbix;
using Community.Zabbix.Requests;

await using var zabbix = new ZabbixClient(
    "https://zabbix.example/",
    Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

// 1. Close older open problems whenever a new event carries the same 'scope' tag value.
var filter = new ZabbixCorrelationFilterRequest(
    ZabbixConditionEvaluationType.And,
    [
        new ZabbixCorrelationFilterConditionRequest(ZabbixCorrelationConditionType.EventTagPair)
        {
            OldTag = "scope",
            NewTag = "scope",
        },
    ]);

ZabbixCorrelationId correlationId = await zabbix.Correlations.CreateAsync(
    "Close superseded scope alerts",
    filter,
    [new ZabbixCorrelationOperationRequest(ZabbixCorrelationOperationType.Old)],
    rule => rule.Description = "Closes older open problems sharing the same scope tag.");

// 2. Inspect configured actions and webhook media types.
IReadOnlyList<ZabbixAction> actions = await zabbix.Actions.ListAsync();
IReadOnlyList<ZabbixMediaType> webhooks = await zabbix.MediaTypes
    .Where(m => m.Type == ZabbixMediaTypeKind.Webhook)
    .ToListAsync();
Console.WriteLine($"Correlation={correlationId} Actions={actions.Count} Webhooks={webhooks.Count}");
```

## Do the same in PowerShell

```powershell
$condition = New-ZbxCorrelationCondition -Type EventTagPair -OldTag 'scope' -NewTag 'scope'
$filter = New-ZbxCorrelationFilter And -Condition $condition
$operation = New-ZbxCorrelationOperation Old

New-ZbxCorrelation -Name 'Close superseded scope alerts' -Filter $filter -Operation $operation -Description 'Closes older open problems sharing the same scope tag.'
Get-ZbxAction
Get-ZbxMediaType | Where-Object Type -eq Webhook
```

## Send alerts with an escalation step

An action decides who hears about a problem, and when. This one tells the operators at once and the on-call leads 15 minutes
later, if the problem is still open. It takes problems of severity High or worse that carry the tag `scope=checkout`. The user
groups `Operators` and `On-call leads` must exist. Their members need a media and read permission on the host, or Zabbix sends
them nothing.

```csharp
ZabbixUserGroup operators = await zabbix.UserGroups.Where(g => g.Name == "Operators").SingleAsync();
ZabbixUserGroup leads = await zabbix.UserGroups.Where(g => g.Name == "On-call leads").SingleAsync();

ZabbixActionId actionId = await zabbix.Actions.CreateAsync(
    "Escalate checkout problems",
    ZabbixEventSource.Triggers,
    action =>
    {
        action.EscalationPeriod = TimeSpan.FromMinutes(15); // how long each step lasts
        action.Filter = new(ZabbixConditionEvaluationType.And)
        {
            Conditions =
            [
                // 4 is High
                new(ZabbixActionConditionType.TriggerSeverity)
                {
                    Operator = ZabbixConditionOperator.MoreEqual,
                    Value = "4"
                },
                // the tag's name, then its value
                new(ZabbixActionConditionType.EventTagValue)
                {
                    Value2 = "scope",
                    Value = "checkout"
                },
            ],
        };
        action.Operations =
        [
            new(ZabbixOperationType.Message)
            {
                EscalationStepFrom = 1,
                EscalationStepTo = 1,
                OperationMessageGroup = [new(operators)],
                OperationMessage = new() { DefaultMessage = true },
            },
            new(ZabbixOperationType.Message)
            {
                EscalationStepFrom = 2, // starts after one escalation period
                EscalationStepTo = 2,
                OperationMessageGroup = [new(leads)],
                OperationMessage = new() { DefaultMessage = true },
            },
        ];
        action.RecoveryOperations =
        [
            new(ZabbixOperationType.RecoveryMessage)
            {
                OperationMessage = new() { DefaultMessage = true }
            }
        ];
    });
Console.WriteLine($"Action={actionId}");
```

```powershell
$conditions = @(
    New-ZbxActionCondition -ConditionType TriggerSeverity -Operator MoreEqual -Value 4              # 4 is High
    New-ZbxActionCondition -ConditionType EventTagValue -Operator Equal -Value2 'scope' -Value 'checkout'
)
$message = New-ZbxActionMessage -DefaultMessage
$operations = @(
    New-ZbxActionOperation -OperationType Message -EscalationStepFrom 1 -EscalationStepTo 1 `
        -OperationMessageGroup (Get-ZbxUserGroup -Name 'Operators') -OperationMessage $message
    New-ZbxActionOperation -OperationType Message -EscalationStepFrom 2 -EscalationStepTo 2 `
        -OperationMessageGroup (Get-ZbxUserGroup -Name 'On-call leads') -OperationMessage $message
)
New-ZbxAction -Name 'Escalate checkout problems' -EventSource Triggers -EscalationPeriod 15m `
    -Filter (New-ZbxActionFilter And -Condition $conditions) -Operation $operations `
    -RecoveryOperation (New-ZbxActionOperation -OperationType RecoveryMessage -OperationMessage $message)
```

- `DefaultMessage` sends the media type's own message template. With no media type named, the message goes to every media of
  each user.
- `RecoveryMessage` tells everyone who was told about the problem that it's over.

## Silence a symptom with a trigger dependency

When you know which problem causes the other, make the symptom's trigger depend on the cause's. While the cause is a problem,
the symptom's trigger doesn't become one, so no action runs for it. The host `web-01` must have the items `icmpping` and
`checkout.duration`.

```csharp
ZabbixTriggerId unreachable = await zabbix.Triggers.CreateAsync(
    "web-01 is unreachable",
    "max(/web-01/icmpping,#3)=0",
    t => t.Severity = ZabbixSeverity.High);

await zabbix.Triggers.CreateAsync(
    "Checkout is slow on web-01",
    "avg(/web-01/checkout.duration,5m)>2",
    t =>
    {
        t.Severity = ZabbixSeverity.Average;
        t.Dependencies = [unreachable];
    });
```

```powershell
$unreachable = New-ZbxTrigger -Name 'web-01 is unreachable' -Expression 'max(/web-01/icmpping,#3)=0' -Severity High
New-ZbxTrigger -Name 'Checkout is slow on web-01' -Expression 'avg(/web-01/checkout.duration,5m)>2' -Severity Average -Dependency $unreachable
```

For a trigger that exists, `Set-ZbxTrigger -Dependency` and an update's `Dependencies` replace the whole list: include the
dependencies to keep.

## Test a webhook without a real alert

`Test-ZbxMediaType` runs the media type once. A webhook's script works from its parameters, whose saved values are mostly macros
such as `{ALERT.SENDTO}`. Without `-Parameter`, the command sends them as they're saved, and no macro is resolved, because no
event is behind the test. So read the names the script expects, then give each a real value:

```powershell
(Get-ZbxMediaType -Name 'Ops webhook').Parameters | Select-Object Name, Value

Test-ZbxMediaType -MediaType 'Ops webhook' -SendTo '#ops-test' -Parameter @{
    URL     = 'https://hooks.example.com/ops-test'
    To      = '#ops-test'
    Subject = 'Lab check'
    Message = 'Testing webhook delivery'
}
```

`Ops webhook` and its four parameters stand for your own. `-Parameter` replaces the saved parameters as a whole, so name every
one the script reads. `-Subject` and `-Message` don't fill them in.

## Before production

- **Audit tag naming:** Correlation rules depend on consistent tags (`scope`, `service`, `env`) across templates.
- **Keep manual-close vs auto-close clear:** Document which tags trigger auto-closure so operators know why a problem resolved.
- **Test escalation timing:** Verify action escalation steps and recovery messages end-to-end against a non-production channel before pointing at on-call rotations.
- **Remember Zabbix 8.0 push media:** On Zabbix 8.0+, `ZabbixMediaTypeKind.Push` adds native push notifications alongside webhooks.

## Clean up

Remove what this guide creates when you finish testing:

```powershell
Remove-ZbxAction -Name 'Escalate checkout problems'
Remove-ZbxTrigger -Name 'Checkout is slow on web-01', 'web-01 is unreachable'
Remove-ZbxCorrelation -Name 'Close superseded scope alerts'
```
