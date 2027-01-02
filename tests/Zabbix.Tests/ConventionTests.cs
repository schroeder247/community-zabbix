// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Community.Zabbix.Tests;

/// <summary>The shapes .NET's own client libraries have: a constructor that takes options, and the two counts.</summary>
public sealed class ConventionTests
{
    private static readonly Uri s_address = new("https://zabbix.example/");

    [Fact]
    public void A_client_is_built_from_options_and_keeps_its_own_copy()
    {
        var options = new ZabbixClientOptions { Endpoint = s_address, ApiToken = "token" };
        using var client = new ZabbixClient(options);

        options.Endpoint = new Uri("https://other.example/");

        Assert.Equal("https://zabbix.example/api_jsonrpc.php", client.Endpoint.AbsoluteUri);
    }

    [Fact]
    public void Options_that_don_t_validate_are_the_argument_refused()
    {
        Assert.Throws<ArgumentNullException>("options", () => new ZabbixClient((ZabbixClientOptions)null!));
        ArgumentException missing = Assert.Throws<ArgumentException>("options", () => new ZabbixClient(new ZabbixClientOptions()));
        Assert.Contains("Endpoint", Assert.Single(Assert.IsType<OptionsValidationException>(missing.InnerException).Failures), StringComparison.Ordinal);
    }

    [Fact]
    public void The_address_and_credential_given_beside_options_are_the_client_s()
    {
        using var client = new ZabbixClient(s_address, ZabbixCredential.FromApiToken("token"), new ZabbixClientOptions { Endpoint = new Uri("https://other.example/"), MaxConnectionsPerServer = 5 });

        Assert.Equal("https://zabbix.example/api_jsonrpc.php", client.Endpoint.AbsoluteUri);
        Assert.Throws<ArgumentException>("options", () => new ZabbixClient(s_address, ZabbixCredential.FromApiToken("token"), new ZabbixClientOptions { ApiToken = "another" }));
        Assert.Throws<ArgumentNullException>("endpoint", () => new ZabbixClient(null!, ZabbixCredential.Anonymous, new ZabbixClientOptions()));
        Assert.Throws<ArgumentNullException>("credential", () => new ZabbixClient(s_address, null!, new ZabbixClientOptions()));
    }

    [Fact]
    public void A_client_built_from_options_takes_the_application_s_logging_and_clock()
    {
        var time = new FakeTimeProvider();
        using var loggers = new Microsoft.Extensions.Logging.LoggerFactory();
        using var client = new ZabbixClient(new ZabbixClientOptions { Endpoint = s_address }, loggers, time, null);

        Assert.Same(loggers, client.Loggers);
        Assert.Same(time, client.Time);
    }

    [Fact]
    public void Every_option_is_copied_and_a_deadline_removed_stays_removed()
    {
        var options = new ZabbixClientOptions();
        foreach (PropertyInfo property in typeof(ZabbixClientOptions).GetProperties().Where(each => each.CanWrite))
        {
            property.SetValue(options, property.PropertyType switch
            {
                { } type when type == typeof(Uri) => s_address,
                { } type when type == typeof(string) => property.Name,
                { } type when type == typeof(bool) => true,
                { } type when type == typeof(int) => 7,
                { } type when type == typeof(long) => 7L,
                { } type when type == typeof(TimeSpan) => TimeSpan.FromSeconds(7),
                { } type => throw new InvalidOperationException($"{property.Name}: give this test a {type} to copy."),
            });
        }
        options.Batch.BatchSize = 7;
        options.Batch.MaxDegreeOfParallelism = 7;
        options.Batch.FailurePolicy = ZabbixBatchFailurePolicy.Bisect;
        options.Timeouts.Remove("history.get");
        options.Timeouts["host.get"] = TimeSpan.FromSeconds(7);

        var copy = new ZabbixClientOptions();
        options.CopyTo(copy);

        Assert.All(typeof(ZabbixClientOptions).GetProperties().Where(each => each.CanWrite), property => Assert.Equal(property.GetValue(options), property.GetValue(copy)));
        Assert.All(typeof(ZabbixBatchOptions).GetProperties(), property => Assert.Equal(property.GetValue(options.Batch), property.GetValue(copy.Batch)));
        Assert.Equal(options.Timeouts.OrderBy(each => each.Key, StringComparer.Ordinal), copy.Timeouts.OrderBy(each => each.Key, StringComparer.Ordinal));
        // the copy still knows a default from an entry the caller wrote
        copy.UseTimeout(TimeSpan.FromSeconds(1));
        Assert.Equal("host.get", Assert.Single(copy.Timeouts).Key);
    }

    [Fact]
    public async Task A_count_past_an_int_overflows_and_the_long_count_gives_it()
    {
        CancellationToken cancel = TestContext.Current.CancellationToken;
        var many = new CountingHosts(5_000_000_000);

        await Assert.ThrowsAsync<OverflowException>(() => many.CountAsync(cancel));
        await Assert.ThrowsAsync<OverflowException>(() => many.AsQuery().CountAsync(cancel));
        Assert.Equal(5_000_000_000, await many.LongCountAsync(cancel));
        Assert.Equal(5_000_000_000, await many.AsQuery().LongCountAsync(cancel));
        Assert.Equal(5_000_000_000, await many.AsQuery().Select(host => host.HostName).LongCountAsync(cancel));
        Assert.Equal(10, await many.AsQuery().Take(10).CountAsync(cancel));
        Assert.Equal(3, await new CountingHosts(3).CountAsync(q => q.Limit = 1, cancel));
    }

    [Fact]
    public async Task Everything_is_enumerated_through_the_parameters_form()
    {
        var hosts = new CountingHosts(0);

        Assert.Equal(["web-01"], await hosts.EnumerateAsync(TestContext.Current.CancellationToken).Select(host => host.HostName).ToListAsync(TestContext.Current.CancellationToken));
    }

    private sealed class CountingHosts(long count) : ZabbixHostClient
    {
        public override Task<long> LongCountAsync(ZabbixHostGetParameters parameters, CancellationToken cancellationToken = default) => Task.FromResult(count);

        public override IAsyncEnumerable<ZabbixHost> EnumerateAsync(ZabbixHostGetParameters parameters, CancellationToken cancellationToken = default)
            => new[] { new ZabbixHost { HostName = "web-01" } }.ToAsyncEnumerable();
    }
}
