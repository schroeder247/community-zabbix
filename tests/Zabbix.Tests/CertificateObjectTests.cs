// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading.Channels;
using Community.Zabbix.Protocol;
using Microsoft.Extensions.Logging.Abstractions;

namespace Community.Zabbix.Tests;

/// <summary>
/// A certificate given as an <see cref="X509Certificate2"/>, with the authorities to trust as certificates, protects a
/// connection as the PEM files do, on both ends: <see cref="System.Net.Security.SslStream"/> presents it and holds the peer
/// to the roots as the only trust anchor. The application keeps owning what it gave: disposing what used the certificate
/// releases only the copies the connection made.
/// </summary>
public sealed class CertificateObjectTests : IDisposable
{
    private readonly List<IDisposable> _held = [];                                        // the keys and certificates a test's PKI made

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2213:Disposable fields should be disposed", Justification = "Disposed through _held, with every key and certificate the test's PKI made.")]
    private readonly X509Certificate2 _authority;
    private readonly X509Certificate2Collection _roots;

    public CertificateObjectTests()
    {
        _authority = Authority("CN=Object CA");
        _roots = [Held(X509CertificateLoader.LoadCertificate(_authority.RawData))];        // the anchor without its key, as an application holds one
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        foreach (IDisposable held in Enumerable.Reverse(_held)) held.Dispose();
    }

    private T Held<T>(T disposable)
        where T : IDisposable
    {
        _held.Add(disposable);
        return disposable;
    }

    private X509Certificate2 Authority(string name)
    {
        RSA key = Held(RSA.Create(2048));
        var request = new CertificateRequest(name, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        return Held(request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1)));
    }

    // A certificate the authority issued, with its private key in memory: what an application gets from a vault.
    private X509Certificate2 Issue(X509Certificate2 authority, string subject, bool serverAuth, byte serial)
    {
        RSA key = Held(RSA.Create(2048));
        var request = new CertificateRequest(subject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(authority, true, false));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([serverAuth ? new Oid("1.3.6.1.5.5.7.3.1") : new Oid("1.3.6.1.5.5.7.3.2")], false));
        using X509Certificate2 issued = request.Create(authority, authority.NotBefore, authority.NotAfter, [serial, 7, 7]);   // the CA's own dates
        return Held(issued.CopyWithPrivateKey(key));
    }

    // Certificate mode with the certificate and the roots as objects, as a builder's WithCertificate writes them.
    private ZabbixTlsOptions Objects(X509Certificate2 certificate, X509Certificate2Collection? roots = null)
    {
        var tls = new ZabbixTlsOptions { Mode = ZabbixTlsConnectMode.Certificate };
        tls.SetCertificate(certificate);
        tls.SetTrustedRoots(roots ?? _roots);
        return tls;
    }

    /// <summary>A certificate-mode server on loopback that echoes one frame.</summary>
    private static (ZabbixServerNode Node, Task Served) Serve(ZabbixTlsOptions words)
    {
        var port = new StrongBox<int>();
        Task served = ServeAsync(port, words);                                              // bound before its first await
        return (new ZabbixServerNode("127.0.0.1", port.Value), served);
    }

    private static async Task ServeAsync(StrongBox<int> port, ZabbixTlsOptions words)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        port.Value = ((IPEndPoint)listener.LocalEndpoint).Port;
        try
        {
            using TcpClient client = await listener.AcceptTcpClientAsync();
            using ZabbixCertificateTrust trust = ZabbixCertificateTrust.Load(words, TimeProvider.System);
            await using Stream secured = await ZabbixTls.WrapServerAsync(client.GetStream(), trust, "client", NullLogger.Instance);
            ReadOnlyMemory<byte> request = await ZabbixHeader.ReadAsync(secured);
            await ZabbixHeader.WriteAsync(secured, request);
        }
        catch (Exception failure) when (failure is AuthenticationException or IOException or InvalidDataException) { }
    }

    [Fact]
    public async Task A_certificate_object_completes_a_handshake_as_the_client_and_as_the_server()
    {
        X509Certificate2 server = Issue(_authority, "CN=Zabbix server", serverAuth: true, serial: 1);
        X509Certificate2 client = Issue(_authority, "CN=Zabbix agent", serverAuth: false, serial: 2);
        (ZabbixServerNode node, Task served) = Serve(Objects(server));

        ReadOnlyMemory<byte> echo = await ZabbixFrames.Connect(node, new ZabbixConnectionOptions { Tls = Objects(client) })("hello"u8.ToArray(), Cancel);

        Assert.Equal("hello", Encoding.UTF8.GetString(echo.Span));
        await served;
    }

    [Fact]
    public async Task A_peer_outside_the_trusted_roots_is_refused_as_a_ca_file_refuses_it()
    {
        X509Certificate2 stranger = Authority("CN=Another CA");
        X509Certificate2 server = Issue(stranger, "CN=Zabbix server", serverAuth: true, serial: 3);
        X509Certificate2 client = Issue(_authority, "CN=Zabbix agent", serverAuth: false, serial: 4);
        (ZabbixServerNode node, Task served) = Serve(Objects(server, [Held(X509CertificateLoader.LoadCertificate(stranger.RawData)), .. _roots]));

        await Assert.ThrowsAsync<AuthenticationException>(async () => await ZabbixFrames.Connect(node, new ZabbixConnectionOptions { Tls = Objects(client) })("hello"u8.ToArray(), Cancel));
        await served;
    }

    [Fact]
    public async Task A_wire_client_built_with_a_certificate_object_sends_to_a_listener_that_presents_one()
    {
        X509Certificate2 server = Issue(_authority, "CN=Zabbix server", serverAuth: true, serial: 5);
        X509Certificate2 client = Issue(_authority, "CN=Zabbix agent", serverAuth: false, serial: 6);
        Channel<ZabbixValue> trapped = Channel.CreateUnbounded<ZabbixValue>();
        await using ZabbixListener listener = ZabbixListener.CreateBuilder()
            .Listen(new IPEndPoint(IPAddress.Loopback, 0))
            .AllowPeer(IPAddress.Loopback)
            .Configure(o =>
            {
                o.TlsAccept = ZabbixTlsAcceptModes.Certificate;
                o.Tls = new ZabbixTlsOptions { PeerCertificateSubject = "CN=Zabbix agent" };
                o.Tls.SetCertificate(server);
                o.Tls.SetTrustedRoots(_roots);
            })
            .OnRequest(new ZabbixTrapper(trapped.Writer).Handler)
            .Build();
        await listener.OnStartingAsync(Cancel);
        await listener.StartAsync(Cancel);
        using ZabbixWireClient wire = ZabbixWireClient.CreateBuilder()
            .WithServer(new DnsEndPoint("127.0.0.1", ((IPEndPoint)listener.LocalEndPoints[0]!).Port))
            .WithCertificate(client, _roots)
            .WithPeerCertificateSubject("CN=Zabbix server")
            .Build();

        ZabbixSenderResponse sent = await wire.SendAsync("web-01", new ZabbixItemKey<long>("app.requests"), 42, Cancel);

        Assert.Equal(1, sent.Processed);
        Assert.Equal("42", (await trapped.Reader.ReadAsync(Cancel)).Value);
        Assert.NotNull(listener.CertificateTrust);                                             // the listener presented the object
    }

    [Fact]
    public async Task Disposing_what_presented_a_certificate_object_leaves_the_application_s_certificate_and_roots_usable()
    {
        X509Certificate2 client = Issue(_authority, "CN=Zabbix agent", serverAuth: false, serial: 7);
        var wire = ZabbixWireClient.CreateBuilder().WithServer(new DnsEndPoint("127.0.0.1", FramesTests.ClosedPort())).WithCertificate(client, _roots)
            .ConfigureResilience(resilience => resilience.Request.Retry.Delay = TimeSpan.Zero).Build();
        await Assert.ThrowsAsync<SocketException>(() => wire.PingAsync(Cancel));               // the first request read the certificate
        ZabbixCertificateTrust trust = Assert.Single(wire.Links).Trust!;
        Assert.False(trust.IsReleased);

        await wire.DisposeAsync();

        Assert.True(trust.IsReleased);                                                         // the copies it made
        Assert.NotEqual(IntPtr.Zero, client.Handle);                                           // and none of what the application gave
        using (RSA? key = client.GetRSAPrivateKey()) Assert.NotNull(key);
        Assert.All(_roots, root => Assert.NotEqual(IntPtr.Zero, root.Handle));
    }
}
