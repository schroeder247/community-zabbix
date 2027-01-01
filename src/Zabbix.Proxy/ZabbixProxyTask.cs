// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;

namespace Community.Zabbix;

/// <summary>
/// One task the server hands a proxy back in a <c>proxy data</c>/<c>proxy config</c> acknowledgement's <c>tasks</c>
/// array (<c>tm_json_serialize_task</c> plus its per-type fields, <c>src/libs/zbxtasks/task.c</c>). Only the two kinds
/// a proxy is ever asked to execute are modeled: a remote command (<see cref="Command"/> present,
/// <c>ZBX_TM_TASK_REMOTE_COMMAND</c> = 2) and a forced item check (<see cref="ItemId"/> present,
/// <c>ZBX_TM_TASK_CHECK_NOW</c> = 6); any other <see cref="Type"/> carries only the common fields.
/// </summary>
public sealed record ZabbixProxyTask
{
    /// <summary>Initializes a task with its common fields; a kind's own fields are set with an initializer.</summary>
    /// <param name="type">The task's own type (<c>ZBX_TM_TASK_*</c>).</param>
    /// <param name="clock">When the task was created.</param>
    /// <param name="ttl">How long the task is valid for, to the second; <see cref="TimeSpan.Zero"/> for no limit.</param>
    public ZabbixProxyTask(ZabbixProxyTaskType type, DateTimeOffset clock, TimeSpan ttl)
    {
        Type = type;
        Clock = clock;
        Ttl = ttl;
    }

    /// <summary>Gets the task's own type (<c>ZBX_TM_TASK_*</c>).</summary>
    [JsonPropertyName("type")]
    public ZabbixProxyTaskType Type { get; init; }

    /// <summary>Gets when the task was created.</summary>
    [JsonPropertyName("clock")]
    [JsonConverter(typeof(ZabbixUnixTimeConverter))]
    public DateTimeOffset Clock { get; init; }

    /// <summary>Gets how long the task is valid for, to the second; <see cref="TimeSpan.Zero"/> for no limit.</summary>
    [JsonPropertyName("ttl")]
    [JsonConverter(typeof(ZabbixSecondsConverter))]
    public TimeSpan Ttl { get; init; }

    /// <summary>Gets the item to check now (<c>ZBX_TM_TASK_CHECK_NOW</c>).</summary>
    [JsonPropertyName("itemid")]
    [JsonConverter(typeof(ZabbixIdNumberJsonConverter<ZabbixItemId>))]
    public ZabbixItemId? ItemId { get; init; }

    /// <summary>Gets the remote command's kind: a script, IPMI, SSH or Telnet (<c>ZBX_SCRIPT_TYPE_*</c>).</summary>
    [JsonPropertyName("command_type")]
    public ZabbixScriptType? CommandType { get; init; }

    /// <summary>Gets the remote command's text.</summary>
    [JsonPropertyName("command")]
    public string? Command { get; init; }

    /// <summary>Gets where to run the command: on the agent, the server or the proxy (<c>ZBX_SCRIPT_EXECUTE_ON_*</c>).</summary>
    [JsonPropertyName("execute_on")]
    public ZabbixScriptExecuteOn? ExecuteOn { get; init; }

    /// <summary>Gets the agent port to run it on, when <see cref="ExecuteOn"/> is the agent.</summary>
    [JsonPropertyName("port")]
    public int? Port { get; init; }

    /// <summary>Gets how an SSH command authenticates: with a password or a key pair.</summary>
    [JsonPropertyName("authtype")]
    public ZabbixItemAuthenticationType? AuthType { get; init; }

    /// <summary>Gets the connection's user name.</summary>
    [JsonPropertyName("username")]
    public string? UserName { get; init; }

    /// <summary>Gets the connection's password.</summary>
    [JsonPropertyName("password")]
    [ZabbixSecret]
    public string? Password { get; init; }

    /// <summary>Gets the SSH public key file name.</summary>
    [JsonPropertyName("publickey")]
    public string? PublicKey { get; init; }

    /// <summary>Gets the SSH private key file name.</summary>
    [JsonPropertyName("privatekey")]
    public string? PrivateKey { get; init; }

    /// <summary>Gets the alert this command answers, when it was sent for one.</summary>
    [JsonPropertyName("alertid")]
    [JsonConverter(typeof(ZabbixIdNumberJsonConverter<ZabbixAlertId>))]
    public ZabbixAlertId? AlertId { get; init; }

    /// <summary>Gets the host the command targets.</summary>
    [JsonPropertyName("hostid")]
    [JsonConverter(typeof(ZabbixIdNumberJsonConverter<ZabbixHostId>))]
    public ZabbixHostId? HostId { get; init; }

    /// <summary>Gets the task id to echo back in the result (<see cref="ZabbixProxyTaskResult.ParentTaskId"/>).</summary>
    [JsonPropertyName("parent_taskid")]
    [JsonConverter(typeof(ZabbixIdNumberJsonConverter<ZabbixTaskId>))]
    public ZabbixTaskId? ParentTaskId { get; init; }

    // The text form (ToString, a debugger, a log line that formats the record) carries every member but the password.
    [System.Diagnostics.CodeAnalysis.SuppressMessage("CodeQuality", "IDE0051", Justification = "The record's synthesized ToString calls it; the analyser does not see the call.")]
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append(CultureInfo.InvariantCulture, $"Type = {Type}, Clock = {Clock}, Ttl = {Ttl}, ItemId = {ItemId}, CommandType = {CommandType}, ")
            .Append(CultureInfo.InvariantCulture, $"Command = {Command}, ExecuteOn = {ExecuteOn}, Port = {Port}, AuthType = {AuthType}, UserName = {UserName}, ")
            .Append(CultureInfo.InvariantCulture, $"PublicKey = {PublicKey}, PrivateKey = {PrivateKey}, AlertId = {AlertId}, HostId = {HostId}, ParentTaskId = {ParentTaskId}");
        return true;
    }
}
