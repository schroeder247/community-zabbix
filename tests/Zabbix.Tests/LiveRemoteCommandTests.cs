// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Hosting;

namespace Community.Zabbix.Tests;

/// <summary>
/// A remote command an action runs on an SDK active agent, on every live server: the server hands it over in its
/// <c>active checks</c> answer, the agent runs it as <c>system.run</c> once, and the output reaches the server under the
/// command's id, which closes the action's operation.
/// </summary>
[Collection(nameof(LiveAvailability))]
public sealed class LiveRemoteCommandTests
{
    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task An_action_s_command_runs_once_on_the_active_agent_and_the_server_records_it_as_done(string version)
    {
        (_, ZabbixServerNode trapper) = LiveMatrix.RequireTrapper(version);
        await using LiveScope scope = LiveScope.Open(version, "command");
        LiveFixtures.LiveHost host = await LiveFixtures.HostAsync(scope, "command", [("zbxtest.trap", ZabbixItemValueType.Unsigned)]);
        LiveFixtures.LiveItem active = await LiveFixtures.ItemAsync(scope, host, "zbxtest.answer", ZabbixItemValueType.Unsigned, ZabbixItemType.ZabbixActive, ""","delay":"1s" """);
        // type 0: a script; scope 1: an action's operation; execute_on 0: the agent.
        JsonElement script = await scope.Server.RpcAsync("script.create", new { name = scope.Name("script"), type = 0, scope = 1, execute_on = 0, command = "echo {HOST.HOST}" });
        scope.Delete("script", script.Id("scriptids"));
        JsonElement trigger = await scope.Server.RpcAsync("trigger.create", new { description = scope.Name("trigger"), expression = $"last(/{host.Host}/zbxtest.trap)>0" });
        JsonElement action = await scope.Server.RpcAsync("action.create", new
        {
            name = scope.Name("action"),
            eventsource = 0,
            esc_period = "1h",
            filter = new { evaltype = 0, conditions = new[] { new { conditiontype = 2, @operator = 0, value = trigger.Id("triggerids") } } },
            operations = new[] { new { operationtype = 1, esc_step_from = 1, esc_step_to = 1, opcommand = new { scriptid = script.Id("scriptids") }, opcommand_hst = new[] { new { hostid = 0 } } } },
        });
        scope.Delete("action", action.Id("actionids"));

        var ran = new ConcurrentQueue<string>();
        IHost app = await LiveHosting.StartAsync(services => services.AddZabbixActiveAgent("command")
            .AddServerActive(new DnsEndPoint(trapper.Host, trapper.Port))
            .AllowKey("system.run[*]")
            .AddItem("system.run", key =>
            {
                ran.Enqueue(key[0]);
                return "done";
            })
            .AddItem("zbxtest.answer", _ => "1")
            .Configure(o => { o.HostName = host.Host; o.RefreshInterval = TimeSpan.FromSeconds(1); o.HeartbeatInterval = TimeSpan.FromSeconds(1); o.Send.FlushInterval = TimeSpan.FromSeconds(1); }));
        try
        {
            // The server sends a command to an active agent only once the agent's heartbeat made the host available.
            await LiveFixtures.HistoryAsync(scope.Server, active, 1);
            await LiveApi.EventuallyAsync(async () =>
            {
                JsonElement row = (await scope.Server.RpcAsync("host.get", new { hostids = new[] { host.HostId.ToString(CultureInfo.InvariantCulture) }, output = new[] { "active_available" } }))[0];
                return row.GetProperty("active_available").GetString() == "1" ? "available" : null;
            }, "the agent's heartbeat to make the host available");
            using var sender = new ZabbixSender([trapper]);
            await LiveFixtures.SendWhenKnownAsync(sender, [new ZabbixValue(host.Host, "zbxtest.trap", "1", DateTimeOffset.UtcNow)]);

            // alerttype 1: a remote command. status 0: not sent yet, 1: sent, 2: failed, 3: new.
            JsonElement alert = await LiveApi.EventuallyAsync<JsonElement?>(async () =>
            {
                JsonElement rows = await scope.Server.RpcAsync("alert.get", new { actionids = new[] { action.Id("actionids") }, output = "extend" });
                return rows.GetArrayLength() > 0 && rows[0].GetProperty("status").GetString() is "1" or "2" && !ran.IsEmpty ? rows[0] : null;
            }, "the action's command to end") ?? default;

            Assert.Equal(("1", "1", ""), (alert.GetProperty("alerttype").GetString(), alert.GetProperty("status").GetString(), alert.GetProperty("error").GetString()));
            Assert.Equal($"echo {host.Host}", Assert.Single(ran));
        }
        finally
        {
            await app.ShutdownAsync();
        }
    }
}
