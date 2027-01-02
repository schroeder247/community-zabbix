// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;

namespace Community.Zabbix.Testing;

/// <summary>
/// Provides the verb that puts a <see cref="FakeZabbixApi"/> under an API client, on the builder
/// <see cref="ZabbixClient.CreateBuilder"/> returns and on the one <c>AddZabbixClient</c> returns.
/// </summary>
[SuppressMessage("Design", "CA1034:Nested types should not be visible",
    Justification = "The extension block is C# 14 syntax for extension members; the type the compiler emits for it is not one a caller names.")]
public static class ZabbixTestingBuilderExtensions
{
    // A loopback address: a credential may go to it unencrypted, and nothing is ever sent there, as the fake answers first.
    private static readonly Uri s_loopback = new("http://127.0.0.1/", UriKind.Absolute);

    extension<TBuilder>(TBuilder builder) where TBuilder : IZabbixClientBuilder
    {
        /// <summary>
        /// Answers the client's every call from <paramref name="api"/>, in place of its connection: it's the client's one
        /// transport, and nothing goes to a network. The client's endpoint becomes a loopback address, and the client needs no
        /// token. The client's serialization, version gate, retries and telemetry still run, above the fake.
        /// </summary>
        /// <param name="api">The fake that answers the calls and records them. It stays yours: the client never disposes it.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="api"/> is <see langword="null"/>.</exception>
        /// <example>
        /// <code language="csharp">
        /// var api = new FakeZabbixApi().Reply(
        ///     ZabbixApiMethod.HostGet,
        ///     new[] { new ZabbixHost { HostName = "web-01" } });
        /// await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).Build();
        /// </code>
        /// </example>
        public TBuilder UseFakeApi(FakeZabbixApi api)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(api);
            return builder
                .WithEndpoint(s_loopback)
                .ConfigureHttpClientBuilder(http => http.ConfigurePrimaryHttpMessageHandler(() => new FakeZabbixApi.Handler(api)));
        }
    }
}
