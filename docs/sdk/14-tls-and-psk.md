<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# 14. TLS and PSK

**The .NET path** · Chapter 14 of 16 · Advanced · Before this: [13. Configuration](13-configuration.md)

## Why it's included

By default the Zabbix protocol is plain TCP: values, item keys and API tokens cross the network readable by anyone on
the path. Zabbix supports TLS with certificates or pre-shared keys, and a host or proxy configured for it refuses
unencrypted connections. This chapter applies the same settings, in the same terms as Zabbix's configuration files, to
every SDK component that speaks the protocol: clients, agents, proxies and listeners.

## What it can do

| Task | Where |
| --- | --- |
| Encrypt with a pre-shared key | [Connect with a pre-shared key](#connect-with-a-pre-shared-key) |
| Encrypt with certificates, from files or a certificate store | [Connect with certificates](#connect-with-certificates) |
| Secure an agent or proxy, and accept TLS on a listener | [Secure an agent or proxy](#secure-an-agent-or-proxy), [Accept TLS on a listener](#accept-tls-on-a-listener) |
| Pick up a renewed certificate or key | [Renew a certificate or key](#renew-a-certificate-or-key) |
| Tell one TLS failure from another | [Handle failures](#handle-failures) |

```mermaid
flowchart TD
    start["Choose transport security"] --> net{"Trusted loopback or isolated tunnel?"}
    net -->|"Yes"| plain["Plain TCP"]
    net -->|"No"| pki{"Existing CA / PKI or mutual auth?"}
    pki -->|"No (simplest)"| psk["Pre-Shared Key (PSK)<br/>WithPsk(identity, key)"]
    pki -->|"Yes"| cert["Certificates (mTLS)<br/>WithCertificate(...)"]
```

## Start here

`ZabbixTlsOptions`, in `Community.Zabbix.Wire`, encrypts the Zabbix protocol with a pre-shared key or with certificates. Use it on
what connects (`ZabbixWireClient`, the agents, and a proxy's uplink) and, with `Community.Zabbix.Proxy`, on what listens (a trapper,
a passive agent, and a passive proxy). The API uses HTTPS, and these settings don't apply to it.

```bash
dotnet add package Community.Zabbix.Wire --prerelease     # what connects
dotnet add package Community.Zabbix.Proxy --prerelease    # what listens
```

## Connect with a pre-shared key

```csharp
using Community.Zabbix;

byte[] key = Convert.FromHexString(File.ReadAllText("/etc/zabbix/web-01.psk").Trim());   // a TLSPSKFile holds the key as hex

await using ZabbixWireClient wire = ZabbixWireClient.CreateBuilder()
    .WithServer("zabbix.example")
    .WithPsk("web-01", key)
    .Build();
```

`WithPsk` takes the key as bytes, 16 to 256 of them, and sets `ZabbixTlsOptions` on the connection, with the key as the hex text a
`TLSPSKFile` holds. The builders of the wire client, the push and active agents, and the active and passive proxies all have
`WithPsk`, `WithCertificate`, `WithPeerCertificateIssuer`, `WithPeerCertificateSubject`, `WithTimeout`, and `WithCompression`: each
is an `IZabbixConnectionBuilder`, so a helper of your own written over `TBuilder : IZabbixConnectionBuilder` serves them all. To set
the same options yourself, assign `Connection.Tls`.

The server must accept the same identity and key for the host it receives values for. In the host's encryption settings,
"Connections from host" must include PSK. In the API, those settings are `tls_accept`, `tls_psk_identity`, and `tls_psk`, which a
host's resource sets with the [API client](02-api-client.md), and `Set-ZbxHost` too:

```csharp
await zabbix.Hosts.ByName("web-01").UpdateAsync(h =>
{
    h.TlsAccept = ZabbixTlsAcceptModes.Psk;
    h.TlsPskIdentity = "web-01";
    h.TlsPsk = Convert.ToHexString(key);
});
```

The server applies a host's new encryption settings at its next configuration refresh (`CacheUpdateFrequency`, 10 seconds by
default). Until then it still holds the old settings, so a connection with the new key fails its handshake with
`AuthenticationException`. A wire client doesn't try a refused handshake again, so wait for the refresh before the first send, or
repeat the send as the solution of [Exercise 14.1](#try-it) does.

## Connect with certificates

```csharp
using Community.Zabbix;

await using ZabbixWireClient wire = ZabbixWireClient.CreateBuilder()
    .WithServer("zabbix.example")
    .WithCertificate("/etc/zabbix/web-01.crt", "/etc/zabbix/web-01.key", "/etc/zabbix/ca.crt")
    .WithPeerCertificateIssuer("CN=Zabbix CA,O=Example")
    .WithPeerCertificateSubject("CN=zabbix-server,O=Example")             // the server's certificate
    .Build();
```

- `WithCertificate` takes this end's certificate, its key, and the CA file, which is the only trust anchor. This end always presents
  its certificate.
- The issuer and subject are pins on the peer you connect to: the server or proxy for what a `ZabbixWireClient` sends or asks, and the
  agent for what it reads from an agent. Without pins, any certificate the CA signed is accepted.
- The host name isn't checked. Set the pins wherever the CA signs more than the peers you mean.
- A revocation list is `CrlFile`, which you set with `Configure` or in configuration. It's the only revocation check.

### Use a certificate that isn't in a file

```csharp
using System.Security.Cryptography.X509Certificates;
using Community.Zabbix;

X509Certificate2Collection bundle = X509CertificateLoader.LoadPkcs12CollectionFromFile("web-01.pfx", pfxPassword);
X509Certificate2 certificate = bundle.First(c => c.HasPrivateKey);

await using ZabbixWireClient wire = ZabbixWireClient.CreateBuilder()
    .WithServer("zabbix.example")
    .WithCertificate(certificate, [.. bundle.Where(c => !c.HasPrivateKey)])   // this end's certificate, and the CAs to trust
    .Build();
```

- The certificate must carry its private key. The component presents it as it is, so keep it undisposed while the component runs.
- The collection is the only trust anchor, as a CA file is. Without one, `WithCertificate(certificate)` keeps the `CaFile` that
  configuration set.
- Configuration can't hold a certificate object, so only the builders take one.

The SDK holds TLS to Zabbix's own rules.
[What the wire's TLS checks](../../SECURITY.md#what-the-wires-tls-checks-and-what-it-does-not) lists every rule (the trust anchor,
revocation, protocol versions, how the key is held, and how a proxy holds each host to its own key or certificate), where a
listener differs from Zabbix's, and how redirects are held to the same settings.

## Secure an agent or proxy

```csharp
using Community.Zabbix;

await using ZabbixPushAgent agent = ZabbixPushAgent.CreateBuilder("edge-01")
    .AddServerActive("zabbix.example")
    .WithPsk("edge-01", edgeKey)
    .Build();
await agent.StartAsync();
```

`ZabbixConnectionOptions` is the `Connection` option of `ZabbixWireClientOptions`, `ZabbixPushAgentOptions`,
`ZabbixActiveAgentOptions`, and `ZabbixProxyOptions`. The connection verbs write it, and `Configure(o => o.Connection.Tls = …)`
sets it too.

A proxy's builder takes the proxy's own key as bytes, as Zabbix's `TLSPSKIdentity` and `TLSPSKFile` hold it:

```csharp
using System.Net;
using Community.Zabbix;

await using ZabbixActiveProxy proxy = ZabbixActiveProxy.CreateBuilder("proxy-01")
    .WithServer("zabbix.example")
    .ListenAnyIP(10051)
    .AllowPeer(IPNetwork.Parse("10.0.0.0/8"))
    .WithPsk("proxy-01", proxyKey)
    .Build();
await proxy.StartAsync();
```

An active proxy connects to its server with the key `WithPsk` sets. A passive proxy's server connects to its trapper, so on a passive
proxy `WithPsk` and `WithCertificate` set what the trapper takes the server's connections with, and `WithTimeout` and
`WithCompression` set the trapper's deadline and compression. In the server's settings for the proxy, the same identity and key must
be allowed.

## Set options

| `ZabbixTlsOptions` | Zabbix setting | PowerShell | Meaning |
| --- | --- | --- | --- |
| `Mode` | `TLSConnect` | `-Tls` | `Unencrypted` (the default, also when `Tls` isn't set), `Psk`, or `Certificate`. A `ZabbixTlsConnectMode`, the type a host's `TlsConnect` has in the API. |
| `PskIdentity` | `TLSPSKIdentity` | `-PskIdentity` | Pre-shared-key mode, required. At most 128 characters, as Zabbix documents it. |
| `Psk` | `TLSPSKFile`'s contents | `-Psk` | Pre-shared-key mode, required. An even number of hex digits, 32 to 512. |
| `CaFile` | `TLSCAFile` | `-CertificateAuthority` | Certificate mode, required unless `WithCertificate` gives the authorities as certificates. PEM. The only trust anchor. |
| `CertificateFile` | `TLSCertFile` | `-Certificate` | Certificate mode, required unless `WithCertificate` gives a certificate object. PEM. It may carry its chain after the certificate. |
| `KeyFile` | `TLSKeyFile` | `-CertificateKey` | Certificate mode, required beside `CertificateFile`. PEM. |
| `CrlFile` | `TLSCRLFile` | `-CertificateRevocationList` | Certificate mode, optional. PEM. Of one issuer's lists, the newest current one counts, and a delta list counts for nothing, as in Zabbix. |
| `PeerCertificateIssuer` | `TLSServerCertIssuer` | `-ServerIssuer` | Certificate mode, optional. RFC 2253 form, as OpenSSL prints it. |
| `PeerCertificateSubject` | `TLSServerCertSubject` | `-ServerSubject` | Certificate mode, optional. RFC 2253 form, as OpenSSL prints it. |

`CrlFile` and the pins are refused in pre-shared-key mode.

## Renew a certificate or key

The CA, certificate, key, and CRL files are read once. A `ZabbixWireClient` reads them at its first request to the server and at its
first read from each agent. An agent, a proxy, or a listener reads them when it starts, and a `ZabbixWireLink` when you construct it. A
certificate and roots you give as objects are taken at the same moments.

To pick up a renewed certificate, key, or CRL, build another client or agent, or restart the host that runs the agent or the
listener. A pre-shared key changes the same way: give the server the new key for the host or proxy, then build or restart what
connects with it. A listener can take the old and the new key for a while when the senders use a new identity for the new key,
since `AllowedPsks` holds a key per identity ([Accept TLS on a listener](#accept-tls-on-a-listener)).

The private key is released when you dispose the object that read it. On Windows, SChannel needs the key in a key store, so until then
it's held in the key store of the account the application runs under. A certificate you give as an object stays yours: disposing the
client releases only the copies it made, a PKCS#12 copy of the certificate on Windows and copies of the roots.

## Handle failures

Settings that don't validate, including a malformed key, fail before any connection. The message never repeats the key.

| Where | What it throws |
| --- | --- |
| `WithPsk` or `AllowPsk` with a key that isn't 16 to 256 bytes | `ArgumentException` from the verb itself |
| A builder: the wire client's, an agent's, a proxy's, or a listener's | `InvalidOperationException` from `Build()`, saying what to set |
| A `ZabbixWireClient` you construct | `InvalidOperationException` at the first request, with the cause inside |
| An agent or a proxy you construct | `InvalidOperationException` from `StartAsync`, saying what to set |
| `ZabbixWireLink` | `ArgumentException` from the constructor |
| `ZabbixListener` you construct | `InvalidOperationException` from `StartAsync`, with an `OptionsValidationException` inside |
| Any of them in a host | The host doesn't start |

A file that can't be used fails when it's read, which is after `Build()`: at a wire client's first request, or at `StartAsync`.

| Exception | What's wrong |
| --- | --- |
| `IOException`, `UnauthorizedAccessException` | A file can't be read. |
| `CryptographicException` | A file isn't PEM, or a key doesn't match its certificate. |
| `InvalidDataException` | The CRL file holds no list, or a list isn't valid. |
| `ArgumentException` | A listener accepts certificates and has no `CaFile`, nor authorities `WithCertificate` gave. |

`ZabbixWireClient` wraps these in `InvalidOperationException`, with the cause inside, except `InvalidDataException`. Elsewhere they
come from `StartAsync` or the `ZabbixWireLink` constructor as they are, and a host doesn't start.

A failed handshake throws `AuthenticationException`. Its message carries the peer's TLS alert. A Zabbix server answers
`handshake_failure(40)` to an identity it doesn't know and `decrypt_error(51)` to a key that differs from its own; an SDK
listener answers `unknown_psk_identity(115)` and `bad_record_mac(20)`. A server answers the same way for a few seconds after you
change a host's key, until it has loaded the change ([Connect with a pre-shared key](#connect-with-a-pre-shared-key)). A refused
certificate's reason (the pin, the chain, or the revocation it failed) is logged as event 1103. A send loop retries it as a
failed exchange, so a wrong key shows as retries (event 3104) and an agent health check that goes degraded, then unhealthy.

## Accept TLS on a listener

`TlsAccept` says which protections a listener accepts, as a set of `ZabbixTlsAcceptModes`: `Unencrypted` (the default), `Psk`, and
`Certificate`. It's Zabbix's `TLSAccept`.

`AllowedPsks` is a table of identity to hex key, for a trapper that receives from many hosts. `AllowPsk` fills it:

```csharp
using System.Net;
using Community.Zabbix;

await using ZabbixPushAgent relay = ZabbixPushAgent.CreateBuilder("relay")
    .AddServerActive("zbx-server-01")
    .WithTrapper(t => t.ListenAnyIP(10051)
        .AllowPeer(IPNetwork.Parse("10.0.0.0/8"))
        .AllowPsk("web-01", web01Key)                                      // one identity per sending host, its key's bytes
        .AllowPsk("web-02", web02Key))                                     // read from your secret store
    .Build();
await relay.StartAsync();
```

The builders of a passive agent, a proxy, a listener and a push agent's trapper take a peer's key as bytes:
`AllowPsk("web-01", key)` adds it to `AllowedPsks` as hex. A listener that took only unencrypted connections, its default,
then takes pre-shared-key ones only.

A proxy also holds each host to its own key. The server tells the proxy each host's `tls_accept` and PSK identity, and the proxy
takes a host's values and answers its `active checks` only over a connection that host accepts: a PSK connection must be under the
identity the server holds for that host. The proxy takes the key from the server too, so a PSK host needs no
`AllowPsk` on a proxy. A push agent's trapper has no host configuration, so there any key in
the table can send for any host name. A handler of your own reads who connected from the request:

```csharp
using System.Net;
using Community.Zabbix;

await using ZabbixListener listener = ZabbixListener.CreateBuilder()
    .ListenAnyIP(10051)
    .AllowPeer(IPNetwork.Parse("10.0.0.0/8"))
    .AllowPsk("web-01", web01Key)
    .OnRequest((request, cancellationToken) =>
    {
        ZabbixConnectionSecurity security = request.Security;     // Mode, and PskIdentity or CertificateIssuer and CertificateSubject
        bool known = security.Mode == ZabbixTlsConnectMode.Psk && security.PskIdentity == "web-01";
        return ValueTask.FromResult<ReadOnlyMemory<byte>>(known ? "ok"u8.ToArray() : "refused"u8.ToArray());
    })
    .Build();
```

`Tls` holds a listener's credentials. Its `Mode` must stay `Unencrypted`:

```csharp
using System.Net;
using Community.Zabbix;

await using ZabbixPassiveAgent probe = ZabbixPassiveAgent.CreateBuilder("probe-01")
    .AllowPeer(IPAddress.Parse("192.0.2.10"))
    .Configure(o =>
    {
        o.TlsAccept = ZabbixTlsAcceptModes.Certificate;
        o.Tls = new ZabbixTlsOptions
        {
            CaFile = "/etc/zabbix/ca.crt",                                // signs the server's certificate
            CertificateFile = "/etc/zabbix/probe-01.crt",
            KeyFile = "/etc/zabbix/probe-01.key",
            PeerCertificateSubject = "CN=zabbix-server,O=Example",         // the connecting peer's certificate
        };
    })
    .Build();
await probe.StartAsync();
```

For a passive agent, the server's side is the host's "Connections to host" (`tls_connect`). A passive agent's builder and a listener's
take the connection verbs too, as a passive proxy's does: `WithCertificate(certificateFile, keyFile, caFile)`, or an
`X509Certificate2` with its trusted roots, is the certificate the listener presents, and `WithPsk(identity, key)` its key. A
listener that took only unencrypted connections then takes certificate or pre-shared-key connections only, unless it took more
kinds already.

```csharp
using System.Net;
using Community.Zabbix;

await using ZabbixPassiveAgent probe = ZabbixPassiveAgent.CreateBuilder("probe-01")
    .AllowPeer(IPAddress.Parse("192.0.2.10"))
    .WithCertificate("/etc/zabbix/probe-01.crt", "/etc/zabbix/probe-01.key", "/etc/zabbix/ca.crt")
    .WithPeerCertificateSubject("CN=zabbix-server,O=Example")
    .Build();
```

- Each accepted kind needs its credentials. `Certificate` needs the CA, certificate, and key files. `Psk` needs an identity and key in
  `Tls` or in `AllowedPsks`, and every key in the table must be valid.
- A credential for a kind `TlsAccept` doesn't include fails validation, though Zabbix accepts it. See
  [Known limitations](../reference/known-limitations.md).
- In certificate mode, the listener requires the peer's certificate and holds it to the same rules a client does.
- A connection with a kind outside the set is refused and logged as event 6003. A failed handshake is logged as event 6002. Each is
  logged once an hour per peer and reason.

## In an application with a host

The builders `AddZabbixWireClient("prod")`, `AddZabbixPushAgent("edge-01")`, `AddZabbixActiveAgent("web-01")`, and the proxies'
registrations return have the same connection verbs, `WithPsk` and the rest. For a listener, use `WithTrapper` on
`AddZabbixPushAgent("relay")`, `AllowPsk` or `Configure` on `AddZabbixPassiveAgent("probe-01")`, and `WithPsk` and `AllowPsk` on a
proxy's builder, whose `Listen` verbs say where its trapper listens.

Configuration binds the same keys, with `AddZabbixAgents(builder.Configuration)`:

```json
{ "Zabbix": { "PushAgents": { "edge-01": {
    "ServerActive": "zabbix.example",
    "Connection": { "Tls": { "Mode": "Psk", "PskIdentity": "edge-01", "Psk": "…" } } } } } }
```

Keep the key out of the file. An environment variable or the user-secrets store binds to the same key,
`Zabbix:PushAgents:edge-01:Connection:Tls:Psk`.

`Psk` is classified `[ZabbixSecret]`, so the SDK's redactors erase it from logs once you set them with `SetZabbixRedactors`. See
[Redact logs](15-telemetry.md#redact-logs).

## Try it

**Exercise 14.1: Encrypt the sender.** Give your lab host a pre-shared key, and send it a value over TLS.

<details>
<summary>Hint</summary>

See [Connect with a pre-shared key](#connect-with-a-pre-shared-key).

</details>

<details>
<summary>Solution</summary>

The host `gs-web-01` and its trapper item `app.requests` are the ones [chapter 1](01-quickstart.md) creates. Against the lab,
the frontend is `http://localhost:8080/` and the server `localhost`.

```csharp
using System.Security.Authentication;
using System.Security.Cryptography;
using Community.Zabbix;

await using var zabbix = new ZabbixClient("https://zabbix.example/", Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

byte[] key = RandomNumberGenerator.GetBytes(32);
await zabbix.Hosts.ByName("gs-web-01").UpdateAsync(h =>
{
    h.TlsAccept = ZabbixTlsAcceptModes.Psk;
    h.TlsPskIdentity = "gs-web-01";
    h.TlsPsk = Convert.ToHexString(key);
});

await using ZabbixWireClient wire = ZabbixWireClient.CreateBuilder()
    .WithServer("zabbix.example")
    .WithPsk("gs-web-01", key)
    .Build();
ZabbixItemKey<ulong> requests = new("app.requests");

// The server loads the host's new key at its next configuration refresh, and refuses the handshake until then.
for (int attempt = 0; ; attempt++)
{
    try
    {
        ZabbixSenderResponse sent = await wire.SendAsync("gs-web-01", requests, 42UL);
        Console.WriteLine($"processed={sent.Processed}");
        break;
    }
    catch (AuthenticationException refused) when (attempt < 30)
    {
        Console.WriteLine($"waiting for the server to load the key: {refused.Message}");
        await Task.Delay(TimeSpan.FromSeconds(2));
    }
}
```

```text
waiting for the server to load the key: The pre-shared-key handshake was refused: handshake_failure(40)
waiting for the server to load the key: The pre-shared-key handshake was refused: handshake_failure(40)
processed=1
```

The host now accepts only PSK connections. A send without the key throws nothing: the server takes the connection and counts
the value as failed (`Processed` 0, `Failed` 1). Keep the key in a secret store, not in a file next to the program.

</details>

**Exercise 14.2: Rotate a key without an outage.** Let a listener take an old and a new key at the same time, move the sender to the
new one, and then retire the old. This needs no server.

<details>
<summary>Hint</summary>

A listener holds one key for each identity, so the new key needs an identity of its own. See
[Renew a certificate or key](#renew-a-certificate-or-key) and [Accept TLS on a listener](#accept-tls-on-a-listener).

</details>

<details>
<summary>Solution</summary>

```csharp
using System.Net;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Threading.Channels;
using Community.Zabbix;

byte[] oldKey = RandomNumberGenerator.GetBytes(32);
byte[] newKey = RandomNumberGenerator.GetBytes(32);
Channel<ZabbixValue> values = Channel.CreateUnbounded<ZabbixValue>();

await using (ZabbixListener both = ZabbixListener.CreateBuilder()
    .Listen(IPAddress.Loopback, 0)
    .AllowPeer(IPAddress.Loopback)
    .AllowPsk("sender-old", oldKey)
    .AllowPsk("sender-new", newKey)
    .OnRequest(new ZabbixTrapper(values.Writer).Handler)
    .Build())
{
    await both.StartAsync();
    Console.WriteLine($"both keys: old {await SendAsync(both, "sender-old", oldKey)}, new {await SendAsync(both, "sender-new", newKey)}");
}

await using ZabbixListener retired = ZabbixListener.CreateBuilder()
    .Listen(IPAddress.Loopback, 0)
    .AllowPeer(IPAddress.Loopback)
    .AllowPsk("sender-new", newKey)
    .OnRequest(new ZabbixTrapper(values.Writer).Handler)
    .Build();
await retired.StartAsync();
Console.WriteLine($"new key only: old {await SendAsync(retired, "sender-old", oldKey)}, new {await SendAsync(retired, "sender-new", newKey)}");

static async Task<string> SendAsync(ZabbixListener listener, string identity, byte[] key)
{
    await using ZabbixWireClient wire = ZabbixWireClient.CreateBuilder()
        .WithServer(listener.LocalEndPoints[0])
        .WithPsk(identity, key)
        .Build();
    try
    {
        ZabbixSenderResponse sent = await wire.SendAsync("rotate-01", new ZabbixItemKey<long>("lab.order"), 1);
        return sent.Processed == 1 ? "taken" : "failed";
    }
    catch (Exception refused) when (refused is AuthenticationException or IOException)
    {
        return "refused";
    }
}
```

```text
both keys: old taken, new taken
new key only: old refused, new taken
```

While the listener takes both, you can move the senders one at a time. Retiring the old key needs another listener, or a restart,
because a listener reads its keys when it starts. A Zabbix server holds one identity and key for each host, so a key you change there
has no such overlap: the sends fail from the refresh that loads it until the sender has the new key.

</details>

## Check yourself

- Every connection your application makes to Zabbix is encrypted.
- You know what you must rebuild or restart when a certificate or a key changes.

**Scenario check 1:** You set a host to accept only PSK connections. A nightly job that sends its values without a key throws
nothing, yet the values stop arriving. Why, and how does the job find out?

<details>
<summary>Answer</summary>

The server takes the unencrypted connection, reads the frame, and refuses the host's values one by one, so the send ends with an
answer and not with an exception. The answer says it: `Failed` counts the values. Check `HasFailures` on each
`ZabbixSenderResponse`, and give the client `WithPsk`. A wrong key or identity fails the handshake instead,
with `AuthenticationException`.

</details>

**Scenario check 2:** Your company's CA signs a certificate for every machine. Your client has that CA's file and a certificate of
its own, and connects to the server. What could still pose as the server?

<details>
<summary>Answer</summary>

Any machine with a certificate from that CA. The CA file says who may sign, not which machine you mean, and the host name isn't
checked. Set `WithPeerCertificateIssuer` and `WithPeerCertificateSubject`, so that only the server's own certificate is accepted.

</details>

**Scenario check 3:** A relay, a push agent with a trapper, has a key for `web-01` and a key for `web-02`. Can `web-01` send
values as `web-02`? Would a proxy allow it?

<details>
<summary>Answer</summary>

At the relay it can. The key proves that the sender is one the table knows, and the relay has no host configuration that ties an
identity to a host name. A proxy gets each host's identity from the server, and takes a host's values only over a connection that
host accepts. Use a proxy, or a handler that reads the `PskIdentity` of the request's `Security`, when the senders don't trust each other.

</details>

## Next

[15. Telemetry](15-telemetry.md): logs, traces and metrics from every component.

Related:

- [The wire client](05-wire-client.md), [Agents](07-agents.md), and [Listeners](12-listeners.md): what these settings apply to.
- [Items](08-custom-items.md): the keys a passive agent answers over its listener.
- [Known limitations](../reference/known-limitations.md): files read once, and TLS credentials as files in PowerShell.
- [Get started with the PowerShell module](../powershell/01-quickstart.md): send over TLS from PowerShell.
- The [SendValues, PushAgent, and PassiveAgent samples](../../samples/README.md): programs these settings go into.
