// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Threading.Channels;
using CustomProxy;
using Microsoft.Extensions.Time.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// The CustomProxy sample (samples/CustomProxy) with a configuration, a site and a clock of the test's: the inventory and
/// what it refuses, the rule's rows, a check that follows no redirect and times the answer, and the scheduler, which checks a
/// new item at once and then on its interval, only External check items of enabled hosts whose keys it answers, and sends a
/// key it can't answer as not supported. LiveSampleProxyTests runs it against the lab's servers.
/// </summary>
public sealed class SampleCustomProxyTests
{
    private static readonly DateTimeOffset Noon = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public void The_sample_s_inventory_loads()
    {
        Inventory inventory = Inventory.Load(Path.Combine(AppContext.BaseDirectory, "inventory.json"));

        Assert.Equal(["example", "frontend"], inventory.Sites.Select(site => site.Name).Order(StringComparer.Ordinal));
        Assert.True(inventory.TryGet("example", out Site? example));
        Assert.Equal(new Uri("https://example.com/"), example.Url);
    }

    [Theory]
    [InlineData("a,b", "https://example.com/")]
    [InlineData("a]", "https://example.com/")]
    [InlineData("{#SITE}", "https://example.com/")]
    [InlineData("", "https://example.com/")]
    [InlineData("files", "file:///etc/passwd")]
    [InlineData("mail", "mailto:root@example.com")]
    public void A_name_a_key_can_t_carry_or_an_address_that_isn_t_http_is_refused(string name, string address)
        => Assert.Throws<ArgumentException>(() => new Inventory([new Site(name, new Uri(address))]));

    [Fact]
    public void Two_sites_of_one_name_are_refused()
        => Assert.Throws<ArgumentException>(() => new Inventory([new Site("a", new Uri("https://a.example/")), new Site("a", new Uri("https://b.example/"))]));

    [Fact]
    public void The_rule_s_value_is_a_row_per_site()
    {
        var inventory = new Inventory([new Site("web", new Uri("https://web.example/")), new Site("api", new Uri("https://api.example/"))]);

        Assert.Equal("""[{"{#SITE}":"api"},{"{#SITE}":"web"}]""", inventory.Discover().ToString());
    }

    [Fact]
    public async Task A_check_follows_no_redirect_and_times_the_answer_and_a_key_names_only_a_site_of_the_inventory()
    {
        var time = new FakeTimeProvider(Noon);
        var site = new Site("web", new Uri("https://web.example/home"));
        using var moved = new Answering(request =>
        {
            time.Advance(TimeSpan.FromMilliseconds(250));
            Assert.Equal(site.Url, request.RequestUri);
            return HttpStatusCode.MovedPermanently;
        });
        using var http = new HttpClient(moved, disposeHandler: false);
        var checks = new SiteChecks(new Inventory([site]), http, time);

        ZabbixAgentAnswer status = await checks.GetValueAsync(ZabbixItemKey.Parse("site.http.status[web]"), Cancel);
        ZabbixAgentAnswer took = await checks.GetValueAsync(ZabbixItemKey.Parse("site.http.time[web]"), Cancel);
        ZabbixAgentAnswer elsewhere = await checks.GetValueAsync(ZabbixItemKey.Parse("site.http.status[https://attacker.example/]"), Cancel);

        Assert.Equal("301", status.Value);
        Assert.Equal("0.250", took.Value);
        Assert.Equal("No site is named https://attacker.example/ in the inventory.", elsewhere.Error);
        Assert.Equal(2, moved.Calls);
    }

    [Fact]
    public async Task The_scheduler_checks_a_new_item_at_once_then_on_its_interval()
    {
        using var proxy = new Proxy(Item(2, "site.http.status[web]", "1m"));

        Assert.Equal(1, await proxy.Scheduler.CheckDueAsync(Cancel));
        ZabbixValue first = await proxy.NextAsync();
        Assert.Equal(0, await proxy.Scheduler.CheckDueAsync(Cancel));

        // The next instant is the one an agent gives the item: its interval, phased by its id.
        DateTimeOffset next = ZabbixInterval.Parse("1m").GetNextCheck(Noon, TimeZoneInfo.Utc, 2)!.Value;
        proxy.Time.Advance(next - Noon - TimeSpan.FromSeconds(1));
        Assert.Equal(0, await proxy.Scheduler.CheckDueAsync(Cancel));
        proxy.Time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(1, await proxy.Scheduler.CheckDueAsync(Cancel));
        ZabbixValue again = await proxy.NextAsync();

        Assert.Equal(("sites", "site.http.status[web]", "200", true, Noon), (first.HostName, first.Key.ToString(), first.Value, first.IsSupported, first.Clock));
        Assert.Equal(("200", next), (again.Value, again.Clock));
    }

    [Fact]
    public async Task A_slow_site_holds_up_only_its_own_item_and_its_check_still_running_isn_t_started_again()
    {
        var answered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var proxy = new Proxy(request => request.RequestUri!.Host == "slow.example" ? answered.Task : Task.CompletedTask,
            [new Site("web", new Uri("https://web.example/")), new Site("slow", new Uri("https://slow.example/"))],
            Item(1, "site.http.status[slow]", "1s"), Item(2, "site.http.status[web]", "1s"));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Cancel);

        Task running = proxy.Scheduler.RunAsync(stop.Token);
        ZabbixValue first = await proxy.NextAsync().AsTask().WaitAsync(DotNetTesting.Guard, Cancel);
        proxy.Time.Advance(TimeSpan.FromSeconds(1));
        ZabbixValue second = await proxy.NextAsync().AsTask().WaitAsync(DotNetTesting.Guard, Cancel);     // while slow's first check runs
        answered.SetResult();
        ZabbixValue third = await proxy.NextAsync().AsTask().WaitAsync(DotNetTesting.Guard, Cancel);
        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        Assert.Equal(["site.http.status[web]", "site.http.status[web]", "site.http.status[slow]"], new[] { first, second, third }.Select(value => value.Key.ToString()));
        Assert.Equal(3, proxy.Requests);                                                  // slow was due again, and asked once
    }

    [Fact]
    public async Task The_rule_s_rows_go_up_as_the_rule_s_value()
    {
        using var proxy = new Proxy(Item(1, "sites.discovery", "10m"));

        Assert.Equal(1, await proxy.Scheduler.CheckDueAsync(Cancel));
        ZabbixValue rule = await proxy.NextAsync();

        Assert.Equal(("sites", "sites.discovery", """[{"{#SITE}":"web"}]""", true), (rule.HostName, rule.Key.ToString(), rule.Value, rule.IsSupported));
    }

    [Fact]
    public async Task Only_the_external_items_of_enabled_hosts_whose_keys_it_answers_are_checked()
    {
        using var proxy = new Proxy(
            Item(1, "site.http.status[web]", "1m", type: ZabbixItemType.Trapper),
            Item(2, "site.http.status[web]", "1m", status: ZabbixItemStatus.Disabled),
            Item(3, "site.http.status[web]", "1m", hostId: 101),
            Item(4, "other.check[web]", "1m"),
            Item(5, "site.http.status[web]", "{$INTERVAL}"),
            Item(6, "site.http.status[web]", "0"));

        Assert.Equal(0, await proxy.Scheduler.CheckDueAsync(Cancel));
    }

    [Fact]
    public async Task A_key_it_can_t_answer_goes_up_as_not_supported_with_the_reason()
    {
        using var proxy = new Proxy(Item(1, "site.http.status[gone]", "1m"));

        Assert.Equal(1, await proxy.Scheduler.CheckDueAsync(Cancel));
        ZabbixValue value = await proxy.NextAsync();

        Assert.False(value.IsSupported);
        Assert.Equal("No site is named gone in the inventory.", value.Value);
    }

    private static string Item(ulong itemId, string key, string delay, ZabbixItemType type = ZabbixItemType.External, ZabbixItemStatus status = ZabbixItemStatus.Active, ulong hostId = 100)
        => string.Create(CultureInfo.InvariantCulture, $"[{itemId},{(int)type},{hostId},{JsonSerializer.Serialize(key)},{JsonSerializer.Serialize(delay)},{(int)status},\"\"]");

    /// <summary>A proxy's configuration of two hosts (100 enabled, 101 disabled), its store as a channel, and the scheduler over them.</summary>
    private sealed class Proxy : IDisposable
    {
        private readonly Channel<ZabbixValue> _store = Channel.CreateUnbounded<ZabbixValue>();
        private readonly Answering _site;
        private readonly HttpClient _http;

        public Proxy(params string[] items)
            : this(null, [new Site("web", new Uri("https://web.example/"))], items)
        {
        }

        public Proxy(Func<HttpRequestMessage, Task>? held, Site[] sites, params string[] items)
        {
            _site = new Answering(_ => HttpStatusCode.OK, held);
            string json = """
                {"full_sync":1,"config_revision":1,"data":{
                "hosts":{"fields":["hostid","host","status","name"],"data":[[100,"sites",0,"sites"],[101,"retired",1,"retired"]]},
                "items":{"fields":["itemid","type","hostid","key_","delay","status","timeout"],"data":[
                """ + string.Join(',', items) + "]}}}";
            using JsonDocument reply = JsonDocument.Parse(json);
            ZabbixProxyConfiguration configuration = ZabbixProxyConfiguration.Empty.Merge(reply.RootElement);
            var inventory = new Inventory(sites);
            _http = new HttpClient(_site, disposeHandler: false);
            ZabbixItemDictionary table = SiteChecks.CreateTable(inventory, _http, Time);
            Scheduler = new CheckScheduler(() => configuration, table, _store.Writer, Time, TimeZoneInfo.Utc);
        }

        public FakeTimeProvider Time { get; } = new(Noon);

        public CheckScheduler Scheduler { get; }

        public ValueTask<ZabbixValue> NextAsync() => _store.Reader.ReadAsync(Cancel);

        /// <summary>How many requests the sites were sent.</summary>
        public int Requests => _site.Calls;

        public void Dispose()
        {
            _http.Dispose();
            _site.Dispose();
        }
    }

    /// <summary>A site that answers with a status of the test's, once what the test holds it on completes, and counts the requests.</summary>
    private sealed class Answering(Func<HttpRequestMessage, HttpStatusCode> answer, Func<HttpRequestMessage, Task>? held = null) : HttpMessageHandler
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            if (held is not null) await held(request).WaitAsync(cancellationToken);
            return new HttpResponseMessage(answer(request)) { RequestMessage = request };
        }
    }
}
