// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Tests;

/// <summary>
/// A task handler answers with the task in hand: the result's type is the one that answers the task's kind, and its clock,
/// time to live and parent are the task's, so a handler never pairs them by hand.
/// </summary>
public sealed class ProxyTaskResultTests
{
    private static readonly DateTimeOffset Clock = new(2025, 1, 2, 3, 4, 5, TimeSpan.Zero);

    [Fact]
    public void A_remote_command_is_answered_with_a_remote_command_result_carrying_the_task_s_clock_ttl_and_parent()
    {
        var task = new ZabbixProxyTask(ZabbixProxyTaskType.RemoteCommand, Clock, TimeSpan.FromSeconds(3600)) { ParentTaskId = 41, Command = "uptime" };

        ZabbixProxyTaskResult result = ZabbixProxyTaskResult.Completed(task, "up 3 days");

        Assert.Equal(new ZabbixProxyTaskResult(ZabbixProxyTaskType.RemoteCommandResult, Clock, TimeSpan.FromSeconds(3600), ZabbixProxyTaskResultStatus.Completed, "up 3 days", 41), result);
    }

    [Fact]
    public void A_data_task_is_answered_with_a_data_result_and_a_failure_says_why()
    {
        var task = new ZabbixProxyTask(ZabbixProxyTaskType.Data, Clock, TimeSpan.Zero);

        ZabbixProxyTaskResult result = ZabbixProxyTaskResult.Failed(task, "no such script");

        Assert.Equal((ZabbixProxyTaskType.DataResult, ZabbixProxyTaskResultStatus.Failed, "no such script", 0UL), (result.Type, result.Status, result.Info, result.ParentTaskId));
    }

    [Theory]
    [InlineData(ZabbixProxyTaskType.CheckNow)]
    [InlineData(ZabbixProxyTaskType.CloseProblem)]
    public void A_task_of_a_kind_with_no_result_is_refused(ZabbixProxyTaskType type)
    {
        var task = new ZabbixProxyTask(type, Clock, TimeSpan.Zero);

        ArgumentException refused = Assert.Throws<ArgumentException>(() => ZabbixProxyTaskResult.Completed(task, null));

        Assert.Equal("task", refused.ParamName);
        Assert.Throws<ArgumentException>(() => ZabbixProxyTaskResult.Failed(task, "failed"));
    }
}
