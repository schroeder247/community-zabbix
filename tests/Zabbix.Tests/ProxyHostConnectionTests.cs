// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Community.Zabbix.Protocol;
using Community.Zabbix.Proxy;

namespace Community.Zabbix.Tests;

/// <summary>
/// A proxy holds each host to the connection the server configured for it, as upstream's
/// <c>zbx_host_check_permissions</c> does: the kinds in its <c>tls_accept</c>, its own PSK identity, its certificate's
/// issuer and subject. The listener says who connected (<see cref="ZabbixRequest.Security"/>); the configuration says who
/// each host is; admission compares the two for values and for <c>active checks</c>.
/// </summary>
public sealed class ProxyHostConnectionTests
{
    private const string Issuer = "CN=Signing CA,O=Example";
    private const string Subject = "CN=web-01,O=Example";

    // tls_accept: 1 unencrypted, 2 PSK, 4 certificate. Item 100 is a trapper item, 101 an active agent item.
    private static ZabbixProxyConfiguration Config(int accept, string identity = "", string issuer = "", string subject = "")
    {
        string reply = """
            {"full_sync":1,"config_revision":1,"data":{
             "hosts":{"fields":["hostid","host","status","name","tls_connect","tls_accept","tls_issuer","tls_subject","tls_psk_identity","tls_psk"],
                      "data":[[10,"web-01",0,"Web 01",1,@accept,"@issuer","@subject","@identity","1f87b595725ac58dd977beef14b97461"]]},
             "items":{"fields":["itemid","type","hostid","key_","status","trapper_hosts","allow_traps","delay"],"data":[[100,2,10,"trap",0,"",0,"0"],[101,7,10,"active",0,"",0,"30s"]]}}}
            """.Replace("@accept", accept.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal).Replace("@issuer", issuer, StringComparison.Ordinal)
            .Replace("@subject", subject, StringComparison.Ordinal).Replace("@identity", identity, StringComparison.Ordinal);
        using JsonDocument document = JsonDocument.Parse(reply);
        return ZabbixProxyConfiguration.Empty.Merge(document.RootElement);
    }

    private static ValueTask<ZabbixProxyAdmission> RuleAsync(ZabbixProxyConfiguration config)
        => ZabbixProxyAdmission.CreateAsync(config, new ZabbixComponentVersion(7, 0, 31), (_, _) => ValueTask.FromResult<IReadOnlyList<IPAddress>>([]), TestContext.Current.CancellationToken);

    private static ZabbixValue Value(string key) => new("web-01", key, "1", DateTimeOffset.UnixEpoch);

    [Fact]
    public void The_configuration_keeps_what_a_host_s_connection_is_held_to()
    {
        ZabbixProxyConfigurationHost host = Config(accept: 6, identity: "web-01-key", issuer: Issuer, subject: Subject).HostsByName["web-01"];

        Assert.Equal(ZabbixTlsAcceptModes.Psk | ZabbixTlsAcceptModes.Certificate, host.TlsAccept);
        Assert.Equal(("web-01-key", Issuer, Subject), (host.TlsPskIdentity, host.TlsIssuer, host.TlsSubject));
    }

    [Theory]
    [InlineData(ProxyConfigFixtures.Full80)]
    [InlineData(ProxyConfigFixtures.Full70)]
    public void A_host_the_server_sends_as_unencrypted_is_held_to_unencrypted(string captured)
    {
        using JsonDocument document = JsonDocument.Parse(captured);

        ZabbixProxyConfigurationHost host = ZabbixProxyConfiguration.Empty.Merge(document.RootElement).HostsByName["zbx-proxy-h1"];

        Assert.Equal((ZabbixTlsAcceptModes.Unencrypted, "", "", ""), (host.TlsAccept, host.TlsPskIdentity, host.TlsIssuer, host.TlsSubject));
    }

    public static TheoryData<int, string, string?> Connections => new()
    {
        // tls_accept, the connection, the refusal in upstream's words
        { 1, "plain", null },
        { 2, "plain", "connection of type \"unencrypted\" is not allowed for host \"web-01\"" },
        { 4, "plain", "connection of type \"unencrypted\" is not allowed for host \"web-01\"" },
        { 1, "psk:web-01-key", "connection of type \"TLS with PSK\" is not allowed for host \"web-01\"" },
        { 2, "psk:web-01-key", null },
        { 3, "psk:web-01-key", null },
        { 2, "psk:other-host-key", "host \"web-01\" is using false PSK identity" },
        { 2, "psk:WEB-01-KEY", "host \"web-01\" is using false PSK identity" },
        { 2, "cert", "connection of type \"TLS with certificate\" is not allowed for host \"web-01\"" },
        { 4, "cert", null },
        { 4, "cert:CN=Other CA,O=Example|" + Subject, "host \"web-01\" certificate issuer does not match" },
        { 4, "cert:" + Issuer + "|CN=web-02,O=Example", "host \"web-01\" certificate subject does not match" },
    };

    private static ZabbixConnectionSecurity Security(string connection) => connection.Split(':', 2) switch
    {
        ["plain"] => ZabbixConnectionSecurity.Unencrypted,
        ["psk", string identity] => ZabbixConnectionSecurity.FromPsk(identity),
        ["cert"] => ZabbixConnectionSecurity.FromCertificate(Issuer, Subject),
        ["cert", string names] => ZabbixConnectionSecurity.FromCertificate(names.Split('|')[0], names.Split('|')[1]),
        _ => throw new ArgumentException(connection, nameof(connection)),
    };

    [Theory]
    [MemberData(nameof(Connections))]
    public async Task A_value_is_taken_only_over_a_connection_its_host_accepts(int accept, string connection, string? refusal)
    {
        ZabbixProxyAdmission rule = await RuleAsync(Config(accept, identity: "web-01-key", issuer: Issuer, subject: Subject));
        ZabbixConnectionSecurity security = Security(connection);

        Assert.Equal(refusal, rule.GetRefusalReason(Value("trap"), ZabbixProxyTrapRequest.SenderData, IPAddress.Loopback, security));
        Assert.Equal(refusal, rule.GetRefusalReason(Value("active"), ZabbixProxyTrapRequest.AgentData, IPAddress.Loopback, security));
    }

    [Fact]
    public async Task A_certificate_host_without_pinned_names_takes_any_certificate_the_listener_trusted()
    {
        ZabbixProxyAdmission rule = await RuleAsync(Config(accept: 4));

        Assert.Null(rule.GetRefusalReason(Value("trap"), ZabbixProxyTrapRequest.SenderData, IPAddress.Loopback, ZabbixConnectionSecurity.FromCertificate("CN=Any CA", "CN=anyone")));
    }

    [Fact]
    public async Task A_psk_host_without_an_identity_takes_no_psk_connection()
    {
        // zbx_host_check_permissions compares the lengths first: an empty identity matches no key a peer can hold.
        ZabbixProxyAdmission rule = await RuleAsync(Config(accept: 2));

        Assert.Equal("host \"web-01\" is using false PSK identity",
            rule.GetRefusalReason(Value("trap"), ZabbixProxyTrapRequest.SenderData, IPAddress.Loopback, ZabbixConnectionSecurity.FromPsk("web-01-key")));
    }

    [Fact]
    public async Task A_psk_only_host_s_values_sent_in_the_clear_are_refused_at_the_intake_and_reported()
    {
        ZabbixProxyAdmission rule = await RuleAsync(Config(accept: 2, identity: "web-01-key"));
        await using var store = new ZabbixMemoryStore<ZabbixValue>();
        var refused = new List<string>();

        bool inTheClear = rule.CreateWriter(store, ZabbixProxyTrapRequest.SenderData, IPAddress.Loopback, ZabbixConnectionSecurity.Unencrypted, (_, reason) => refused.Add(reason)).TryWrite(Value("trap"));
        bool underAnotherKey = rule.CreateWriter(store, ZabbixProxyTrapRequest.SenderData, IPAddress.Loopback, ZabbixConnectionSecurity.FromPsk("other-host-key"), (_, reason) => refused.Add(reason)).TryWrite(Value("trap"));
        bool underItsOwn = rule.CreateWriter(store, ZabbixProxyTrapRequest.SenderData, IPAddress.Loopback, ZabbixConnectionSecurity.FromPsk("web-01-key"), (_, reason) => refused.Add(reason)).TryWrite(Value("trap"));

        Assert.Equal((false, false, true), (inTheClear, underAnotherKey, underItsOwn));
        Assert.Equal(["connection of type \"unencrypted\" is not allowed for host \"web-01\"", "host \"web-01\" is using false PSK identity"], refused);
        Assert.Equal(1, store.Count);
    }

    private static ZabbixRequest ActiveChecks(string host, ZabbixConnectionSecurity security)
        => new(System.Text.Encoding.UTF8.GetBytes($$"""{"request":"active checks","host":"{{host}}","version":"7.0.0","variant":2,"config_revision":0,"session":"0123456789abcdef0123456789abcdef"}"""),
            new IPEndPoint(IPAddress.Loopback, 40000), security);

    [Fact]
    public async Task Active_checks_are_answered_only_over_a_connection_the_host_accepts()
    {
        ZabbixProxyConfiguration config = Config(accept: 2, identity: "web-01-key");
        await using var autoregistration = new ZabbixMemoryStore<ZabbixProxyAutoregistrationItem>();
        var offers = new ZabbixProxyAgents(() => "proxy-01", TimeProvider.System);

        using JsonDocument inTheClear = JsonDocument.Parse(await ZabbixProxyPaging.ActiveChecksAsync(ActiveChecks("web-01", ZabbixConnectionSecurity.Unencrypted), config, offers, autoregistration, CancellationToken.None));
        using JsonDocument underAnotherKey = JsonDocument.Parse(await ZabbixProxyPaging.ActiveChecksAsync(ActiveChecks("web-01", ZabbixConnectionSecurity.FromPsk("other-host-key")), config, offers, autoregistration, CancellationToken.None));
        using JsonDocument underItsOwn = JsonDocument.Parse(await ZabbixProxyPaging.ActiveChecksAsync(ActiveChecks("web-01", ZabbixConnectionSecurity.FromPsk("web-01-key")), config, offers, autoregistration, CancellationToken.None));

        Assert.Equal(("failed", "connection of type \"unencrypted\" is not allowed for host \"web-01\""),
            (inTheClear.RootElement.GetProperty("response").GetString(), inTheClear.RootElement.GetProperty("info").GetString()));
        Assert.False(inTheClear.RootElement.TryGetProperty("data", out _));                    // nothing of the host's items is told
        Assert.Equal(("failed", "host \"web-01\": false PSK identity"),                      // zbx_tls_validate_attr's words, which active checks answer with
            (underAnotherKey.RootElement.GetProperty("response").GetString(), underAnotherKey.RootElement.GetProperty("info").GetString()));
        Assert.Equal("success", underItsOwn.RootElement.GetProperty("response").GetString());
        Assert.Equal(101UL, underItsOwn.RootElement.GetProperty("data")[0].GetProperty("itemid").GetUInt64());
    }

    [Fact]
    public async Task Active_checks_over_a_key_for_a_host_that_has_none_are_refused_as_upstream_words_it()
    {
        await using var autoregistration = new ZabbixMemoryStore<ZabbixProxyAutoregistrationItem>();

        using JsonDocument answer = JsonDocument.Parse(await ZabbixProxyPaging.ActiveChecksAsync(ActiveChecks("web-01", ZabbixConnectionSecurity.FromPsk("web-01-key")), Config(accept: 2),
            new ZabbixProxyAgents(() => "proxy-01", TimeProvider.System), autoregistration, CancellationToken.None));

        Assert.Equal(("failed", "host \"web-01\": missing PSK"), (answer.RootElement.GetProperty("response").GetString(), answer.RootElement.GetProperty("info").GetString()));
    }

    [Fact]
    public async Task An_unknown_host_is_offered_for_autoregistration_with_how_it_connected()
    {
        // The server reads a row without tls_accepted as an unencrypted connection (proxy.c process_autoregistration_contents).
        using JsonDocument registration = JsonDocument.Parse("""
            {"config_revision":2,"data":{"config":{"fields":["configid","autoreg_tls_accept"],"data":[[1,3]]},
             "config_autoreg_tls":{"fields":["autoreg_tlsid","tls_psk_identity","tls_psk"],"data":[[1,"autoregistration","1f87b595725ac58dd977beef14b97461"]]}}}
            """);
        ZabbixProxyConfiguration config = Config(accept: 1).Merge(registration.RootElement);
        await using var autoregistration = new ZabbixMemoryStore<ZabbixProxyAutoregistrationItem>();
        var offers = new ZabbixProxyAgents(() => "proxy-01", TimeProvider.System);

        await ZabbixProxyPaging.ActiveChecksAsync(ActiveChecks("new-01", ZabbixConnectionSecurity.FromPsk("autoregistration")), config, offers, autoregistration, CancellationToken.None);
        await ZabbixProxyPaging.ActiveChecksAsync(ActiveChecks("new-01", ZabbixConnectionSecurity.Unencrypted), config, offers, autoregistration, CancellationToken.None);   // a change, so a row of its own

        Assert.True(autoregistration.TryLease(out ZabbixStoreEntry<ZabbixProxyAutoregistrationItem> overPsk));
        Assert.True(autoregistration.TryLease(out ZabbixStoreEntry<ZabbixProxyAutoregistrationItem> inTheClear));
        Assert.Equal((ZabbixTlsConnectMode.Psk, ZabbixTlsConnectMode.Unencrypted), (overPsk.Record.TlsAccepted, inTheClear.Record.TlsAccepted));
        using JsonDocument row = JsonDocument.Parse(JsonSerializer.Serialize(overPsk.Record, ZabbixProxyJson.Default.ZabbixProxyAutoregistrationItem));
        Assert.Equal(2, row.RootElement.GetProperty("tls_accepted").GetInt32());
    }

    [Fact]
    public void A_request_says_unencrypted_unless_its_connection_says_otherwise()
    {
        var plain = new ZabbixRequest(ReadOnlyMemory<byte>.Empty, null);

        Assert.Same(ZabbixConnectionSecurity.Unencrypted, default(ZabbixRequest).Security);
        Assert.Same(ZabbixConnectionSecurity.Unencrypted, plain.Security);
        Assert.Equal(plain, new ZabbixRequest(ReadOnlyMemory<byte>.Empty, null, ZabbixConnectionSecurity.Unencrypted));
        Assert.Equal((ZabbixTlsConnectMode.Unencrypted, null, null, null), (plain.Security.Mode, plain.Security.PskIdentity, plain.Security.CertificateIssuer, plain.Security.CertificateSubject));
        Assert.NotEqual(plain, plain with { Security = ZabbixConnectionSecurity.FromPsk("edge-01") });
    }

    private static async Task<(ZabbixListener Listener, ZabbixServerNode Node)> StartAsync(ZabbixRequestCallback handler, Action<ZabbixListenerOptions> configure)
    {
        var options = new ZabbixListenerOptions { Address = "127.0.0.1", Port = 0, Timeout = TimeSpan.FromSeconds(5) };
        options.AllowedPeers.Add("127.0.0.1");
        configure(options);
        var listener = new ZabbixListener(options, handler, ListenerTests.Transport(), loggers: null, time: null, meters: null);
        await listener.OnStartingAsync(default);
        await listener.StartAsync(default);
        var bound = (IPEndPoint)listener.LocalEndPoints[0]!;
        return (listener, new ZabbixServerNode(bound.Address.ToString(), bound.Port));
    }

    private static async Task StopAsync(ZabbixListener listener)
    {
        await listener.OnStoppingAsync(default);
        await listener.OnStopAsync(default);
        await listener.OnStoppedAsync(default);
        await listener.DisposeAsync();
    }

    [Fact]
    public async Task A_listener_hands_its_handler_who_connected()
    {
        string directory = Directory.CreateTempSubdirectory("zbx-identity-").FullName;
        try
        {
            using RSA key = RSA.Create(2048);
            var certificateRequest = new CertificateRequest("CN=web-01,O=Example", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            certificateRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            using X509Certificate2 certificate = certificateRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
            string certificateFile = Path.Combine(directory, "peer.crt");
            string keyFile = Path.Combine(directory, "peer.key");
            await File.WriteAllTextAsync(certificateFile, certificate.ExportCertificatePem(), TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(keyFile, key.ExportPkcs8PrivateKeyPem(), TestContext.Current.CancellationToken);
            var seen = new System.Collections.Concurrent.ConcurrentDictionary<string, ZabbixConnectionSecurity>();
            (ZabbixListener listener, ZabbixServerNode node) = await StartAsync((request, _) =>
            {
                seen[System.Text.Encoding.UTF8.GetString(request.Payload.Span)] = request.Security;
                return ValueTask.FromResult(request.Payload);
            }, o =>
            {
                o.TlsAccept = ZabbixTlsAcceptModes.Unencrypted | ZabbixTlsAcceptModes.Psk | ZabbixTlsAcceptModes.Certificate;
                o.Tls = new ZabbixTlsOptions { CertificateFile = certificateFile, KeyFile = keyFile, CaFile = certificateFile };
                o.AllowedPsks["host-a"] = ListenerTests.Psk;
                o.AllowedPsks["host-b"] = "2f87b595725ac58dd977beef14b97461a7c1045b9a1c963065002c5473194952";
            });
            try
            {
                await ZabbixFrames.Connect(node)("plain"u8.ToArray(), TestContext.Current.CancellationToken);
                await ZabbixFrames.Connect(node, new ZabbixConnectionOptions { Tls = new ZabbixTlsOptions { Mode = ZabbixTlsConnectMode.Psk, PskIdentity = "host-b", Psk = "2f87b595725ac58dd977beef14b97461a7c1045b9a1c963065002c5473194952" } })(
                    "psk"u8.ToArray(), TestContext.Current.CancellationToken);
                await ZabbixFrames.Connect(node, new ZabbixConnectionOptions { Tls = new ZabbixTlsOptions { Mode = ZabbixTlsConnectMode.Certificate, CaFile = certificateFile, CertificateFile = certificateFile, KeyFile = keyFile } })(
                    "cert"u8.ToArray(), TestContext.Current.CancellationToken);
            }
            finally { await StopAsync(listener); }

            Assert.Same(ZabbixConnectionSecurity.Unencrypted, seen["plain"]);
            Assert.Equal(ZabbixConnectionSecurity.FromPsk("host-b"), seen["psk"]);              // the identity that connected, of the two the listener knows
            Assert.Equal(ZabbixConnectionSecurity.FromCertificate("CN=web-01,O=Example", "CN=web-01,O=Example"), seen["cert"]);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
