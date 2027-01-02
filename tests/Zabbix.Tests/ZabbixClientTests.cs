// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Community.Zabbix.Testing;

namespace Community.Zabbix.Tests;

/// <summary>The root without a container: the same composition root, its own provider behind it.</summary>
public sealed class ZabbixClientTests
{
    [Fact]
    public void The_facade_builds_its_own_graph_from_the_same_composition_root()
    {
        using var client = new ZabbixClient(new Uri("https://zbx.example/api_jsonrpc.php"), new ZabbixApiTokenCredential("tok"));

        Assert.NotNull(client.Transport);
        Assert.Equal("https://zbx.example/api_jsonrpc.php", client.Endpoint.AbsoluteUri);                      // Uri.Equals ignores user info
    }

    [Fact]
    public void An_anonymous_server_is_asked_for_by_name()
    {
        using var client = new ZabbixClient(new Uri("https://zbx.example/api_jsonrpc.php"), ZabbixCredential.Anonymous);

        Assert.NotNull(client.Transport);
    }

    [Fact]
    public void A_token_in_the_options_beside_a_credential_given_in_code_is_refused_rather_than_ignored()
    {
        // The options type has an ApiToken; a client built with a credential and options carrying one would hold two
        // credentials, and one of them would be silently dropped.
        InvalidOperationException refused = Assert.Throws<InvalidOperationException>(() => ZabbixClient.CreateBuilder()
            .WithEndpoint("https://zbx.example/api_jsonrpc.php")
            .WithCredential(ZabbixCredential.Anonymous)
            .Configure(options => options.ApiToken = "tok")
            .Build()
            .Dispose());

        Assert.Contains("ApiToken", refused.Message, StringComparison.Ordinal);
        Assert.IsType<OptionsValidationException>(refused.InnerException);
    }

    [Fact]
    public void A_later_endpoint_replaces_an_earlier_one_whichever_verb_set_it()
    {
        using ZabbixClient configured = ZabbixClient.CreateBuilder()
            .WithEndpoint("https://other.example/")
            .Configure(options => options.Endpoint = new Uri("https://zbx.example/api_jsonrpc.php"))
            .Build();
        using ZabbixClient named = ZabbixClient.CreateBuilder()
            .Configure(options => options.Endpoint = new Uri("https://other.example/"))
            .WithEndpoint("https://zbx.example/api_jsonrpc.php")
            .Build();

        Assert.Equal("https://zbx.example/api_jsonrpc.php", configured.Endpoint.AbsoluteUri);
        Assert.Equal("https://zbx.example/api_jsonrpc.php", named.Endpoint.AbsoluteUri);
    }

    [Fact]
    public async Task The_constructor_s_credential_and_options_reach_the_wire()
    {
        var api = new FakeZabbixApi().On("host.get", "[]");
        var authorizations = new List<string?>();
        using var recording = new Recording(api.Handler(), authorizations);
        var services = new ServiceCollection();
        services.AddZabbixClient().Configure(options => options.Endpoint = new Uri("https://zbx.example/api_jsonrpc.php"))
            .WithCredential(new ZabbixApiTokenCredential("given-in-code"))
            .ConfigureHttpClientBuilder(http => http.ConfigurePrimaryHttpMessageHandler(() => recording));
        await using ServiceProvider provider = services.BuildValidated();
        ZabbixClient client = provider.GetRequiredService<ZabbixClient>();

        JsonElement result = await client.SendAsync(ZabbixApiMethod.HostGet, JsonElement.Parse("""{"countOutput":true}"""), TestContext.Current.CancellationToken);

        Assert.Equal(JsonValueKind.Array, result.ValueKind);
        Assert.Equal(["Bearer given-in-code"], authorizations);
        Assert.True(api.ParamsOf("host.get").Single().GetProperty("countOutput").GetBoolean());
    }

    [Fact]
    public void A_credential_given_in_code_beside_a_token_in_the_options_fails_validation()
    {
        var services = new ServiceCollection();
        services.AddZabbixClient().Configure(options =>
        {
            options.Endpoint = new Uri("https://zbx.example/api_jsonrpc.php");
            options.ApiToken = "from-a-file";
        }).WithCredential(new ZabbixApiTokenCredential("given-in-code"));
        using ServiceProvider provider = services.BuildServiceProvider();

        OptionsValidationException refused = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptionsMonitor<ZabbixClientOptions>>().Get(Options.DefaultName));

        Assert.Contains("ApiToken", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_resilience_verb_writes_the_server_s_own_resilience_options()
    {
        var services = new ServiceCollection();
        services.AddZabbixClient("prod").Configure(options => options.Endpoint = new Uri("https://zbx.example/api_jsonrpc.php"))
            .ConfigureResilience(resilience => resilience.Retry.MaxRetryAttempts = 7);
        using ServiceProvider provider = services.BuildServiceProvider();
        IOptionsMonitor<HttpStandardResilienceOptions> resilience = provider.GetRequiredService<IOptionsMonitor<HttpStandardResilienceOptions>>();

        Assert.Equal(7, resilience.Get(ZabbixHttp.GetResilienceName("prod")).Retry.MaxRetryAttempts);
        Assert.NotEqual(7, resilience.Get(ZabbixHttp.GetResilienceName()).Retry.MaxRetryAttempts);
    }

    [Theory]
    [InlineData("http://zbx.example/api_jsonrpc.php", false, false)]
    [InlineData("http://zbx.example/api_jsonrpc.php", true, true)]
    [InlineData("http://localhost/api_jsonrpc.php", false, true)]
    [InlineData("http://127.0.0.1:8080/api_jsonrpc.php", false, true)]
    [InlineData("http://loopback/api_jsonrpc.php", false, true)]                               // a Uri writes it as localhost, and HttpClient connects there
    [InlineData("https://zbx.example/api_jsonrpc.php", false, true)]
    public void A_credential_is_never_sent_in_clear_to_another_host_unless_allowed(string endpoint, bool allow, bool built)
    {
        ZabbixClientBuilder builder = ZabbixClient.CreateBuilder().WithEndpoint(endpoint).WithCredential(new ZabbixApiTokenCredential("tok"));
        if (allow) builder.AllowUnencryptedCredentials();

        if (built)
        {
            using ZabbixClient client = builder.Build();
            Assert.NotNull(client.Transport);
        }
        else
        {
            InvalidOperationException refused = Assert.Throws<InvalidOperationException>(() => builder.Build().Dispose());
            Assert.Contains("AllowUnencryptedCredentials", refused.Message, StringComparison.Ordinal);
            Assert.IsType<OptionsValidationException>(refused.InnerException);
            // The constructor's endpoint is an argument, so its refusal is an ArgumentException naming it (FDG); the builder,
            // which takes none, refuses its state.
            ArgumentException argument = Assert.Throws<ArgumentException>(() => new ZabbixClient(new Uri(endpoint), "tok").Dispose());
            Assert.Equal("endpoint", argument.ParamName);
            Assert.Contains("AllowUnencryptedCredentials", argument.Message, StringComparison.Ordinal);
            Assert.IsType<OptionsValidationException>(argument.InnerException);
            Assert.Equal("endpoint", Assert.Throws<ArgumentException>(() => new ZabbixClient(endpoint, new ZabbixApiTokenCredential("tok")).Dispose()).ParamName);
        }
    }

    [Fact]
    public void A_loopback_endpoint_several_threads_share_is_loopback_to_every_one_of_them_on_first_asking()
    {
        // A Uri works out IsLoopback on first asking and makes its host visible before the flag, so threads that ask a
        // fresh shared instance at once can be told false (the live matrix's first clients, built from one endpoint, were
        // refused as plain http to another host). The check asks a copy of its own; each trial is a fresh instance.
        int threads = Math.Max(4, Environment.ProcessorCount), refused = 0;
        for (int trial = 0; trial < 500; trial++)
        {
            var endpoint = new Uri(trial % 2 == 0 ? "http://localhost:18080/api_jsonrpc.php" : "http://127.0.0.1:18080/api_jsonrpc.php");
            using var start = new Barrier(threads);
            Thread[] askers = [.. Enumerable.Range(0, threads).Select(_ => new Thread(() =>
            {
                start.SignalAndWait();
                if (!ZabbixClientOptions.AllowsCredentialsTo(endpoint, allowUnencrypted: false)) Interlocked.Increment(ref refused);
            }))];
            foreach (Thread asker in askers) asker.Start();
            foreach (Thread asker in askers) asker.Join();
        }

        Assert.Equal(0, refused);
    }

    [Fact]
    public void An_anonymous_server_may_speak_plain_http()
    {
        using var client = new ZabbixClient(new Uri("http://zbx.example/api_jsonrpc.php"), ZabbixCredential.Anonymous);

        Assert.NotNull(client.Transport);
    }

    [Fact]
    public void A_token_in_a_document_to_a_plain_http_endpoint_fails_validation()
    {
        var options = new ZabbixClientOptions { Endpoint = new Uri("http://zbx.example/api_jsonrpc.php"), ApiToken = "tok" };

        List<System.ComponentModel.DataAnnotations.ValidationResult> results = [.. options.Validate(new System.ComponentModel.DataAnnotations.ValidationContext(options))];

        Assert.Contains(results, result => result.MemberNames.Contains(nameof(ZabbixClientOptions.ApiToken)) && result.ErrorMessage!.Contains("in clear", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Code_that_takes_a_server_is_tested_with_a_derived_stand_in()
    {
        using ZabbixClient client = new StandIn();

        ZabbixValue value = await client.Hosts.ByName("web-01").Items.ByKey("agent.ping").GetLastAsync(TestContext.Current.CancellationToken);

        Assert.Equal("1", value.Value);
        Assert.Equal("stand-in", client.Name);
    }

    private sealed class StandIn : ZabbixClient
    {
        public override string Name => "stand-in";

        public override ZabbixHostClient Hosts { get; } = new StandInHosts();
    }

    private sealed class StandInHosts : ZabbixHostClient
    {
        public override ZabbixHostResource ByName(string name) => new StandInHost();
    }

    private sealed class StandInHost : ZabbixHostResource
    {
        public override ZabbixItemCollection Items { get; } = new StandInItems();
    }

    private sealed class StandInItems : ZabbixItemCollection
    {
        public override ZabbixHostItemResource ByKey(string key) => new StandInItem();
    }

    private sealed class StandInItem : ZabbixHostItemResource
    {
        public override Task<ZabbixValue> GetLastAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new ZabbixValue("web-01", "agent.ping", "1", DateTimeOffset.UnixEpoch));
    }

    [Fact]
    public async Task The_api_version_is_read_once_without_an_authorization_header_and_kept()
    {
        var api = new FakeZabbixApi().On("apiinfo.version", "\"7.0.31\"");
        var authorizations = new List<string?>();
        using var recording = new Recording(api.Handler(), authorizations);
        using Harness harness = TransportHarness.Build(recording);
        ZabbixClient client = harness.Provider.GetRequiredService<ZabbixClient>();

        Version first = await client.GetApiVersionAsync(TestContext.Current.CancellationToken);
        Version second = await client.GetApiVersionAsync(TestContext.Current.CancellationToken);

        Assert.Equal(new Version(7, 0, 31), first);
        Assert.Same(first, second);
        Assert.Single(api.Calls);
        Assert.Equal([null], authorizations);
        Assert.Contains(harness.Logs.GetSnapshot(), record => record.Id.Id == 4005);
    }

    [Fact]
    public async Task A_failed_version_read_is_not_kept()
    {
        int calls = 0;
        var api = new FakeZabbixApi().On("apiinfo.version", _ => ++calls == 1 ? "\"not a version\"" : "\"8.0.0\"");
        using Harness harness = TransportHarness.Build(api.Handler());
        ZabbixClient client = harness.Provider.GetRequiredService<ZabbixClient>();

        await Assert.ThrowsAsync<InvalidDataException>(() => client.GetApiVersionAsync(TestContext.Current.CancellationToken));

        Assert.Equal(new Version(8, 0, 0), await client.GetApiVersionAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task The_shared_version_read_is_aborted_at_the_server_only_when_its_last_waiter_stops_waiting()
    {
        var api = new FakeZabbixApi().On("apiinfo.version", "\"7.0.31\"");
        using var stalling = new Stalling(api.Handler());
        // A clock that never moves: no attempt timeout can be what aborts the request.
        using Harness harness = TransportHarness.Build(stalling, configure: services => services.AddSingleton<TimeProvider>(new Microsoft.Extensions.Time.Testing.FakeTimeProvider()));
        ZabbixClient client = harness.Provider.GetRequiredService<ZabbixClient>();
        using var first = new CancellationTokenSource();
        using var second = new CancellationTokenSource();

        Task<Version> one = client.GetApiVersionAsync(first.Token);
        Task<Version> two = client.GetApiVersionAsync(second.Token);
        CancellationToken request = await stalling.Arrived.Task.WaitAsync(TestContext.Current.CancellationToken);
        await first.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => one);
        bool abortedWhileOneStillWaited = request.IsCancellationRequested;               // a shared read outlives one waiter …
        await second.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => two);
        await stalling.Aborted.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);   // … and not the last one (a failsafe, not a pace)

        Assert.False(abortedWhileOneStillWaited);
        stalling.Pass = true;
        Assert.Equal(new Version(7, 0, 31), await client.GetApiVersionAsync(TestContext.Current.CancellationToken));   // an abandoned read is not kept
        // Nothing of the aborted read is still in flight, so the container disposes on a clock that never moves
        // (Polly's registry polls a pending execution on the container's clock). A failsafe, not a pace.
        await harness.Provider.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task An_endpoint_s_user_info_is_never_sent_logged_traced_or_handed_back()
    {
        // http://admin:<secret>@host must not reach the 4005 line or ZabbixClient.Endpoint whole. HttpClient never sends
        // a URI's user info, so the SDK keeps none: every endpoint it holds, logs or traces is the endpoint without it.
        const string Secret = "zbx-test-sdk-fix-URL-SECRET";
        var api = new FakeZabbixApi().On("apiinfo.version", "\"7.0.31\"");
        var requests = new List<HttpRequestMessage>();
        using var recording = new Capturing(api.Handler(), requests);
        using var spans = new System.Diagnostics.ActivityListener
        {
            ShouldListenTo = source => source.Name.StartsWith("Community.Zabbix", StringComparison.Ordinal),
            Sample = (ref System.Diagnostics.ActivityCreationOptions<System.Diagnostics.ActivityContext> _) => System.Diagnostics.ActivitySamplingResult.AllDataAndRecorded,
        };
        var tags = new System.Collections.Concurrent.ConcurrentBag<string>();
        spans.ActivityStopped = activity => { foreach (KeyValuePair<string, string?> tag in activity.Tags) tags.Add(tag.Value ?? string.Empty); };
        System.Diagnostics.ActivitySource.AddActivityListener(spans);
        using Harness harness = TransportHarness.Build(recording, configure: services =>
            services.Configure<ZabbixClientOptions>(options => options.Endpoint = new Uri($"https://admin:{Secret}@zbx.example/api_jsonrpc.php")));
        ZabbixClient client = harness.Provider.GetRequiredService<ZabbixClient>();

        await client.GetApiVersionAsync(TestContext.Current.CancellationToken);

        Assert.Equal("https://zbx.example/api_jsonrpc.php", client.Endpoint.AbsoluteUri);                      // Uri.Equals ignores user info
        HttpRequestMessage request = Assert.Single(requests);
        Assert.Equal(string.Empty, request.RequestUri!.UserInfo);
        Assert.Null(request.Headers.Authorization);
        Assert.DoesNotContain(harness.Logs.GetSnapshot(), record => record.Message.Contains(Secret, StringComparison.Ordinal)
            || (record.StructuredState?.Any(pair => pair.Value?.Contains(Secret, StringComparison.Ordinal) == true) ?? false));
        Assert.DoesNotContain(tags, tag => tag.Contains(Secret, StringComparison.Ordinal));
        Assert.DoesNotContain(Secret, client.Endpoint.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_frontend_s_user_info_is_never_kept_nor_echoed_in_a_refusal()
    {
        const string Secret = "zbx-test-frontend-SECRET";
        using ZabbixClient client = ZabbixClient.CreateBuilder().WithEndpoint("https://zbx.example/").WithToken("tok")
            .WithFrontend(new Uri($"https://admin:{Secret}@frontend.example/zabbix/")).Build();

        Assert.Equal("https://frontend.example/zabbix/", client.FrontendUri.AbsoluteUri);
        Assert.Empty(client.FrontendUri.UserInfo);
        InvalidOperationException refused = Assert.Throws<InvalidOperationException>(() => ZabbixClient.CreateBuilder().WithEndpoint("https://zbx.example/").WithToken("tok")
            .WithFrontend(new Uri($"ftp://admin:{Secret}@frontend.example/")).Build().Dispose());
        Assert.DoesNotContain(Secret, refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, Assert.Throws<ArgumentException>(() => new ZabbixFrontend(new Uri($"ftp://admin:{Secret}@frontend.example/"), new Version(7, 0))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_credential_given_as_an_instance_stays_the_caller_s_when_a_client_is_disposed()
    {
        // The DI guidelines: the container disposes what it creates, never an instance it was handed. One vault-backed
        // credential serves two clients, and disposing the first leaves the second working.
        using var vault = new DisposableCredential();
        var firstApi = new FakeZabbixApi().On("host.get", "[]");
        var secondApi = new FakeZabbixApi().On("host.get", "[]");
        ZabbixClient first = Built(firstApi.Handler(), vault);
        using ZabbixClient second = Built(secondApi.Handler(), vault);
        await first.Hosts.ListAsync(TestContext.Current.CancellationToken);

        await first.DisposeAsync();
        await second.Hosts.ListAsync(TestContext.Current.CancellationToken);

        Assert.Equal(0, vault.Disposals);
        Assert.Single(secondApi.ParamsOf("host.get"));
    }

    [Fact]
    public async Task A_client_disposed_synchronously_leaves_an_async_only_credential_alone()
    {
        await using var vault = new AsyncDisposableCredential();
        var api = new FakeZabbixApi();
        ZabbixClient client = Built(api.Handler(), vault);

#pragma warning disable CA1849 // the synchronous disposal is the path under test
        client.Dispose();                                                                         // a container that built it would throw here
#pragma warning restore CA1849

        Assert.Equal(0, vault.Disposals);
    }

    [Fact]
    public async Task A_disposed_client_s_api_clients_throw_object_disposed_before_anything_is_sent()
    {
        var api = new FakeZabbixApi().On("host.get", "[]");
        ZabbixClient client = Built(api.Handler(), new ZabbixApiTokenCredential("tok"));

        await client.DisposeAsync();

        ObjectDisposedException disposed = await Assert.ThrowsAsync<ObjectDisposedException>(() => client.Hosts.ListAsync(TestContext.Current.CancellationToken));
        Assert.Equal(typeof(ZabbixClient).FullName, disposed.ObjectName);
        Assert.Empty(api.Calls);
    }

    [Fact]
    public async Task The_shared_version_read_starts_its_request_outside_the_client_s_lock()
    {
        // The request's synchronous start runs unknown code (activity listeners, logger providers, a caller's handlers),
        // which must not run under the lock every version waiter, IsShared and Dispose take. 4000 is logged there.
        var api = new FakeZabbixApi().On("apiinfo.version", "\"7.0.31\"");
        ZabbixClient? client = null;
        bool? heldWhileStarting = null;
        using var probe = new OnEvent(4000, () => heldWhileStarting ??= client is not null && GateOf(client).IsHeldByCurrentThread);
        using Harness harness = TransportHarness.Build(api.Handler(), configure: services => services.AddSingleton<ILoggerProvider>(probe));
        client = harness.Provider.GetRequiredService<ZabbixClient>();

        await client.GetApiVersionAsync(TestContext.Current.CancellationToken);

        Assert.False(heldWhileStarting);
    }

    private static System.Threading.Lock GateOf(ZabbixClient client)
        => (System.Threading.Lock)typeof(ZabbixClient).GetField("_gate", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(client)!;

    private static ZabbixClient Built(HttpMessageHandler api, ZabbixCredential credential) => ZabbixClient.CreateBuilder()
        .WithEndpoint("https://zbx.example/api_jsonrpc.php")
        .WithCredential(credential)
        .ConfigureHttpClientBuilder(http => http.ConfigurePrimaryHttpMessageHandler(() => api))
        .Build();

    private sealed class DisposableCredential : ZabbixCredential, IDisposable
    {
        public int Disposals { get; private set; }

        public override ValueTask<string?> GetTokenAsync(ZabbixTokenRequestContext context, CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(Disposals > 0, this);
            return ValueTask.FromResult<string?>("vault-token");
        }

        public void Dispose() => Disposals++;
    }

    private sealed class AsyncDisposableCredential : ZabbixCredential, IAsyncDisposable
    {
        public int Disposals { get; private set; }

        public override ValueTask<string?> GetTokenAsync(ZabbixTokenRequestContext context, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<string?>("vault-token");

        public ValueTask DisposeAsync()
        {
            Disposals++;
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>Runs <paramref name="action"/> on the thread that logs event <paramref name="id"/>, as a logger provider's code runs.</summary>
    private sealed class OnEvent(int id, Action action) : ILoggerProvider, ILogger
    {
        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (eventId.Id == id) action();
        }

        public void Dispose()
        {
        }
    }

    private sealed class Capturing(HttpMessageHandler inner, List<HttpRequestMessage> requests) : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (requests) requests.Add(request);
            return base.SendAsync(request, cancellationToken);
        }
    }

    private sealed class Stalling(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        public TaskCompletionSource<CancellationToken> Arrived { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Aborted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public volatile bool Pass;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Pass) return await base.SendAsync(request, cancellationToken);
            // Aborted is set where the abort is seen. A registration beside the delay's could be disposed before it ran: the
            // delay's own callback, registered later, runs first and can unwind this method on the cancelling thread.
            Arrived.TrySetResult(cancellationToken);
            try { await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken); }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { Aborted.TrySetResult(); throw; }
            throw new InvalidOperationException("unreachable");
        }
    }

    private sealed class Recording(HttpMessageHandler inner, List<string?> authorizations) : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            authorizations.Add(request.Headers.Authorization?.ToString());
            return base.SendAsync(request, cancellationToken);
        }
    }
}
