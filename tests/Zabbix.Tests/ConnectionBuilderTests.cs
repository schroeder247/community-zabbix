// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Community.Zabbix.Tests;

/// <summary>
/// The connection verbs are written once, over <see cref="IZabbixConnectionBuilder"/> (ADR 0013, section 1), and every
/// builder of a component that speaks to a server has them: the wire client's, the push and active agents', and the active
/// and passive proxies', on a container of their own and on an application's. A component that connects keeps what they
/// set in its options' connection, and a passive proxy, whose server connects to it, in its trapper.
/// </summary>
public sealed class ConnectionBuilderTests : IDisposable
{
    private const string Hex = "0123456789abcdef0123456789abcdef";
    private static readonly byte[] Key = Convert.FromHexString(Hex);
    private readonly RSA _key = RSA.Create(2048);
    private readonly X509Certificate2 _certificate;

    public ConnectionBuilderTests()
    {
        var request = new CertificateRequest("CN=Zabbix agent", _key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        _certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
    }

    public void Dispose()
    {
        _certificate.Dispose();
        _key.Dispose();
    }

    // The verbs, generic over the capability: a chain on any builder keeps the builder's own type.
    private static TBuilder Connect<TBuilder>(TBuilder builder)
        where TBuilder : IZabbixConnectionBuilder
        => builder.WithPsk("edge", Key).WithTimeout(TimeSpan.FromSeconds(5)).WithCompression();

    private static void AssertConnected(ZabbixConnectionOptions connection)
    {
        Assert.Equal((ZabbixTlsConnectMode.Psk, "edge", Hex), (connection.Tls?.Mode, connection.Tls?.PskIdentity, connection.Tls?.Psk));
        Assert.Equal((TimeSpan.FromSeconds(5), true), (connection.Timeout, connection.Compress));
    }

    [Fact]
    public void A_wire_client_s_builders_take_the_connection_verbs()
    {
        using ZabbixWireClient built = Connect(ZabbixWireClient.CreateBuilder()).WithServer("zbx-1").Build();
        var services = new ServiceCollection();
        Connect(services.AddZabbixWireClient("prod")).WithServer("zbx-1");
        using ServiceProvider provider = services.BuildValidated();

        AssertConnected(built.Options.Connection);
        AssertConnected(provider.GetRequiredKeyedService<ZabbixWireClient>("prod").Options.Connection);
    }

    [Fact]
    public void An_agent_s_builders_take_the_connection_verbs()
    {
        using ZabbixPushAgent push = Connect(ZabbixPushAgent.CreateBuilder("edge-01")).AddServerActive("zbx-1").Build();
        using ZabbixActiveAgent active = Connect(ZabbixActiveAgent.CreateBuilder("edge-01")).AddServerActive("zbx-1").Build();
        var services = new ServiceCollection();
        Connect(services.AddZabbixPushAgent("push")).AddServerActive("zbx-1");
        Connect(services.AddZabbixActiveAgent("active")).AddServerActive("zbx-1");
        using ServiceProvider provider = services.BuildValidated();

        AssertConnected(push.Options.Connection);
        AssertConnected(active.Options.Connection);
        AssertConnected(provider.GetRequiredService<IOptionsMonitor<ZabbixPushAgentOptions>>().Get("push").Connection);
        AssertConnected(provider.GetRequiredService<IOptionsMonitor<ZabbixActiveAgentOptions>>().Get("active").Connection);
    }

    [Fact]
    public void An_active_proxy_connects_to_its_server_as_the_connection_verbs_say()
    {
        using ZabbixActiveProxy built = Connect(ZabbixActiveProxy.CreateBuilder("proxy-01")).WithServer("zbx-1").AllowPeer(IPAddress.Loopback).Build();
        var services = new ServiceCollection();
        Connect(services.AddZabbixActiveProxy("proxy-01")).WithServer("zbx-1").AllowPeer(IPAddress.Loopback);
        using ServiceProvider provider = services.BuildValidated();

        Assert.All([built.Options, provider.GetRequiredKeyedService<ZabbixActiveProxy>("proxy-01").Options], options =>
        {
            AssertConnected(options.Connection);
            Assert.Equal(ZabbixTlsAcceptModes.Unencrypted, options.Trapper.TlsAccept);          // its trapper's keys are AllowPsk's
        });
    }

    [Fact]
    public void A_passive_proxy_s_connection_verbs_set_the_trapper_its_server_connects_to()
    {
        using ZabbixPassiveProxy built = Connect(ZabbixPassiveProxy.CreateBuilder("proxy-dmz")).WithVersion("7.4").AllowPeer(IPAddress.Loopback).Build();
        var services = new ServiceCollection();
        Connect(services.AddZabbixPassiveProxy("proxy-dmz")).WithVersion("7.4").AllowPeer(IPAddress.Loopback)
            .WithCertificate(_certificate, [_certificate]);                                    // a second kind, beside the key
        using ServiceProvider provider = services.BuildValidated();
        ZabbixProxyOptions hosted = provider.GetRequiredKeyedService<ZabbixPassiveProxy>("proxy-dmz").Options;

        Assert.All([built.Options, hosted], options =>
        {
            ZabbixListenerOptions trapper = options.Trapper;
            Assert.Equal((ZabbixTlsConnectMode.Unencrypted, "edge", Hex), (trapper.Tls?.Mode, trapper.Tls?.PskIdentity, trapper.Tls?.Psk));
            Assert.Equal((TimeSpan.FromSeconds(5), true), (trapper.Timeout, trapper.Compress));
            Assert.Null(options.Connection.Tls);                                               // a passive proxy connects nowhere
        });
        Assert.Equal(ZabbixTlsAcceptModes.Psk, built.Options.Trapper.TlsAccept);                 // in place of unencrypted, its default
        Assert.Equal(ZabbixTlsAcceptModes.Psk | ZabbixTlsAcceptModes.Certificate, hosted.Trapper.TlsAccept);
        Assert.Same(_certificate, hosted.Trapper.Tls!.GetCertificate());
    }

    [Fact]
    public void With_certificate_takes_the_files_or_a_certificate_object_and_keeps_the_pins()
    {
        X509Certificate2Collection roots = [_certificate];
        using ZabbixWireClient files = ZabbixWireClient.CreateBuilder()
            .WithPeerCertificateSubject("CN=zabbix-server")
            .WithCertificate("c.pem", "k.pem", "ca.pem")
            .WithPeerCertificateIssuer("CN=Zabbix CA")
            .Build();
        using ZabbixWireClient given = ZabbixWireClient.CreateBuilder()
            .WithCertificate("c.pem", "k.pem", "ca.pem")
            .WithPeerCertificateSubject("CN=zabbix-server")
            .WithCertificate(_certificate, roots)
            .Build();
        using ZabbixWireClient kept = ZabbixWireClient.CreateBuilder()
            .Configure(o => o.Connection.Tls = new ZabbixTlsOptions { Mode = ZabbixTlsConnectMode.Certificate, CaFile = "ca.pem" })
            .WithCertificate(_certificate)
            .Build();

        ZabbixTlsOptions fromFiles = files.Options.Connection.Tls!;
        Assert.Equal((ZabbixTlsConnectMode.Certificate, "c.pem", "k.pem", "ca.pem"), (fromFiles.Mode, fromFiles.CertificateFile, fromFiles.KeyFile, fromFiles.CaFile));
        Assert.Equal(("CN=Zabbix CA", "CN=zabbix-server"), (fromFiles.PeerCertificateIssuer, fromFiles.PeerCertificateSubject));   // set before and after
        ZabbixTlsOptions fromObject = given.Options.Connection.Tls!;
        Assert.Same(_certificate, fromObject.GetCertificate());
        Assert.Same(roots, fromObject.GetTrustedRoots());
        Assert.Equal((null, null, null, "CN=zabbix-server"), (fromObject.CertificateFile, fromObject.KeyFile, fromObject.CaFile, fromObject.PeerCertificateSubject));
        ZabbixTlsOptions fromHeld = kept.Options.Connection.Tls!;
        Assert.Equal("ca.pem", fromHeld.CaFile);                                                // no roots given: the anchor held stays
        Assert.Same(_certificate, fromHeld.GetCertificate());
    }

    [Fact]
    public void A_later_with_psk_replaces_certificates_and_a_later_with_certificate_the_key()
    {
        using ZabbixWireClient psk = ZabbixWireClient.CreateBuilder().WithCertificate("c.pem", "k.pem", "ca.pem").WithPsk("edge", Key).Build();
        using ZabbixWireClient certificate = ZabbixWireClient.CreateBuilder().WithPsk("edge", Key).WithCertificate("c.pem", "k.pem", "ca.pem").Build();

        Assert.Equal((ZabbixTlsConnectMode.Psk, null), (psk.Options.Connection.Tls!.Mode, psk.Options.Connection.Tls.CertificateFile));
        Assert.Equal((ZabbixTlsConnectMode.Certificate, null), (certificate.Options.Connection.Tls!.Mode, certificate.Options.Connection.Tls.Psk));
    }

    [Fact]
    public void With_psk_without_an_identity_presents_the_components_name_and_a_listener_refuses_its_own_identity_allowed_with_another_key()
    {
        byte[] key = Convert.FromHexString("0123456789abcdef0123456789abcdef");
        byte[] other = Convert.FromHexString("fedcba9876543210fedcba9876543210");

        using ZabbixPassiveProxy named = ZabbixPassiveProxy.CreateBuilder("dmz-proxy").WithVersion("7.4").AllowPeer(IPAddress.Loopback).WithPsk(key).AllowPsk("web-01", other).Build();
        using ZabbixPassiveProxy same = ZabbixPassiveProxy.CreateBuilder("dmz-proxy").WithVersion("7.4").AllowPeer(IPAddress.Loopback).WithPsk(key).AllowPsk("dmz-proxy", key).Build();
        Exception shadowed = Assert.ThrowsAny<Exception>(() => ZabbixPassiveProxy.CreateBuilder("dmz-proxy").WithVersion("7.4").AllowPeer(IPAddress.Loopback)
            .WithPsk(key).AllowPsk("dmz-proxy", other).Build().Dispose());

        Assert.Equal("dmz-proxy", named.Options.Trapper.Tls!.PskIdentity);
        Assert.Equal("key", Assert.Throws<ArgumentException>(() => ZabbixWireClient.CreateBuilder().WithPsk(key)).ParamName);   // the unnamed client has no name
        Assert.Contains("Give each its own identity", shadowed.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_verbs_refuse_what_no_connection_could_use_where_it_is_passed()
    {
        using X509Certificate2 bare = X509CertificateLoader.LoadCertificate(_certificate.RawData);   // the certificate without its key

        Assert.Equal("certificate", Assert.Throws<ArgumentException>(() => ZabbixActiveAgent.CreateBuilder("edge").WithCertificate(bare)).ParamName);
        Assert.Equal("trustedRoots", Assert.Throws<ArgumentException>(() => ZabbixPushAgent.CreateBuilder("edge").WithCertificate(_certificate, [])).ParamName);
        Assert.Equal("key", Assert.Throws<ArgumentException>(() => ZabbixPassiveProxy.CreateBuilder("proxy-dmz").WithPsk("proxy-dmz", new byte[15])).ParamName);
        Assert.Throws<ArgumentException>(() => ZabbixActiveProxy.CreateBuilder("proxy-01").WithPeerCertificateIssuer(" "));
        Assert.Throws<ArgumentNullException>(() => ZabbixWireClient.CreateBuilder().WithCertificate((X509Certificate2)null!));
    }

    [Fact]
    public void Settings_that_no_connection_could_use_fail_the_build_with_what_to_set()
    {
        // A pin belongs beside certificates, and a certificate object needs an anchor: the roots, or a CA file.
        InvalidOperationException pinned = Assert.Throws<InvalidOperationException>(() => ZabbixWireClient.CreateBuilder().WithPsk("edge", Key).WithPeerCertificateIssuer("CN=Zabbix CA").Build());
        InvalidOperationException anchorless = Assert.Throws<InvalidOperationException>(() => ZabbixWireClient.CreateBuilder().WithCertificate(_certificate).Build());

        Assert.Contains("certificate mode", pinned.Message, StringComparison.Ordinal);
        Assert.Contains("CaFile, or the authorities WithCertificate gives", anchorless.Message, StringComparison.Ordinal);
    }
}
