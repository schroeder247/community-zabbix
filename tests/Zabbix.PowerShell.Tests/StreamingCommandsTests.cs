// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Text;
using Community.Zabbix.Connector;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>The connector stream reader: <c>Read-ZbxConnectorStream</c>.</summary>
public sealed class StreamingCommandsTests
{
    private const string ItemLine = """{"itemid":100,"name":"CPU","clock":1000,"ns":0,"value":42}""";
    private const string EventLine = """{"eventid":200,"name":"High CPU","clock":1001,"ns":0,"value":1}""";

    [Fact]
    public void Piped_lines_with_no_handlers_are_written_to_the_pipeline_as_typed_records()
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke($"'{ItemLine}','{EventLine}' | Read-ZbxConnectorStream");

        Assert.Empty(run.Errors);
        Assert.Equal(2, run.Output.Count);
        var value = Assert.IsType<ZabbixConnectorValue>(run.Output[0].BaseObject);
        Assert.Equal(100UL, value.ItemId);
        var @event = Assert.IsType<ZabbixConnectorEvent>(run.Output[1].BaseObject);
        Assert.Equal(200UL, @event.EventId);
    }

    [Fact]
    public void An_item_value_line_reaches_ItemHandler_and_never_the_pipeline()
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke($"'{ItemLine}' | Read-ZbxConnectorStream -ItemHandler {{ \"seen:$($_.ItemId)\" }}");

        Assert.Empty(run.Errors);
        Assert.Equal("seen:100", Assert.Single(run.Output).BaseObject);
    }

    [Fact]
    public void An_event_line_reaches_EventHandler_and_never_the_pipeline()
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke($"'{EventLine}' | Read-ZbxConnectorStream -EventHandler {{ \"seen:$($_.EventId)\" }}");

        Assert.Empty(run.Errors);
        Assert.Equal("seen:200", Assert.Single(run.Output).BaseObject);
    }

    [Fact]
    public void A_malformed_line_is_one_non_terminating_error_and_does_not_stop_the_rest()
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke($"'not json','{ItemLine}' | Read-ZbxConnectorStream");

        Assert.Single(run.Errors);
        var value = Assert.IsType<ZabbixConnectorValue>(Assert.Single(run.Output).BaseObject);
        Assert.Equal(100UL, value.ItemId);
    }

    [Theory]
    [InlineData("none*.ndjson", "ZabbixFileNotFound,")]
    [InlineData("none.ndjson", "ZabbixFileNotFound,")]
    [InlineData("*.ndjson", "ZabbixFileAmbiguous,")]
    public void A_path_that_names_no_file_or_several_is_one_error_that_says_which(string pattern, string error)
    {
        string folder = Directory.CreateTempSubdirectory("zbx-stream-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "a.ndjson"), ItemLine + "\n");
            File.WriteAllText(Path.Combine(folder, "b.ndjson"), EventLine + "\n");
            using Shell shell = Shell.Open();

            Run refused = shell.Invoke($"Read-ZbxConnectorStream -Path '{Path.Combine(folder, pattern)}'");
            Run one = shell.Invoke($"Read-ZbxConnectorStream -Path '{Path.Combine(folder, "a*")}'");

            Assert.StartsWith(error, Assert.Single(refused.Errors).FullyQualifiedErrorId, StringComparison.Ordinal);
            Assert.Empty(refused.Output);
            Assert.Empty(one.Errors);
            Assert.IsType<ZabbixConnectorValue>(Assert.Single(one.Output).BaseObject);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task A_fifo_s_records_are_dispatched_as_the_connector_writes_them()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A FIFO is a Unix file; Windows names a pipe in a namespace of its own.");
        string folder = Directory.CreateTempSubdirectory("zbx-fifo-").FullName;
        string path = Path.Combine(folder, "connector.ndjson");
        try
        {
            using (Process mkfifo = Process.Start("mkfifo", [path])) await mkfifo.WaitForExitAsync(TestContext.Current.CancellationToken);
            var dispatched = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            // The writer keeps the pipe open until the first record's handler has run: a reader that waits for the end of
            // the stream before it dispatches never runs it, and the writer gives up.
            Task writer = Task.Run(async () =>
            {
                await using var fifo = new FileStream(path, FileMode.Open, FileAccess.Write);
                await fifo.WriteAsync(Encoding.UTF8.GetBytes(ItemLine + "\n"), TestContext.Current.CancellationToken);
                await fifo.FlushAsync(TestContext.Current.CancellationToken);
                await dispatched.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
                await fifo.WriteAsync(Encoding.UTF8.GetBytes(EventLine + "\n"), TestContext.Current.CancellationToken);
            }, TestContext.Current.CancellationToken);
            using Shell shell = Shell.Open();

            Run run = shell.Invoke($"Read-ZbxConnectorStream -LiteralPath '{path}' -ItemHandler {{ $null = $dispatched.TrySetResult(); \"seen:$($_.ItemId)\" }}",
                new Dictionary<string, object?> { ["dispatched"] = dispatched });
            await writer;

            Assert.Empty(run.Errors);
            Assert.Equal("seen:100", run.Output[0].BaseObject);
            Assert.IsType<ZabbixConnectorEvent>(run.Output[1].BaseObject);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Path_reads_NDJSON_lines_from_a_file_after_any_pipeline_input()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, ItemLine + "\n" + EventLine + "\n");
            using Shell shell = Shell.Open();

            Run run = shell.Invoke($"Read-ZbxConnectorStream -Path '{path}'");

            Assert.Empty(run.Errors);
            Assert.Equal(2, run.Output.Count);
            Assert.IsType<ZabbixConnectorValue>(run.Output[0].BaseObject);
            Assert.IsType<ZabbixConnectorEvent>(run.Output[1].BaseObject);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
