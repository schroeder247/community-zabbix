// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Text.Json.Serialization;
using Community.Zabbix.Proxy;

namespace Community.Zabbix;

/// <summary>
/// One row of a <c>tasks</c> acknowledgement: the proxy hands back what it did with a task the server gave it
/// (<c>tm_json_serialize_task</c> + <c>tm_json_serialize_remote_command_result</c>, <c>src/libs/zbxtasks/task.c</c>). This
/// SDK does not execute remote commands; a caller that accepts one from <see cref="ZabbixProxyResponse.Tasks"/> and runs it
/// elsewhere reports the outcome back through this shape.
/// </summary>
public sealed record ZabbixProxyTaskResult
{
    /// <summary>Initializes a result.</summary>
    /// <param name="type">The task's own type, echoed back (<see cref="ZabbixProxyTaskType.RemoteCommandResult"/>).</param>
    /// <param name="clock">When the result was produced.</param>
    /// <param name="ttl">Echoed from the task; <see cref="TimeSpan.Zero"/> when the task carried none.</param>
    /// <param name="status">How the command ended.</param>
    /// <param name="info">The command's output or the failure reason.</param>
    /// <param name="parentTaskId">The task this is the result of.</param>
    public ZabbixProxyTaskResult(ZabbixProxyTaskType type, DateTimeOffset clock, TimeSpan ttl, ZabbixProxyTaskResultStatus status, string? info, ulong parentTaskId)
    {
        Type = type;
        Clock = clock;
        Ttl = ttl;
        Status = status;
        Info = info;
        ParentTaskId = parentTaskId;
    }

    /// <summary>Gets the task's own type, echoed back.</summary>
    [JsonPropertyName("type")]
    public ZabbixProxyTaskType Type { get; init; }

    /// <summary>Gets when the result was produced.</summary>
    [JsonPropertyName("clock")]
    [JsonConverter(typeof(ZabbixUnixTimeConverter))]
    public DateTimeOffset Clock { get; init; }

    /// <summary>Gets the task's time to live, echoed from it, to the second; <see cref="TimeSpan.Zero"/> when the task carried none.</summary>
    [JsonPropertyName("ttl")]
    [JsonConverter(typeof(ZabbixSecondsConverter))]
    public TimeSpan Ttl { get; init; }

    /// <summary>Gets how the command ended.</summary>
    [JsonPropertyName("status")]
    public ZabbixProxyTaskResultStatus Status { get; init; }

    /// <summary>Gets the command's output or the failure reason.</summary>
    [JsonPropertyName("info")]
    public string? Info { get; init; }

    /// <summary>Gets the task this is the result of.</summary>
    [JsonPropertyName("parent_taskid")]
    public ulong ParentTaskId { get; init; }
}
