// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Community.Zabbix.PowerShell.Commands;
using Community.Zabbix.Protocol;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// Certificate mode reads a private key and certificates from the TLS files into the connection a wire command opens:
/// a link (<see cref="ZabbixWireLinks.Open"/>), or the one a wire client it builds composes (<see cref="ZabbixWireLinks.OpenClient"/>).
/// Every command disposes it when its call ends, and an active proxy session when it stops, so the key's handle is
/// released then rather than when the collector gets to it. Each test reads the certificate handles themselves
/// (<see cref="ZabbixCertificateTrust.IsReleased"/>) of the connection the command opened to a port of its own, where
/// nothing listens, through the link or the client the module announces on its diagnostic listener.
/// </summary>
public sealed class WireTrustReleaseTests : IDisposable, IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>
{
    private readonly string _directory = Directory.CreateTempSubdirectory("zbx-trust-ps-").FullName;
    private readonly string _certificate;
    private readonly int _port = ClosedPort();
    private readonly ConcurrentQueue<ZabbixWireLink> _opened = new();
    private readonly ConcurrentQueue<ZabbixWireClient> _clients = new();
    private readonly ConcurrentBag<IDisposable> _subscriptions = [];

    public WireTrustReleaseTests()
    {
        using ECDsa caKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var authority = new CertificateRequest("CN=zbx-trust-ca, O=Zabbix tests", caKey, HashAlgorithmName.SHA256);
        authority.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        authority.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
        using X509Certificate2 ca = authority.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=zbx-trust-client, O=Zabbix tests", key, HashAlgorithmName.SHA256);
        using X509Certificate2 leaf = request.Create(ca, ca.NotBefore, ca.NotAfter, [1, 2, 3]);
        _certificate = $"-Certificate '{Write("client.crt", leaf.ExportCertificatePem())}' -CertificateKey '{Write("client.key", key.ExportPkcs8PrivateKeyPem())}'"
            + $" -CertificateAuthority '{Write("ca.crt", ca.ExportCertificatePem())}'";
        _subscriptions.Add(DiagnosticListener.AllListeners.Subscribe(this));
    }

    public void Dispose()
    {
        foreach (IDisposable subscription in _subscriptions) subscription.Dispose();
        Directory.Delete(_directory, recursive: true);
    }

    void IObserver<DiagnosticListener>.OnNext(DiagnosticListener value)
    {
        if (value.Name == ZabbixWireLinks.DiagnosticName) _subscriptions.Add(value.Subscribe(this));
    }

    void IObserver<KeyValuePair<string, object?>>.OnNext(KeyValuePair<string, object?> value)
    {
        if (value is { Key: ZabbixWireLinks.LinkOpened, Value: ZabbixWireLink link }) _opened.Enqueue(link);
        else if (value is { Key: ZabbixWireLinks.ClientOpened, Value: ZabbixWireClient client }) _clients.Enqueue(client);
    }

    void IObserver<DiagnosticListener>.OnCompleted()
    {
    }

    void IObserver<DiagnosticListener>.OnError(Exception error)
    {
    }

    void IObserver<KeyValuePair<string, object?>>.OnCompleted()
    {
    }

    void IObserver<KeyValuePair<string, object?>>.OnError(Exception error)
    {
    }

    [Theory]
    [InlineData("Send-ZbxData web-01 agent.ping 1 -Server 127.0.0.1:{port} {tls} -Confirm:$false")]
    [InlineData("Get-ZbxAgentItem 127.0.0.1:{port} agent.ping, agent.version {tls}")]
    [InlineData("Receive-ZbxProxyConfig zbx-proxy 127.0.0.1:{port} {tls}")]
    [InlineData("New-ZbxProxyHistoryItem -ItemId 42 -Value 7 | Send-ZbxProxyData zbx-proxy 127.0.0.1:{port} {tls} -Confirm:$false")]
    public void A_wire_command_releases_its_certificate_and_key_when_its_call_ends(string command)
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke(command.Replace("{port}", Port(), StringComparison.Ordinal).Replace("{tls}", _certificate, StringComparison.Ordinal));

        Assert.NotEmpty(run.Errors);                                                                 // nothing listens: the exchange fails
        Assert.True(Assert.Single(Mine()).IsReleased);
    }

    [Theory]
    [InlineData("Get-ZbxServerStatus -Server 127.0.0.1:{port} {tls}")]
    [InlineData("Get-ZbxQueue -Server 127.0.0.1:{port} {tls}")]
    [InlineData("Get-ZbxQueue -Server 127.0.0.1:{port} -Details {tls}")]
    [InlineData("Test-ZbxExpression 'last(/web-01/agent.ping)=1' -Server 127.0.0.1:{port} {tls}")]
    [InlineData("Test-ZbxItem -Data @{ item = @{ type = 0; key = 'agent.ping' } } -Server 127.0.0.1:{port} {tls}")]
    public async Task A_server_wire_command_releases_its_certificate_and_key_when_its_call_ends(string command)
    {
        await using FakeZabbix api = await FakeZabbix.StartAsync();
        using Shell shell = Shell.Open();
        shell.Connect(api);

        Run run = shell.Invoke(command.Replace("{port}", Port(), StringComparison.Ordinal).Replace("{tls}", _certificate, StringComparison.Ordinal));

        Assert.NotEmpty(run.Errors);
        Assert.True(Assert.Single(Mine()).IsReleased);
    }

    [Fact]
    public void An_active_proxy_session_holds_its_certificate_and_key_until_it_stops()
    {
        // The session's proxy is the SDK's ZabbixActiveProxy, which owns its uplink's connection (its Link, internal to
        // Zabbix.Proxy, read by reflection): the session holds the trust until Stop-ZbxActiveProxy disposes the proxy.
        // -NoWait: the port here never answers proxy config, and the test is about the session's trust, not its first pull.
        using Shell shell = Shell.Open();
        Run started = shell.Invoke($"Start-ZbxActiveProxy probe zbx-proxy 127.0.0.1:{Port()} {_certificate} -Confirm:$false -NoWait -PassThru");
        try
        {
            Assert.Empty(started.Errors);
            var session = Assert.IsType<ZabbixActiveProxySession>(Assert.Single(started.Output).BaseObject);
            var link = (ZabbixNodeLink)typeof(ZabbixActiveProxy).GetProperty("Link", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(session.Proxy)!;
            ZabbixCertificateTrust trust = link.Trust!;
            Assert.False(trust.IsReleased);

            shell.Invoke("Stop-ZbxActiveProxy probe -Confirm:$false");

            Assert.True(trust.IsReleased);
        }
        finally
        {
            shell.Invoke("Stop-ZbxActiveProxy probe -Confirm:$false -ErrorAction SilentlyContinue");
        }
    }

    // The certificate trusts of the connections opened to this test's own port, a link's or a client's (read through the
    // client): tests run in parallel, and every link and client is announced to every listener.
    private ZabbixCertificateTrust[] Mine() =>
    [
        .. _opened.Where(link => link.First.Port == _port).Select(link => link.Trust!),
        .. _clients.SelectMany(client => client.Links).Where(link => link.Entries[0].Node.Port == _port).Select(link => link.Trust!),
    ];

    private string Port() => _port.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private string Write(string name, string pem)
    {
        string path = Path.Combine(_directory, name);
        File.WriteAllText(path, pem);
        return path;
    }

    // A port nothing listens on: bound, read and released, so a connect to it is refused rather than answered.
    private static int ClosedPort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }
}
