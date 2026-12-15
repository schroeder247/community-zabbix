// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// <c>-BatchSize</c>, <c>-ThrottleLimit</c> and <c>-FailurePolicy</c> on <c>Set-</c> and <c>Remove-</c>, wherever the
/// command sits in a pipeline: batches go as the input arrives, an early stop downstream ends the run, a refused batch
/// goes as the SDK's failure policy says, and <c>-WhatIf</c>, <c>-Confirm</c> and the error records stay per object.
/// </summary>
public sealed class BatchedPipelineTests
{
    private const string Refused = "No permissions to referred object or it does not exist!";

    // host.delete answers the ids it was sent, and refuses any call that holds one of the refused ids
    private static async Task<FakeZabbix> ServerAsync(params string[] refused)
    {
        FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.delete", parameters => parameters.EnumerateArray().Any(id => refused.Contains(id.GetString()))
            ? FakeZabbix.Error(-32500, "Application error.", Refused)
            : "{\"hostids\":" + parameters.GetRawText() + "}");
        server.On("host.update", parameters => "{\"hostids\":[" + string.Join(',', parameters.EnumerateArray().Select(request => request.GetProperty("hostid").GetRawText())) + "]}");
        server.On("host.get", FakeZabbix.Hosts(("1", "h-1"), ("2", "h-2"), ("3", "h-3")));
        return server;
    }

    private static string[] Sent(FakeZabbix server, string method) => [.. server.ParamsOf(method).Select(sent => sent.GetRawText())];

    [Fact]
    public async Task Last_in_the_pipeline_the_objects_go_in_calls_of_batch_size()
    {
        await using FakeZabbix server = await ServerAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("'1', '2', '3', '4', '5' | Remove-ZbxHost -BatchSize 2 -Confirm:$false");

        Assert.Empty(run.Errors);
        Assert.Equal(["""["1","2"]""", """["3","4"]""", """["5"]"""], Sent(server, "host.delete"));
    }

    [Fact]
    public async Task First_in_the_pipeline_a_list_of_ids_splits_the_same_way()
    {
        await using FakeZabbix server = await ServerAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Remove-ZbxHost -Id 1, 2, 3 -BatchSize 2 -Confirm:$false");

        Assert.Empty(run.Errors);
        Assert.Equal(["""["1","2"]""", """["3"]"""], Sent(server, "host.delete"));
    }

    [Fact]
    public async Task In_the_middle_output_streams_and_an_early_stop_downstream_sends_no_more_batches()
    {
        await using FakeZabbix server = await ServerAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("'1', '2', '3' | Set-ZbxHost -Description d -BatchSize 1 -PassThru -Confirm:$false | Select-Object -First 1");

        Assert.Empty(run.Errors);
        Assert.Single(run.Output);
        Assert.Single(Sent(server, "host.update"));
    }

    [Fact]
    public async Task Parallel_batches_change_every_object_once()
    {
        await using FakeZabbix server = await ServerAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("'1', '2', '3', '4', '5', '6' | Remove-ZbxHost -BatchSize 2 -ThrottleLimit 3 -Confirm:$false");

        Assert.Empty(run.Errors);
        Assert.Equal(["""["1","2"]""", """["3","4"]""", """["5","6"]"""], Sent(server, "host.delete").Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task A_refused_batch_is_bisected_by_the_sdk_and_only_the_refused_object_is_an_error(int throttleLimit)
    {
        await using FakeZabbix server = await ServerAsync(refused: "2");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke($"'1', '2', '3', '4' | Remove-ZbxHost -BatchSize 2 -ThrottleLimit {throttleLimit} -Confirm:$false");

        ErrorRecord error = Assert.Single(run.Errors);
        Assert.Contains(Refused, error.ToString(), StringComparison.Ordinal);
        Assert.Equal(["""["1","2"]""", """["1"]""", """["2"]""", """["3","4"]"""], Sent(server, "host.delete").Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Stop_on_error_ends_the_run_at_the_refused_object()
    {
        await using FakeZabbix server = await ServerAsync(refused: "2");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Assert.Throws<ActionPreferenceStopException>(() => shell.Invoke("'1', '2', '3', '4' | Remove-ZbxHost -BatchSize 1 -Confirm:$false -ErrorAction Stop"));

        Assert.Equal(["""["1"]""", """["2"]"""], Sent(server, "host.delete"));
    }

    [Fact]
    public async Task Without_a_batch_size_a_refused_call_is_bisected_down_to_the_refused_object()
    {
        await using FakeZabbix server = await ServerAsync(refused: "2");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("'1', '2', '3', '4' | Remove-ZbxHost -Confirm:$false");

        Assert.Single(run.Errors);
        Assert.Equal(["""["1","2","3","4"]""", """["1","2"]""", """["1"]""", """["2"]""", """["3","4"]"""], Sent(server, "host.delete"));
    }

    [Fact]
    public async Task Stop_on_error_never_splits_the_refused_batch()
    {
        await using FakeZabbix server = await ServerAsync(refused: "2");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Assert.Throws<ActionPreferenceStopException>(() => shell.Invoke("'1', '2', '3', '4' | Remove-ZbxHost -BatchSize 2 -Confirm:$false -ErrorAction Stop"));

        Assert.Equal(["""["1","2"]"""], Sent(server, "host.delete"));
    }

    [Fact]
    public async Task The_failure_policy_parameter_picks_the_sdk_policy()
    {
        await using FakeZabbix server = await ServerAsync(refused: "2");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run individually = shell.Invoke("'1', '2', '3', '4' | Remove-ZbxHost -FailurePolicy RetryIndividually -Confirm:$false");
        Assert.Single(individually.Errors);
        Assert.Equal(["""["1","2","3","4"]""", """["1"]""", """["2"]""", """["3"]""", """["4"]"""], Sent(server, "host.delete"));

        Run continued = shell.Invoke("'1', '2', '3', '4' | Remove-ZbxHost -BatchSize 2 -FailurePolicy Continue -Confirm:$false");
        ErrorRecord error = Assert.Single(continued.Errors);
        Assert.Equal([1UL, 2UL], Assert.IsType<ulong[]>(error.TargetObject));
        Assert.Equal(["""["1","2"]""", """["3","4"]"""], Sent(server, "host.delete").Skip(5));
    }

    [Fact]
    public async Task WhatIf_names_each_object_and_sends_nothing()
    {
        await using FakeZabbix server = await ServerAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("'1', '2', '3' | Remove-ZbxHost -BatchSize 1 -ThrottleLimit 2 -WhatIf");

        Assert.Empty(run.Errors);
        Assert.Empty(Sent(server, "host.delete"));
    }

    [Fact]
    public async Task A_stop_policy_holds_across_rounds_and_names_every_object_it_did_not_send()
    {
        await using FakeZabbix server = await ServerAsync(refused: "2");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        // A round is one object here, so 3 and 4 arrive after the refusal: they are not sent, and each is named.
        Run run = shell.Invoke("'1', '2', '3', '4' | Remove-ZbxHost -BatchSize 1 -FailurePolicy Stop -Confirm:$false");

        Assert.Equal(["""["1"]""", """["2"]"""], Sent(server, "host.delete"));
        Assert.Equal(["ZabbixApi.", "ZabbixBatchNotSent", "ZabbixBatchNotSent"], run.Errors.Select(error => error.FullyQualifiedErrorId.StartsWith("ZabbixApi.", StringComparison.Ordinal) ? "ZabbixApi." : error.FullyQualifiedErrorId.Split(',')[0]));
        Assert.Equal([3UL, 4UL], run.Errors.Skip(1).Select(error => (ulong)error.TargetObject));
    }

    [Fact]
    public async Task A_stop_policy_names_the_batches_the_sdk_did_not_start()
    {
        await using FakeZabbix server = await ServerAsync(refused: "2");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Remove-ZbxHost -Id 1, 2, 3, 4 -BatchSize 1 -FailurePolicy Stop -Confirm:$false");

        Assert.Equal(["""["1"]""", """["2"]"""], Sent(server, "host.delete"));
        ErrorRecord notSent = Assert.Single(run.Errors, error => error.FullyQualifiedErrorId.StartsWith("ZabbixBatchNotSent", StringComparison.Ordinal));
        Assert.Equal(ErrorCategory.OperationStopped, notSent.CategoryInfo.Category);
        Assert.Equal([3UL, 4UL], Assert.IsType<ulong[]>(notSent.TargetObject));
    }

    [Fact]
    public async Task A_throttle_limit_without_a_batch_size_is_a_usage_error_and_sends_nothing()
    {
        await using FakeZabbix server = await ServerAsync();
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("'1', '2' | Remove-ZbxHost -ThrottleLimit 2 -Confirm:$false");

        Assert.Contains(run.Errors, error => error.FullyQualifiedErrorId.StartsWith("ZabbixThrottleNeedsBatchSize", StringComparison.Ordinal));
        Assert.Empty(Sent(server, "host.delete"));
    }

    [Fact]
    public async Task Enable_ZbxHost_batches_and_bisects_as_Remove_does()
    {
        await using FakeZabbix server = await ServerAsync();
        server.On("host.update", parameters => parameters.EnumerateArray().Any(request => request.GetProperty("hostid").GetString() == "2")
            ? FakeZabbix.Error(-32500, "Application error.", Refused)
            : "{\"hostids\":[" + string.Join(',', parameters.EnumerateArray().Select(request => request.GetProperty("hostid").GetRawText())) + "]}");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("'1', '2', '3', '4', '5' | Enable-ZbxHost -BatchSize 2 -Confirm:$false");

        ErrorRecord error = Assert.Single(run.Errors);
        Assert.Equal(2UL, error.TargetObject);
        Assert.Equal(["1,2", "1", "2", "3,4", "5"], Sent(server, "host.update").Select(sent => string.Join(',', System.Text.Json.JsonElement.Parse(sent).EnumerateArray().Select(request => request.GetProperty("hostid").GetString()))));
    }

    [Fact]
    public async Task Unblock_ZbxUser_streams_in_rounds_of_batch_size()
    {
        await using FakeZabbix server = await ServerAsync();
        server.On("user.unblock", parameters => "{\"userids\":" + parameters.GetRawText() + "}");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("'1', '2', '3' | Unblock-ZbxUser -BatchSize 2 -Confirm:$false");

        Assert.Empty(run.Errors);
        Assert.Equal(["""["1","2"]""", """["3"]"""], Sent(server, "user.unblock"));
    }
}
