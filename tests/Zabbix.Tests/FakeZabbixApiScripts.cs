// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;
using Community.Zabbix.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;

namespace Community.Zabbix.Tests;

/// <summary>
/// The testing package's API fake, scripted as these tests write their replies: a method by its wire name and a result as
/// the JSON the server would send, so a reply can be exactly the text a version of Zabbix writes, malformed or not.
/// </summary>
internal static class FakeZabbixApiScripts
{
    /// <summary>Answers <paramref name="method"/> with <paramref name="result"/>, a JSON text.</summary>
    public static FakeZabbixApi On(this FakeZabbixApi api, string method, string result) => api.On(method, _ => result);

    /// <summary>Answers <paramref name="method"/> with the JSON text <paramref name="result"/> makes of each call's parameters.</summary>
    public static FakeZabbixApi On(this FakeZabbixApi api, string method, Func<JsonElement, string> result)
        => api.Reply(new ZabbixApiMethod(method), parameters => Json(result(parameters)));

    /// <summary>Answers <paramref name="method"/> with an <c>error</c> object, as the server's <c>CApiService::exception</c> writes one.</summary>
    public static FakeZabbixApi OnError(this FakeZabbixApi api, string method, int code, string message, string data)
        => api.ReplyError(new ZabbixApiMethod(method), code, message, data);

    /// <summary>The parameters of every call of <paramref name="method"/>, in order.</summary>
    public static IEnumerable<JsonElement> ParamsOf(this FakeZabbixApi api, string method)
        => api.Calls.Where(call => call.Method == new ZabbixApiMethod(method)).Select(call => call.Parameters);

    /// <summary>
    /// The handler <c>UseFakeApi</c> puts under a client, for a test that composes the client's HTTP pipeline itself (a
    /// delegating handler of its own over the fake, the transport harness): the primary handler the verb's registration
    /// builds, read as the factory reads it.
    /// </summary>
    public static HttpMessageHandler Handler(this FakeZabbixApi api)
    {
        var services = new ServiceCollection();
        services.AddZabbixClient().UseFakeApi(api);
        using ServiceProvider provider = services.BuildServiceProvider();
        HttpMessageHandlerBuilder handlers = provider.GetRequiredService<HttpMessageHandlerBuilder>();
        foreach (Action<HttpMessageHandlerBuilder> configure in provider.GetRequiredService<IOptionsMonitor<HttpClientFactoryOptions>>().Get(ZabbixHttp.GetClientName()).HttpMessageHandlerBuilderActions)
            configure(handlers);
        return handlers.PrimaryHandler;
    }

    private static JsonElement Json(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }
}
