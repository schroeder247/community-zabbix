// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using Microsoft.Extensions.DependencyInjection;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// The HTTP knobs <c>Connect-ZbxServer</c> takes as <c>Invoke-RestMethod</c> does (<c>-SkipCertificateCheck</c>,
/// <c>-TimeoutSec</c>, <c>-Proxy</c>, <c>-ProxyCredential</c>, <c>-MaximumRetryCount</c>, <c>-RetryIntervalSec</c>), applied
/// through the server's builder as an application applies its own (<c>ConfigureHttpClientBuilder</c>, <c>WithTimeout</c>,
/// <c>ConfigureResilience</c>): the SDK's handler is configured, never replaced, and the deadlines and the retries are the
/// standard resilience handler's.
/// </summary>
/// <param name="SkipCertificateCheck">Accepts any server certificate (a self-signed frontend).</param>
/// <param name="Timeout">How long one try of any request may take, in place of every default deadline; the SDK's deadlines when <see langword="null"/>.</param>
/// <param name="Proxy">The HTTP proxy; the system's when <see langword="null"/>.</param>
/// <param name="ProxyCredential">The proxy's credential.</param>
/// <param name="MaximumRetryCount">How many times a request that failed is sent again; 0 sends each once.</param>
/// <param name="RetryIntervalSec">How long, in seconds, each retry waits.</param>
internal sealed record ZabbixHttpSettings(bool SkipCertificateCheck, TimeSpan? Timeout, Uri? Proxy, NetworkCredential? ProxyCredential,
    int MaximumRetryCount = 0, int RetryIntervalSec = ZabbixRetryParameters.DefaultIntervalSec)
{
    /// <summary>Applies the knobs to the server <paramref name="server"/> registers.</summary>
    /// <param name="server">The server's builder, from <c>AddZabbixClient</c>.</param>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA5359:Do not disable certificate validation",
        Justification = "Only with -SkipCertificateCheck, the user's explicit choice, as Invoke-RestMethod takes it; Connect-ZbxServer warns when it is given.")]
    public void ApplyTo(IZabbixClientBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        if (SkipCertificateCheck || Proxy is not null)
        {
            server.ConfigureHttpClientBuilder(client => client.ConfigurePrimaryHttpMessageHandler((handler, _) =>
            {
                var sockets = (SocketsHttpHandler)handler;
                if (SkipCertificateCheck) sockets.SslOptions.RemoteCertificateValidationCallback = (_, _, _, _) => true;
                if (Proxy is not null)
                {
                    sockets.Proxy = new WebProxy(Proxy) { Credentials = ProxyCredential };
                    sockets.UseProxy = true;
                }
            }));
        }
        // One try may take the whole deadline; the retries, when asked for, add their tries and waits to the total.
        if (Timeout is { } deadline) server.WithTimeout(deadline);
        int count = MaximumRetryCount, interval = RetryIntervalSec;
        server.ConfigureResilience(options => ZabbixRetryParameters.Api(options, count, interval));
    }
}
