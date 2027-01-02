<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Keep secrets and rotate them

A service that talks to Zabbix holds up to three secrets: an API token, a pre-shared key (PSK) and a certificate's private key.
This guide keeps them out of the configuration, replaces each without losing a value, and checks that none reaches the log.

## Why do it this way

A secret that can't be changed without an outage doesn't get changed. Each of the three needs its own order of steps, because
each is read at another moment.

A short-lived job needs none of this: give it the secret in an environment variable at each start. What the token may do is another
question, which [least-privilege automation](least-privilege-automation.md) answers.

## How it works

```mermaid
sequenceDiagram
    participant Rotation as Rotation job
    participant Store as Secret store
    participant Server as Zabbix
    participant Service
    Rotation->>Server: create a second token
    Rotation->>Store: replace the first
    Service->>Store: read again within a minute
    Service->>Server: call with the second token
    Rotation->>Server: delete the first token
```

| Secret | When your service reads it | Can old and new overlap? |
| --- | --- | --- |
| API token | When your credential says so | Yes: a user can have several tokens |
| PSK of an agent or a wire client | Once, at its start or first request | No: a host has one key on the server |
| PSK a listener accepts | Once, at its start | Yes: `AllowPsk` takes one key per identity |
| Certificate | Once, at its start or first request | Yes, when the same CA signs both |

## Read the token from a secret store

A `ZabbixCredential` of your own gives the client its token at every call. This one reads a file, which is what Docker, Kubernetes
and most vault agents give you. For a vault's own client, change the one line that reads:

```bash
dotnet add package Community.Zabbix.Sdk --prerelease
```

```csharp
using Community.Zabbix;

string path = Environment.GetEnvironmentVariable("ZABBIX_TOKEN_FILE")!;
await using ZabbixClient zabbix = ZabbixClient.CreateBuilder()
    .WithEndpoint(Environment.GetEnvironmentVariable("ZABBIX_URL")!)
    .WithCredential(new SecretFileCredential(path))
    .Build();

while (true)
{
    IReadOnlyList<ZabbixHost> hosts = await zabbix.Hosts.ListAsync();
    Console.WriteLine($"{DateTime.Now:T} {hosts.Count} hosts");
    await Task.Delay(TimeSpan.FromSeconds(10));
}

internal sealed class SecretFileCredential(string path) : ZabbixCredential
{
    private sealed record Secret(string Token, DateTimeOffset ReadAt);

    private Secret? _secret;

    public override async ValueTask<string?> GetTokenAsync(
        ZabbixTokenRequestContext context,
        CancellationToken cancellationToken = default)
    {
        DateTimeOffset now = context.Time.GetUtcNow();
        if (_secret is { } held && now - held.ReadAt < TimeSpan.FromMinutes(1))
            return held.Token;
        // a token is one word
        string token = (await File.ReadAllTextAsync(path, cancellationToken)).Trim();
        _secret = new Secret(token, now);
        return token;
    }

    public override bool Invalidate(string token, ZabbixApiException refusal)
    {
        if (refusal.Kind is not ZabbixApiErrorKind.NotAuthorized
            and not ZabbixApiErrorKind.SessionTerminated)
        {
            return false;
        }

        _secret = null;                                // read again at the next call
        return File.ReadAllText(path).Trim() != token; // true sends this call once more
    }
}
```

- **Answer `true` only for those two kinds.** The server refused them before it ran the method. For any other error, a write could run
  twice.
- **In a host,** use `builder.AddZabbixClient().WithCredential(new SecretFileCredential(path))`, and leave `ApiToken` out of the
  configuration: two credentials for one client are refused at start.

## Rotate the token

Run this on a schedule, with the same `ZABBIX_TOKEN_FILE`. The token's user needs the right to manage its own API tokens:

```csharp
using Community.Zabbix;

string url = Environment.GetEnvironmentVariable("ZABBIX_URL")!;
string path = Environment.GetEnvironmentVariable("ZABBIX_TOKEN_FILE")!;

await using var current = new ZabbixClient(url, (await File.ReadAllTextAsync(path)).Trim());
ZabbixTokenId nextId = await current.Tokens.CreateAsync(
    $"orders {DateTimeOffset.UtcNow:yyyyMMddHHmmss}",
    token => token.ExpiresAt = DateTimeOffset.UtcNow.AddDays(30));
string secret = (await current.Tokens.GenerateAsync(nextId)).Token!;

// Use the second token once before anything depends on it.
await using var next = new ZabbixClient(url, secret);
IReadOnlyList<ZabbixToken> tokens = await next.Tokens.ListAsync();

// Replace the file in one step, so that no reader sees half of it.
string temporary = path + ".next";
var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
if (!OperatingSystem.IsWindows())
    options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
await using (var writer = new StreamWriter(temporary, options))
    await writer.WriteAsync(secret);
File.Move(temporary, path, overwrite: true);

await Task.Delay(TimeSpan.FromMinutes(2)); // longer than the service holds a token
ZabbixUserId owner = tokens.Single(token => token.TokenId == nextId).UserId!.Value;
foreach (ZabbixToken old in tokens.Where(token => token.UserId == owner && token.TokenId != nextId
    && token.Name!.StartsWith("orders ", StringComparison.Ordinal)))
{
    await next.Tokens.DeleteAsync(old.TokenId!.Value);
    Console.WriteLine($"deleted {old.Name}");
}
```

- **Create a second token.** `GenerateAsync` on the first would end its secret at once, while the service still sends it.
- **Rotate well before `ExpiresAt`.** An expired token isn't one of the two kinds the credential retries.
- **Delete the first token by hand** when its name doesn't start with `orders `.

## Rotate a pre-shared key

The server holds one key for a host, so the change can't overlap. The agent's store makes up for it: what it can't send waits.

The service reads its key from a file, and keeps its values on disk over the restart:

```csharp
using Community.Zabbix;

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, press) =>
{
    press.Cancel = true;
    stop.Cancel();
};

byte[] key = Convert.FromHexString(
    File.ReadAllText(Environment.GetEnvironmentVariable("ORDERS_PSK_FILE")!).Trim());
await using ZabbixPushAgent agent = ZabbixPushAgent.CreateBuilder("orders-01")
    .AddServerActive(Environment.GetEnvironmentVariable("ZABBIX_SERVER")!)
    .WithPsk("orders-01", key)
    .AddPoll(
        new ZabbixItemKey<long>("app.memory"),
        TimeSpan.FromSeconds(30),
        () => GC.GetTotalMemory(false))
    .UseHybridStore("buffer")
    .Build();
await agent.RunAsync(stop.Token);
```

The rotation writes the key for the service, then gives it to the server:

```csharp
using System.Security.Cryptography;
using Community.Zabbix;

await using var zabbix = new ZabbixClient(
    Environment.GetEnvironmentVariable("ZABBIX_URL")!,
    Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN")!);

string hex = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
string path = Environment.GetEnvironmentVariable("ORDERS_PSK_FILE")!;
await File.WriteAllTextAsync(path + ".next", hex);
File.Move(path + ".next", path, overwrite: true);
await zabbix.Hosts.ByName("orders-01").UpdateAsync(host =>
{
    host.TlsAccept = ZabbixTlsAcceptModes.Psk;
    host.TlsPskIdentity = "orders-01";
    host.TlsPsk = hex;
});
```

Keep the file in a folder that only the service's account and the rotation can open. Then restart the service. The server takes
the key at its next configuration refresh, 10 seconds later by default, and until both sides have it each attempt fails its
handshake. The agent tries again, and nothing is lost. A [wire client](../sdk/05-wire-client.md#retry-a-call) doesn't retry a
refused handshake: its call throws `AuthenticationException`, so pause such jobs or repeat them.

**On a listener of yours,** a trapper or a passive agent, the two keys can overlap. Use another identity for the next key:

```csharp
using System.Net;
using Community.Zabbix;

await using ZabbixPushAgent relay = ZabbixPushAgent.CreateBuilder("relay")
    .AddServerActive("zbx-server-01")
    .WithTrapper(trapper => trapper.ListenAnyIP(10051)
        .AllowPeer(IPNetwork.Parse("10.0.0.0/8"))
        .AllowPsk("web-01", firstKey)
        .AllowPsk("web-01-next", nextKey))
    .Build();
```

Restart the listener with both, move the senders one by one, then restart it with the second alone.

## Rotate a certificate

1. Have the same CA sign the next certificate, with the same subject and issuer. Nothing changes on the server, even if the host names
   the issuer and subject it accepts.
2. Replace the certificate and key files, and restart what reads them. They're [read once](../sdk/14-tls-and-psk.md#renew-a-certificate-or-key).
3. To change the CA, put both CA certificates in the `CaFile` of every side first. Then replace the certificates, and take the first
   CA out last.

## Check the log

Look for a marker where a secret would be. This test gives the client a marked token, and has the fake server echo it, as a proxy in
front of Zabbix might:

```bash
dotnet add package Community.Zabbix.Testing --prerelease
dotnet add package Microsoft.Extensions.Diagnostics.Testing
```

```csharp
using Community.Zabbix;
using Community.Zabbix.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

const string marker = "marker7f3a9c";
var api = new FakeZabbixApi().ReplyError(
    ZabbixApiMethod.HostGet,
    -32602,
    "Invalid params.",
    $"Refused: {marker}");

var services = new ServiceCollection();
services.AddLogging(logging =>
{
    logging.AddFakeLogging().SetMinimumLevel(LogLevel.Trace);
    logging.EnableRedaction(); // as your service sets it
    logging.Services.AddRedaction(redaction => redaction.SetZabbixRedactors());
});
services.AddZabbixClient().UseFakeApi(api).WithToken(marker);
await using ServiceProvider provider = services.BuildServiceProvider();

try
{
    await provider.GetRequiredService<ZabbixClient>().Hosts.ListAsync();
}
catch (ZabbixApiException refused)
{
    Console.WriteLine($"refused: {refused.Kind}");
}

IReadOnlyList<FakeLogRecord> records = provider.GetFakeLogCollector().GetSnapshot();
int leaks = records.Count(record => $"{record.Message} {record.Exception}".Contains(
    marker,
    StringComparison.Ordinal));
Console.WriteLine($"{records.Count} records, {leaks} with the marker");
return leaks;
```

Your own log lines are the likelier leak. The message of a `ZabbixApiException` holds the server's words, which can
repeat what you sent, so log its `Kind`.

## See it work

Leave the first program running and run the rotation. The count goes on every ten seconds without an error, and two minutes
later the rotation prints the token it deleted. After a key's rotation, the values in *Monitoring > Latest data* have no gap,
because those that waited keep their own times. The log check ends with `0 with the marker`.

## Before production

- **Alert on a failed rotation.** One that stops halfway leaves two valid tokens. That's safe, and the next run deletes both old ones.
- **Watch the retries.** A wrong key shows as event 3104 and as an agent health check that turns degraded, then unhealthy.
- **Give each host its own identity and key,** so that one leak is one rotation.
- **Don't log the configuration.** An environment variable or a file is as readable as the account that owns it.

## Clean up

Delete the tokens that the trial made, under *Users > API tokens*, and the files that held the secrets. Set the host's
encryption back under *Data collection > Hosts*.

Next: [Send a lot of values](high-throughput.md).

Related: [Write your own credential](../sdk/02-api-client.md#write-your-own-credential) ·
[Redact logs](../sdk/15-telemetry.md#redact-logs) · [TLS and PSK](../sdk/14-tls-and-psk.md)
