// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// The parts of an object read from the server (a dashboard's pages, a host's tags) and the request records that send the
/// same part, as the API description pairs them: the field a create or update takes and the get answers under one name.
/// </summary>
internal static partial class ZabbixParts
{
    /// <summary>The request records that send the part <paramref name="read"/> is.</summary>
    /// <param name="read">The type of a record the server answered.</param>
    /// <param name="requests">The request records.</param>
    /// <returns><see langword="false"/> when no request takes such a part.</returns>
    public static bool TryRequestsOf(Type read, [NotNullWhen(true)] out Type[]? requests) => s_requests.TryGetValue(read, out requests);

    /// <summary>Whether <paramref name="type"/> is a record the server answers inside another, not an object of its own.</summary>
    /// <param name="type">The type.</param>
    public static bool IsPart(Type type) => type is { IsClass: true, Namespace: "Community.Zabbix" } && !ZabbixEntities.IsEntity(type) && ZabbixContracts.TryFind(type, out _);

    /// <summary>
    /// A part read back, as the record of a request the server takes, without what the server answers and then refuses, at
    /// any depth: the empty formula of a filter that has none and the formula ids it made up for its conditions (<c>"unexpected
    /// parameter"</c>, <c>CAction.php</c> 8.0:2326; <c>"value must be empty"</c>, <c>API_COND_FORMULAID</c>), the
    /// second value of a condition that has one (<c>CAction.php</c> 8.0:2318), the steps
    /// of an operation on a host and the text of a message that uses its media type's (<c>CAction.php</c> 8.0:2348), and the columns of a maintenance period that its kind doesn't use (<c>"unexpected
    /// parameter"</c>, <c>CMaintenance.php</c> 8.0:330).
    /// </summary>
    /// <param name="part">The part, in its wire form.</param>
    /// <param name="target">The request record.</param>
    public static object ToRequest(JsonElement part, JsonTypeInfo target)
    {
        JsonNode node = JsonSerializer.SerializeToNode(part, ZabbixJson.Options.GetTypeInfo(typeof(JsonElement)))!;
        DropRefused(node);
        return node.Deserialize(target)!;
    }

    /// <summary>
    /// An action as the server takes it. It answers every operation with steps, and refuses them in a discovery or
    /// autoregistration action (<c>CAction.php</c> 8.0:2421), where a message or a command read back still has them: those
    /// that say nothing go. One that says something stays, for the server to refuse. An update doesn't name the action's
    /// source, but an operation on a host tells it; without one the steps stay, because the server keeps what a trigger
    /// action's operation had before for a field that is not sent.
    /// </summary>
    /// <param name="request">The create or update request.</param>
    public static object Fit(object request) => request switch
    {
        ZabbixActionCreateRequest { EventSource: ZabbixEventSource.Discovery or ZabbixEventSource.Autoregistration, Operations: { } operations } action
            => action with { Operations = [.. operations.Select(WithoutDefaultSteps)] },
        ZabbixActionUpdateRequest { Operations: { } operations } action when operations.Any(operation => IsOnHost(((int)operation.OperationType).ToString(CultureInfo.InvariantCulture)))
            => action with { Operations = [.. operations.Select(WithoutDefaultSteps)] },
        _ => request,
    };

    // OPERATION_TYPE_HOST_ADD to _HOST_INVENTORY, _HOST_TAGS_ADD and _HOST_TAGS_REMOVE: only a discovery or autoregistration action has them.
    private static bool IsOnHost(string? operationType) => operationType is "2" or "3" or "4" or "5" or "6" or "7" or "8" or "9" or "10" or "13" or "14";

    private static ZabbixActionOperationRequest WithoutDefaultSteps(ZabbixActionOperationRequest operation)
        => operation with
        {
            EscalationPeriod = operation.EscalationPeriod?.ToString() is "0" ? null : operation.EscalationPeriod,
            EscalationStepFrom = operation.EscalationStepFrom is 1 ? null : operation.EscalationStepFrom,
            EscalationStepTo = operation.EscalationStepTo is 1 ? null : operation.EscalationStepTo,
            EvaluationType = operation.EvaluationType is ZabbixConditionEvaluationType.AndOr ? null : operation.EvaluationType,
            OperationConditions = operation.OperationConditions is { Count: 0 } ? null : operation.OperationConditions,
        };

    private static void DropRefused(JsonNode? node)
    {
        if (node is JsonArray list)
        {
            foreach (JsonNode? item in list) DropRefused(item);
            return;
        }
        if (node is not JsonObject record) return;
        const string Expression = "3";   // CONDITION_EVAL_TYPE_EXPRESSION
        if (record["evaltype"] is { } evaluation && evaluation.ToString() != Expression && record["conditions"] is JsonArray conditions)
        {
            record.Remove("formula");
            foreach (JsonNode? condition in conditions) (condition as JsonObject)?.Remove("formulaid");
        }
        if (record["timeperiod_type"] is { } kind)
        {
            string[] refused = kind.ToString() switch
            {
                "0" => ["start_time", "every", "day", "dayofweek", "month"],   // TIMEPERIOD_TYPE_ONETIME
                "2" => ["start_date", "day", "dayofweek", "month"],            // TIMEPERIOD_TYPE_DAILY
                "3" => ["start_date", "day", "month"],                         // TIMEPERIOD_TYPE_WEEKLY
                _ => ["start_date"],
            };
            foreach (string wire in refused) record.Remove(wire);
        }
        // The operations of a discovery or autoregistration action have no steps.
        if (IsOnHost(record["operationtype"]?.ToString()))
            foreach (string wire in (string[])["esc_period", "esc_step_from", "esc_step_to", "evaltype", "opconditions"]) record.Remove(wire);
        if (record["conditiontype"] is { } about && about.ToString() != "26") record.Remove("value2");   // ZBX_CONDITION_TYPE_EVENT_TAG_VALUE
        if (record["operationtype"]?.ToString() is "11") (record["opmessage"] as JsonObject)?.Remove("mediatypeid");   // OPERATION_TYPE_RECOVERY_MESSAGE
        if (record["default_msg"]?.ToString() is "1")
        {
            record.Remove("subject");
            record.Remove("message");
        }
        foreach ((string _, JsonNode? member) in record) DropRefused(member);
    }
}
