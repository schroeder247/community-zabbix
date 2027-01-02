// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using Community.Zabbix;

namespace CustomProxy;

/// <summary>
/// Checks a site of the inventory: its HTTP status, following no redirect, and how long it took to
/// answer. The address is the inventory's, found by the site's name in the key.
/// </summary>
/// <param name="inventory">The sites.</param>
/// <param name="http">The client, from <see cref="CreateClient"/>.</param>
/// <param name="time">The clock a check is timed on.</param>
internal sealed class SiteChecks(
    Inventory inventory,
    HttpClient http,
    TimeProvider time) : ZabbixItemProvider
{
    /// <inheritdoc/>
    public override IReadOnlyList<ZabbixItemDefinition> Items { get; } =
    [
        new(
            "site.http.status",
            "A site's HTTP status code, redirects not followed: 200, 301, 503."),
        new("site.http.time", "How long a site took to answer with its status, in seconds."),
    ];

    /// <summary>
    /// The client the checks take. It follows no redirect, so a moved site answers 301 instead of
    /// its new address's status, and it has no timeout of its own: the check's deadline ends a
    /// request.
    /// </summary>
    public static HttpClient CreateClient()
        => new(new SocketsHttpHandler { AllowAutoRedirect = false })
        {
            Timeout = Timeout.InfiniteTimeSpan
        };

    /// <summary>
    /// The proxy's one table: the discovery rule's key, answered from the inventory, and the
    /// checks.
    /// </summary>
    public static ZabbixItemDictionary CreateTable(
        Inventory inventory,
        HttpClient http,
        TimeProvider time)
        => new ZabbixItemDictionary(time)
            .Add("sites.discovery", _ => inventory.Discover().ToString())
            .Add(new SiteChecks(inventory, http, time));

    /// <inheritdoc/>
    public override async ValueTask<ZabbixAgentAnswer> GetValueAsync(
        ZabbixItemKey key,
        CancellationToken cancellationToken = default)
    {
        if (key.Parameters.Count != 1)
        {
            return ZabbixAgentAnswer.NotSupported(
                key,
                "The key takes a site's name: site.http.status[example].");
        }
        if (!inventory.TryGet(key[0], out Site? site))
        {
            return ZabbixAgentAnswer.NotSupported(
                key,
                $"No site is named {key[0]} in the inventory.");
        }

        long started = time.GetTimestamp();
        using var request = new HttpRequestMessage(HttpMethod.Get, site.Url);
        using HttpResponseMessage response = await http.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        TimeSpan took = time.GetElapsedTime(started);
        return ZabbixAgentAnswer.Supported(key, key.Name == "site.http.status"
            ? ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture)
            : took.TotalSeconds.ToString("0.000", CultureInfo.InvariantCulture));
    }
}
