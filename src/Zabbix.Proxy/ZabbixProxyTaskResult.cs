// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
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
    public ZabbixProxyTaskResult(ZabbixProxyTaskType type, DateTimeOffset clock, TimeSpan ttl, ZabbixProxyTaskResultStatus status, string? info, ZabbixTaskId parentTaskId)
    {
        Type = type;
        Clock = clock;
        Ttl = ttl;
        Status = status;
        Info = info;
        ParentTaskId = parentTaskId;
    }

    /// <summary>
    /// Creates the result of a task that ran: its type is the one that answers the task's kind
    /// (<see cref="ZabbixProxyTaskType.RemoteCommandResult"/> for a remote command, <see cref="ZabbixProxyTaskType.DataResult"/>
    /// for a data task), and its clock, time to live and parent are the task's, as Zabbix's proxy echoes them.
    /// </summary>
    /// <param name="task">The task the server handed over.</param>
    /// <param name="output">What the command wrote, or <see langword="null"/> for nothing.</param>
    /// <returns>The result to return from <c>OnTask</c>.</returns>
    /// <exception cref="ArgumentException"><paramref name="task"/> is of a kind that has no result, such as check-now or close-problem.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="task"/> is <see langword="null"/>.</exception>
    /// <example>
    /// <code language="csharp">
    /// builder.OnTask((task, ct) =&gt; ValueTask.FromResult&lt;ZabbixProxyTaskResult?&gt;(
    ///     ZabbixProxyTaskResult.Completed(task, "done")));
    /// </code>
    /// </example>
    public static ZabbixProxyTaskResult Completed(ZabbixProxyTask task, string? output)
        => For(task, ZabbixProxyTaskResultStatus.Completed, output);

    /// <summary>
    /// Creates the result of a task that failed or couldn't run, with the same type, clock, time to live and parent as
    /// <see cref="Completed"/> gives.
    /// </summary>
    /// <param name="task">The task the server handed over.</param>
    /// <param name="error">Why it failed, which the server shows as the command's result.</param>
    /// <returns>The result to return from <c>OnTask</c>.</returns>
    /// <exception cref="ArgumentException"><paramref name="task"/> is of a kind that has no result, such as check-now or close-problem, or <paramref name="error"/> is empty.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="task"/> or <paramref name="error"/> is <see langword="null"/>.</exception>
    public static ZabbixProxyTaskResult Failed(ZabbixProxyTask task, string error)
    {
        ArgumentException.ThrowIfNullOrEmpty(error);
        return For(task, ZabbixProxyTaskResultStatus.Failed, error);
    }

    // Zabbix answers a remote command with a remote-command result and a data task with a data result
    // (ZBX_TM_TASK_REMOTE_COMMAND_RESULT, ZBX_TM_TASK_DATA_RESULT); no other kind is answered.
    private static ZabbixProxyTaskResult For(ZabbixProxyTask task, ZabbixProxyTaskResultStatus status, string? info)
    {
        ArgumentNullException.ThrowIfNull(task);
        ZabbixProxyTaskType type = task.Type switch
        {
            ZabbixProxyTaskType.RemoteCommand => ZabbixProxyTaskType.RemoteCommandResult,
            ZabbixProxyTaskType.Data => ZabbixProxyTaskType.DataResult,
            _ => throw new ArgumentException($"A {task.Type} task has no result: only a remote command and a data task are answered, so OnTask returns null for this one.", nameof(task)),
        };
        return new ZabbixProxyTaskResult(type, task.Clock, task.Ttl, status, info, task.ParentTaskId ?? 0UL);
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
    [JsonConverter(typeof(ZabbixIdNumberJsonConverter<ZabbixTaskId>))]
    public ZabbixTaskId ParentTaskId { get; init; }
}
