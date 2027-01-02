// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text;
using System.Text.Json;

namespace ClientTests;

/// <summary>
/// The wire client over an exchange of the test's: it takes each request's payload and returns the
/// reply's, as a server would, so nothing listens and nothing connects.
/// </summary>
public sealed class WireExchangeTests
{
    private const string Accepted =
        """{"response":"success","info":"processed: 1; failed: 0; total: 1; seconds spent: 0.000055"}""";
    private const string Refused =
        """{"response":"success","info":"processed: 0; failed: 1; total: 1; seconds spent: 0.000055"}""";

    [Fact]
    public async Task The_count_goes_to_the_hosts_trapper_item()
    {
        List<string> requests = [];
        using var wire = new ZabbixWireClient((payload, _) =>
        {
            requests.Add(Encoding.UTF8.GetString(payload.Span));
            return ValueTask.FromResult<ReadOnlyMemory<byte>>(Encoding.UTF8.GetBytes(Accepted));
        });

        bool sent = await HostReport.SendBusyCountAsync(
            wire,
            "web-01",
            2,
            TestContext.Current.CancellationToken);

        Assert.True(sent);
        using JsonDocument request = JsonDocument.Parse(Assert.Single(requests));
        JsonElement value = Assert.Single(
            request.RootElement.GetProperty("data").EnumerateArray().ToArray());
        Assert.Equal(("sender data", "web-01", "app.busy.hosts", "2"), (
            request.RootElement.GetProperty("request").GetString(),
            value.GetProperty("host").GetString(),
            value.GetProperty("key").GetString(),
            value.GetProperty("value").GetString()));
    }

    [Fact]
    public async Task A_value_the_server_refuses_is_reported()
    {
        using var wire = new ZabbixWireClient((_, _) => ValueTask.FromResult<ReadOnlyMemory<byte>>(
            Encoding.UTF8.GetBytes(Refused)));

        Assert.False(
            await HostReport.SendBusyCountAsync(
                wire,
                "web-01",
                2,
                TestContext.Current.CancellationToken));
    }
}
