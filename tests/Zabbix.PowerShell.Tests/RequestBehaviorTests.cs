// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.PowerShell.Tests;

/// <summary>Probe actual JSON-RPC requests one parameter at a time, in a real PowerShell runspace.</summary>
// Hundreds of requests, one after the other: seconds alone, and past Shell.Deadline beside every other test on a machine with
// three cores, where each of them waits for a thread. So it runs after the parallel tests.
[Collection("Adversarial PowerShell stress")]
public sealed class RequestBehaviorTests
{
    [Fact]
    public void A_script_timeout_names_the_current_probe_without_printing_the_script()
    {
        using Shell shell = Shell.Open();
        using var pipeline = shell.Create("Start-Sleep -Seconds 30 # fixture text");
        TimeoutException timeout = Assert.Throws<TimeoutException>(() =>
            Shell.Invoke(pipeline, () => "Set-ZbxHost -Status", TimeSpan.Zero));
        Assert.Contains("Set-ZbxHost -Status", timeout.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("fixture text", timeout.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("RequestBehavior.ps1", "Get")]
    [InlineData("RequestBehavior.ps1", "Set")]
    [InlineData("RequestBehavior.ps1", "Remove")]
    [InlineData("RequestBehavior.ps1", "New")]
    [InlineData("CommandScenarios.ps1", "Other")]
    [Trait("Category", "Slow")]
    public async Task Parameters_have_observable_effects(string scenario, string family)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("apiinfo.version", "\"8.0.1\"");
        await using FakeZabbix old = await FakeZabbix.StartAsync();
        old.On("apiinfo.version", "\"7.0.33\"");
        using Shell shell = Shell.Open();
        object legacy = Assert.Single(shell.Connect(old, "-PassThru -Name old -NoDefault").Output).BaseObject;
        old.OnAny((_, _) => FakeZabbix.Error(-32602, "Invalid params.", "request fixture"));
        object connection = Assert.Single(shell.Connect(server, "-PassThru").Output).BaseObject;
        server.OnAny((_, _) => FakeZabbix.Error(-32602, "Invalid params.", "request fixture"));
        string script = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "ParameterSamples.ps1"), TestContext.Current.CancellationToken)
            + "\n" + await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, scenario), TestContext.Current.CancellationToken);
        string current = "loading samples";
        Action<string> checkpoint = step => Volatile.Write(ref current, step);
        Run run = shell.Invoke(script, new Dictionary<string, object?>
        {
            ["checkpoint"] = checkpoint,
            ["sampleConnection"] = connection,
            ["legacy"] = legacy,
            ["family"] = family,
            ["oldRequests"] = old.Calls,
            ["requests"] = server.Calls,
            ["endpoint"] = server.Endpoint,
        }, () => $"{scenario} ({family}) at {Volatile.Read(ref current)}");

        Assert.NotEqual("loading samples", current);
        Assert.Empty(run.Errors);
        Assert.True(run.Output.Count == 0, string.Join('\n', run.Output.Select(item => item.ToString())));
    }
}
