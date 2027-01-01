// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net.Http.Headers;
using Microsoft.Extensions.Options;

namespace Community.Zabbix;

/// <summary>
/// Provides the request options the SDK's HTTP pipeline reads, so a handler added through
/// <see cref="ZabbixClientBuilderExtensions.ConfigureHttpClientBuilder"/> can see a request's method and deadline, and tell a
/// read from a write with <see cref="ZabbixApiMethods.IsIdempotent(ZabbixApiMethod)"/>.
/// </summary>
public static class ZabbixHttp
{
    /// <summary>
    /// The name of the <see cref="HttpClient"/> a client named <paramref name="name"/> uses: <c>Community.Zabbix</c> for the
    /// default, <c>Community.Zabbix:prod</c> for <c>prod</c>. The SDK's root, as its telemetry's, so an application's own
    /// <c>AddHttpClient("Zabbix")</c> stays its own: the factory merges every configuration of one name.
    /// </summary>
    /// <param name="name">The client's name.</param>
    /// <returns>The name of the client's <see cref="HttpClient"/>.</returns>
    internal static string GetClientName(string name = "") => string.IsNullOrEmpty(name) || name == Options.DefaultName ? Root : Root + ":" + name;

    // The SDK's root (decisions.md, Vocabulary): Zabbix alone stays free for the vendor and for other libraries.
    private const string Root = "Community.Zabbix";

    /// <summary>
    /// <paramref name="endpoint"/> without its user info (<c>http://user:password@host/…</c>): <see cref="HttpClient"/> never
    /// sends it (a Zabbix credential is a token, or a login), so the SDK keeps none, and nothing it holds, logs or traces can
    /// render a password written into a URL. Everything else is kept as written.
    /// </summary>
    /// <param name="endpoint">The endpoint as configured.</param>
    internal static Uri WithoutUserInfo(Uri endpoint)
        => !endpoint.IsAbsoluteUri || endpoint.UserInfo.Length == 0 ? endpoint : new UriBuilder(endpoint) { UserName = string.Empty, Password = string.Empty }.Uri;

    /// <summary>The name of the <c>HttpStandardResilienceOptions</c> the client's resilience handler reads (<see cref="ZabbixClientBuilderExtensions.ConfigureResilience"/> writes them).</summary>
    /// <param name="name">The client's name.</param>
    /// <returns>The name of the client's resilience options.</returns>
    internal static string GetResilienceName(string name = "") => GetClientName(name) + "-standard";

    /// <summary>
    /// The name of the resilience handler inside the standard one, which runs what <see cref="ZabbixClientBuilderExtensions.AddResilience"/>
    /// adds: its telemetry's pipeline is <c>Community.Zabbix-added</c> for the default client.
    /// </summary>
    internal const string AddedResilienceName = "added";

    /// <summary>
    /// The JSON-RPC method a request carries, so the retry gate can tell a read from a write. A batch
    /// (<see cref="ZabbixBatch"/>) carries the method of a write when it holds one, and its first method otherwise, so
    /// <see cref="ZabbixApiMethods.IsIdempotent(ZabbixApiMethod)"/> tells whether the whole batch may be sent again;
    /// <see cref="BatchMethods"/> carries every method it holds.
    /// </summary>
    public static HttpRequestOptionsKey<ZabbixApiMethod> Method { get; } = new("Zabbix.Method");

    /// <summary>
    /// The methods of a batch's calls (<see cref="ZabbixBatch"/>), in the order its request carries them. Only a batch's
    /// request has it, so a handler or a strategy tells a batch from a single call, and sees what it holds.
    /// </summary>
    public static HttpRequestOptionsKey<IReadOnlyList<ZabbixApiMethod>> BatchMethods { get; } = new("Zabbix.BatchMethods");

    /// <summary>
    /// The deadline a request carries when its method has one of its own, which replaces the attempt and total timeouts:
    /// the one <see cref="ZabbixClientOptions.Timeouts"/> names, or else, for a method that isn't idempotent,
    /// <see cref="ZabbixClientOptions.WriteTimeout"/>. Zabbix runs a batch's calls one after another, so a batch whose every
    /// call has such a deadline carries their sum, up to 300 seconds or the longest of them. A batch that holds another
    /// call carries none here: each such call adds the configured timeout to the sum.
    /// </summary>
    public static HttpRequestOptionsKey<TimeSpan> Deadline { get; } = new("Zabbix.Deadline");

    /// <summary>
    /// The deadline of a batch that holds calls with no deadline of their own (<see cref="Deadline"/>): the sum of the
    /// deadlines the others have and the longest of them, and how many calls have none, each of which adds the configured
    /// timeout.
    /// </summary>
    internal static HttpRequestOptionsKey<(TimeSpan Named, TimeSpan Longest, int Unnamed)> BatchDeadline { get; } = new("Zabbix.BatchDeadline");

    /// <summary>
    /// The longest a batch waits whatever the sum of its calls' deadlines, unless one of its calls alone has longer: Zabbix
    /// runs a batch in one PHP request, which <c>max_execution_time</c> ends as a whole, and 300 seconds is the value a
    /// Zabbix frontend is installed with (and the deadline <see cref="ZabbixClientOptions.Timeouts"/> gives the long methods).
    /// </summary>
    internal static TimeSpan BatchCeiling { get; } = TimeSpan.FromSeconds(300);

    /// <summary>
    /// A batch's deadline: its calls' deadlines one after another (<paramref name="named"/>, and
    /// <paramref name="unnamed"/> times <paramref name="configured"/>), and no longer than <see cref="BatchCeiling"/> or
    /// the longest deadline one of its calls has, whichever is longer. A server whose frontend may run longer is told to
    /// the client by a longer timeout, of a method or of every call, and the batch follows it.
    /// </summary>
    /// <param name="named">The sum of the deadlines the batch's methods name.</param>
    /// <param name="longest">The longest of them.</param>
    /// <param name="configured">The deadline of a call whose method names none.</param>
    /// <param name="unnamed">How many such calls the batch holds.</param>
    internal static TimeSpan BatchDeadlineOf(TimeSpan named, TimeSpan longest, TimeSpan configured, int unnamed)
    {
        TimeSpan sum = Plus(named, configured, unnamed);
        TimeSpan ceiling = Max(BatchCeiling, unnamed > 0 ? Max(longest, configured) : longest);
        return sum < ceiling ? sum : Plus(ceiling, TimeSpan.Zero, 0);
    }

    private static TimeSpan Max(TimeSpan one, TimeSpan other) => one > other ? one : other;

    /// <summary>
    /// <paramref name="deadline"/> and <paramref name="count"/> times <paramref name="each"/>, up to the longest a timer
    /// runs on every runtime (<see cref="int.MaxValue"/> milliseconds, about 24 days): a deadline past it waits that long,
    /// rather than fail on one the pipeline can't set.
    /// </summary>
    /// <param name="deadline">The deadline so far.</param>
    /// <param name="each">One call's deadline.</param>
    /// <param name="count">How many calls bring it.</param>
    // In double, so no sum of ticks overflows before it's bounded.
    internal static TimeSpan Plus(TimeSpan deadline, TimeSpan each, int count)
        => TimeSpan.FromTicks((long)Math.Min(deadline.Ticks + ((double)each.Ticks * count), s_longestDeadline.Ticks));

    private static readonly TimeSpan s_longestDeadline = TimeSpan.FromMilliseconds(int.MaxValue);

    /// <summary>
    /// The SDK's product and comment in a <c>User-Agent</c>: <c>Community.Zabbix/1.0.0 (.NET 10.0.1; Linux)</c>, the version
    /// without its commit, as the telemetry scope carries it.
    /// </summary>
    private static readonly ProductInfoHeaderValue s_product = new("Community.Zabbix", Diagnostics.ZabbixLayerTelemetry.ScopeVersion(typeof(ZabbixHttp).Assembly));

    private static readonly ProductInfoHeaderValue s_platform = new($"(.NET {Environment.Version.ToString(3)}; {Platform()})");

    private static string Platform()
        => OperatingSystem.IsWindows() ? "Windows"
            : OperatingSystem.IsLinux() ? "Linux"
            : OperatingSystem.IsMacOS() ? "macOS"
            : OperatingSystem.IsFreeBSD() ? "FreeBSD"
            : "other";

    /// <summary>Puts the application's name, when it gives one, and then the SDK's product in a client's <c>User-Agent</c>.</summary>
    /// <param name="agent">The client's default <c>User-Agent</c>.</param>
    /// <param name="applicationName">The application's product token (<see cref="ZabbixClientOptions.ApplicationName"/>), already validated.</param>
    internal static void SetUserAgent(HttpHeaderValueCollection<ProductInfoHeaderValue> agent, string? applicationName)
    {
        if (applicationName is { Length: > 0 }) agent.Add(ProductInfoHeaderValue.Parse(applicationName));
        agent.Add(s_product);
        agent.Add(s_platform);
    }

    // Every method is a POST, so the HTTP verb says nothing about safety; the JSON-RPC method does, and the generated
    // capability table (ZabbixApiMethods, read from each version's source: whether anything reachable from the method
    // writes, and requiresAuthentication()) says which. A write that may have reached the server is never retried (a
    // host.create sent twice is two hosts); one that never left is (ZabbixApiRetryGate).
    // Zabbix lower-cases the method before routing (strtolower in CLocalApiClient::callMethod), so the table ignores case.

    /// <summary>
    /// Whether <paramref name="method"/> must be sent without an <c>Authorization</c> header: its
    /// <c>requiresAuthentication()</c> is false. 7.0 refuses the header on all of them; 8.0 accepts it on
    /// <c>apiinfo.version</c> and <c>serverinfo.get</c> only (<c>supportsAuthentication()</c>, <c>CLocalApiClient.php</c>
    /// 8.0:190-192), and then fails the call if it's bad, so none carries one.
    /// </summary>
    /// <param name="method">The JSON-RPC method.</param>
    internal static bool IsAnonymous(string method) => !ZabbixApiMethods.RequiresAuthentication(ZabbixApiMethod.FromWire(method));
}
