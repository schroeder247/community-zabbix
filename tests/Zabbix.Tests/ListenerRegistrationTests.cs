// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Community.Zabbix.Tests;

/// <summary>
/// A listener registered in an application's host (<c>AddZabbixListener</c>): one keyed listener per name, shared by
/// whoever resolves it, built from its options and its <c>OnRequest</c>, which the host binds at start and releases at
/// stop. And the connection verbs on a listener's and a passive agent's builders (ADR 0013, section 1), which set what the
/// listener presents and accepts, as a passive proxy's set its trapper.
/// </summary>
public sealed class ListenerRegistrationTests : IDisposable
{
    private const string Hex = "0123456789abcdef0123456789abcdef";
    private static readonly byte[] Key = Convert.FromHexString(Hex);
    private readonly RSA _key = RSA.Create(2048);
    private readonly X509Certificate2 _certificate;

    public ListenerRegistrationTests()
    {
        var request = new CertificateRequest("CN=Zabbix listener", _key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        _certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _certificate.Dispose();
        _key.Dispose();
    }

    [Fact]
    public async Task A_registered_listener_is_one_shared_keyed_service_that_the_host_binds_and_releases()
    {
        Channel<ZabbixValue> values = Channel.CreateUnbounded<ZabbixValue>();
        var services = new ServiceCollection();
        services.AddZabbixListener("intake")
            .Listen(new IPEndPoint(IPAddress.Loopback, 0))
            .AllowPeer(IPAddress.Loopback)
            .OnRequest(new ZabbixTrapper(values.Writer).Handler);
        await using ServiceProvider provider = services.BuildValidated();
        ZabbixListener listener = provider.GetRequiredKeyedService<ZabbixListener>("intake");
        var hosted = (IHostedLifecycleService)Assert.Single(provider.GetServices<IHostedService>());

        Assert.Same(listener, provider.GetRequiredKeyedService<ZabbixListener>("intake"));
        Assert.Same(listener, hosted);
        await hosted.StartingAsync(Ct);
        await hosted.StartAsync(Ct);
        await hosted.StartedAsync(Ct);
        await listener.DisposeAsync();                                                      // the container's: a caller's dispose leaves it running
        var bound = (IPEndPoint)listener.LocalEndPoints[0]!;
        using (var sender = new ZabbixSender(bound.Address.ToString(), bound.Port))
            Assert.Equal(1, (await sender.SendAsync([new ZabbixValue("web-01", "app.requests", "42", DateTimeOffset.UnixEpoch)], Ct)).Processed);
        await hosted.StoppingAsync(Ct);
        await hosted.StopAsync(Ct);
        await hosted.StoppedAsync(Ct);

        Assert.True(values.Reader.TryRead(out ZabbixValue? taken));
        Assert.Equal("42", taken.Value);
        Assert.Empty(listener.LocalEndPoints);                                                  // the port is released
    }

    private sealed class Intake(Channel<ZabbixValue> values) : IAsyncDisposable
    {
        public static int Disposed;

        public ZabbixTrapper Trapper { get; } = new(values.Writer);

        public ValueTask DisposeAsync()
        {
            Interlocked.Increment(ref Disposed);
            return ValueTask.CompletedTask;
        }
    }

    [Fact]
    public async Task A_request_handler_takes_its_service_from_a_scope_per_request()
    {
        Channel<ZabbixValue> values = Channel.CreateUnbounded<ZabbixValue>();
        int disposedBefore = Volatile.Read(ref Intake.Disposed);
        var services = new ServiceCollection();
        services.AddScoped(_ => new Intake(values));
        services.AddZabbixListener("intake")
            .Listen(new IPEndPoint(IPAddress.Loopback, 0))
            .AllowPeer(IPAddress.Loopback)
            .OnRequest((Intake intake, ZabbixRequest request, CancellationToken cancellationToken) => intake.Trapper.Handler(request, cancellationToken));
        await using ServiceProvider provider = services.BuildValidated();
        ZabbixListener listener = provider.GetRequiredKeyedService<ZabbixListener>("intake");
        var hosted = (IHostedLifecycleService)Assert.Single(provider.GetServices<IHostedService>());
        await hosted.StartingAsync(Ct);
        await hosted.StartAsync(Ct);
        var bound = (IPEndPoint)listener.LocalEndPoints[0]!;
        using (var sender = new ZabbixSender(bound.Address.ToString(), bound.Port))
        {
            Assert.Equal(1, (await sender.SendAsync([new ZabbixValue("web-01", "app.requests", "1", DateTimeOffset.UnixEpoch)], Ct)).Processed);
            Assert.Equal(1, (await sender.SendAsync([new ZabbixValue("web-01", "app.requests", "2", DateTimeOffset.UnixEpoch)], Ct)).Processed);
        }
        await hosted.StopAsync(Ct);

        Assert.Equal(2, Volatile.Read(ref Intake.Disposed) - disposedBefore);                     // a scope per request, ended with it
        Assert.Equal(2, values.Reader.Count);
    }

    [Fact]
    public void A_request_handler_s_service_the_container_lacks_is_refused_naming_it_and_OnRequest()
    {
        var services = new ServiceCollection();
        services.AddZabbixListener("intake").Listen(IPAddress.Any, 0).AllowPeer(IPAddress.Loopback)
            .OnRequest((Intake intake, ZabbixRequest request, CancellationToken cancellationToken) => intake.Trapper.Handler(request, cancellationToken));
        using ServiceProvider provider = services.BuildServiceProvider();

        InvalidOperationException refused = Assert.ThrowsAny<InvalidOperationException>(() => provider.GetRequiredKeyedService<ZabbixListener>("intake"));

        Assert.Contains(nameof(Intake), refused.Message, StringComparison.Ordinal);
        Assert.Contains("OnRequest", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_registered_listener_without_OnRequest_says_what_to_set_when_it_is_resolved()
    {
        var services = new ServiceCollection();
        services.AddZabbixListener("bare").Listen(IPAddress.Any, 0).AllowPeer(IPAddress.Loopback);
        using ServiceProvider provider = services.BuildValidated();

        InvalidOperationException refused = Assert.Throws<InvalidOperationException>(() => provider.GetRequiredKeyedService<ZabbixListener>("bare"));

        Assert.Contains("OnRequest", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Registering_a_name_again_sets_up_the_same_listener_and_another_name_is_another_listener()
    {
        Channel<ZabbixValue> values = Channel.CreateUnbounded<ZabbixValue>();
        var services = new ServiceCollection();
        services.AddZabbixListener("intake").Listen(IPAddress.Any, 10071).OnRequest(new ZabbixTrapper(values.Writer).Handler);
        services.AddZabbixListener("intake").AllowPeer(IPAddress.Loopback);
        services.AddZabbixListener("audit").Listen(IPAddress.Any, 10072).AllowPeer(IPAddress.Loopback).OnRequest(new ZabbixTrapper(values.Writer).Handler);
        using ServiceProvider provider = services.BuildValidated();
        IOptionsMonitor<ZabbixListenerOptions> options = provider.GetRequiredService<IOptionsMonitor<ZabbixListenerOptions>>();

        Assert.Equal(2, services.Count(descriptor => descriptor.IsKeyedService && descriptor.ServiceType == typeof(ZabbixListener)));
        Assert.Equal(2, provider.GetServices<IHostedService>().Count());
        Assert.Equal(10071, Assert.Single(options.Get("intake").GetEndPoints()).Port);
        Assert.Equal(["127.0.0.1"], options.Get("intake").AllowedPeers);
        Assert.Equal(10072, Assert.Single(options.Get("audit").GetEndPoints()).Port);
        Assert.NotSame(provider.GetRequiredKeyedService<ZabbixListener>("intake"), provider.GetRequiredKeyedService<ZabbixListener>("audit"));
    }

    // The verbs, generic over the capability, as ConnectionBuilderTests chains them on every other builder.
    private static TBuilder Connect<TBuilder>(TBuilder builder)
        where TBuilder : IZabbixConnectionBuilder
        => builder.WithPsk("edge", Key).WithTimeout(TimeSpan.FromSeconds(5)).WithCompression();

    private void AssertAccepting(ZabbixListenerOptions listener)
    {
        Assert.Equal(("edge", Hex), (listener.Tls?.PskIdentity, listener.Tls?.Psk));
        Assert.Equal((TimeSpan.FromSeconds(5), true), (listener.Timeout, listener.Compress));
        Assert.Equal(ZabbixTlsAcceptModes.Psk | ZabbixTlsAcceptModes.Certificate, listener.TlsAccept);   // the kinds the credentials allow
        Assert.Same(_certificate, listener.Tls!.GetCertificate());
    }

    [Fact]
    public void A_listener_s_builders_take_the_connection_verbs_which_set_what_it_presents_and_accepts()
    {
        ZabbixListenerBuilder own = Connect(ZabbixListener.CreateBuilder()).AllowPeer(IPAddress.Loopback).WithCertificate(_certificate, [_certificate]);
        var services = new ServiceCollection();
        Connect(services.AddZabbixListener("edge")).AllowPeer(IPAddress.Loopback).WithCertificate(_certificate, [_certificate]);
        using ServiceProvider ownServices = own.Services.BuildServiceProvider();
        using ServiceProvider provider = services.BuildValidated();

        AssertAccepting(ownServices.GetRequiredService<IOptionsMonitor<ZabbixListenerOptions>>().Get(own.Name));
        AssertAccepting(provider.GetRequiredService<IOptionsMonitor<ZabbixListenerOptions>>().Get("edge"));
    }

    [Fact]
    public async Task A_passive_agent_s_builders_take_the_connection_verbs_which_set_its_listener()
    {
        await using ZabbixPassiveAgent built = Connect(ZabbixPassiveAgent.CreateBuilder("edge-01")).AllowPeer(IPAddress.Loopback)
            .WithCertificate(_certificate, [_certificate]).Build();
        var services = new ServiceCollection();
        Connect(services.AddZabbixPassiveAgent("edge-01")).AllowPeer(IPAddress.Loopback).WithCertificate(_certificate, [_certificate]);
        await using ServiceProvider provider = services.BuildValidated();

        AssertAccepting(built.Options);
        AssertAccepting(provider.GetRequiredService<IOptionsMonitor<ZabbixPassiveAgentOptions>>().Get("edge-01"));
    }
}
