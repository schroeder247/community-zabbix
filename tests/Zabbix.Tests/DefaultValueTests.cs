// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Community.Zabbix.Hosting;
using Polly.Registry;

namespace Community.Zabbix.Tests;

/// <summary>What <c>default</c> is for the structs whose zero state isn't a value (ADR 0018 §2).</summary>
public sealed class DefaultValueTests
{
    [Fact]
    public void A_default_pipeline_key_answers_equality_and_text_and_the_registry_refuses_it()
    {
        ZabbixPipelineKey key = default;

        Assert.Equal(default, key);
        _ = key.GetHashCode();
        Assert.NotNull(key.ToString());

        var options = new ResiliencePipelineRegistryOptions<ZabbixPipelineKey>();
        ZabbixPipelines.SetNames(options);
        Assert.Throws<ArgumentException>(() => options.BuilderNameFormatter!(key));
        Assert.Throws<ArgumentException>(() => options.InstanceNameFormatter!(key));
        Assert.Equal("Object.Request", options.BuilderNameFormatter!(new ZabbixPipelineKey(typeof(object), "a", ZabbixConnectionRole.Request)));
    }

    [Fact]
    public void A_token_request_context_is_a_class_that_refuses_a_null()
    {
        Assert.False(typeof(ZabbixTokenRequestContext).IsValueType);
        Assert.True(typeof(ZabbixTokenRequestContext).IsSealed);
        Assert.Throws<ArgumentNullException>(() => new ZabbixTokenRequestContext(null!, "host.get", TimeProvider.System));
        Assert.Throws<ArgumentNullException>(() => new ZabbixTokenRequestContext(new NoTransport(), null!, TimeProvider.System));
        Assert.Throws<ArgumentNullException>(() => new ZabbixTokenRequestContext(new NoTransport(), "host.get", null!));

        var context = new ZabbixTokenRequestContext(new NoTransport(), "host.get", TimeProvider.System);
        Assert.Throws<ArgumentNullException>(() => new ZabbixTokenRequestContext(new NoTransport(), "host.get", TimeProvider.System) { Method = null! });
        Assert.Throws<ArgumentNullException>(() => new ZabbixTokenRequestContext(new NoTransport(), "host.get", TimeProvider.System) { Transport = null! });
        Assert.Throws<ArgumentNullException>(() => new ZabbixTokenRequestContext(new NoTransport(), "host.get", TimeProvider.System) { Time = null! });
        Assert.Equal("host.get", context.Method);
    }

    [Fact]
    public void A_default_method_peer_and_key_are_empty_and_a_request_refuses_them()
    {
        Assert.Equal(string.Empty, default(ZabbixApiMethod).ToString());
        Assert.Equal(string.Empty, default(ZabbixPeer).ToString());
        Assert.Equal(string.Empty, default(ZabbixItemKey).ToString());
        Assert.Equal("0", default(ZabbixPort).ToString());
        Assert.Equal("0", default(ZabbixDuration).ToString());
        Assert.Equal("0", default(ZabbixInterval).ToString());
        Assert.Throws<ArgumentException>(() => ZabbixPeer.Written(default));
        Assert.Throws<ArgumentException>(() => ZabbixApiMethod.ThrowIfDefault(default));
    }

    private sealed class NoTransport : IZabbixTransport
    {
        public Task<TResult> SendAsync<TParameters, TResult>(string method, TParameters parameters, JsonTypeInfo<TParameters> parametersInfo, JsonTypeInfo<TResult> resultInfo, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<JsonElement> SendAsync<TParameters>(string method, TParameters parameters, JsonTypeInfo<TParameters> parametersInfo, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
