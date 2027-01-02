// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix.Requests;

namespace ClientTests;

/// <summary>
/// The API client faked by subclass. <see cref="ZabbixClient"/>, its object clients and its
/// resources have a protected constructor for this, and their members are virtual: override the
/// ones your code calls.
/// </summary>
public sealed class FakeClientTests
{
    [Fact]
    public async Task The_busy_hosts_are_those_whose_load_is_above_the_threshold()
    {
        await using var zabbix = new FakeZabbix(new()
        {
            ["web-01"] = 0.2,
            ["web-02"] = 3.5,
            ["db-01"] = 1.5
        });

        IReadOnlyList<string> busy = await new HostReport(zabbix)
            .BusyAsync(1.0, TestContext.Current.CancellationToken);

        Assert.Equal(["web-02", "db-01"], busy);
    }

    [Fact]
    public async Task A_host_the_API_refuses_to_read_is_left_out()
    {
        await using var zabbix = new FakeZabbix(new() { ["web-01"] = 3.5, ["web-02"] = null });

        IReadOnlyList<string> busy = await new HostReport(zabbix)
            .BusyAsync(1.0, TestContext.Current.CancellationToken);

        Assert.Equal(["web-01"], busy);
    }

    /// <summary>
    /// A client whose hosts and their loads are the test's; a load of null fails as the API does.
    /// </summary>
    private sealed class FakeZabbix(Dictionary<string, double?> loads) : ZabbixClient
    {
        private readonly FakeHosts _hosts = new(loads);

        public override ZabbixHostClient Hosts => _hosts;
    }

    private sealed class FakeHosts(Dictionary<string, double?> loads) : ZabbixHostClient
    {
        // A query reads through this overload, and so do the client's other ListAsync forms.
        public override Task<IReadOnlyList<ZabbixHost>> ListAsync(
            ZabbixHostGetParameters parameters,
            CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<ZabbixHost>>(
            [
                .. loads.Keys.Select(name => new ZabbixHost { HostName = name })
            ]);

        public override ZabbixHostResource ByName(string name) => new FakeHost(loads[name]);
    }

    private sealed class FakeHost(double? load) : ZabbixHostResource
    {
        public override Task<T> GetLastAsync<T>(
            ZabbixItemKey<T> key,
            CancellationToken cancellationToken = default)
            => load is { } value
                ? Task.FromResult((T)(object)value)
                : Task.FromException<T>(new ZabbixApiException(
                    -32500,
                    "Application error.",
                    "No permissions to referred object or it does not exist!",
                    "item.get"));
    }
}
