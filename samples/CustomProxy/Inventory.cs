// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;
using Community.Zabbix;

namespace CustomProxy;

/// <summary>A site the proxy checks: the name its keys give, and its address.</summary>
/// <param name="Name">The name, <c>{#SITE}</c> in the discovery rows and the parameter of the
/// site's keys.</param>
/// <param name="Url">The address, <c>http</c> or <c>https</c>.</param>
internal sealed record Site(string Name, Uri Url);

/// <summary>
/// The sites to check, from <c>inventory.json</c>: the source the proxy discovers from, standing
/// for any CMDB or API. A check finds a site's address here by the name in its key, so a key can't
/// send the proxy to an address of its own.
/// </summary>
internal sealed class Inventory
{
    private readonly Dictionary<string, Site> _sites = new(StringComparer.Ordinal);

    /// <summary>Takes the sites.</summary>
    /// <exception cref="ArgumentException">
    /// A name isn't letters, digits, '_', '-' and '.' (it goes into item keys), an address isn't
    /// absolute <c>http</c> or <c>https</c>, or two sites have one name.
    /// </exception>
    public Inventory(IEnumerable<Site> sites)
    {
        ArgumentNullException.ThrowIfNull(sites);
        foreach (Site site in sites)
        {
            if (!IsName(site.Name))
            {
                throw new ArgumentException(
                    $"'{site.Name}' isn't a site name: use letters, digits, '_', '-' and '.'.",
                    nameof(sites));
            }
            if (site.Url is not { IsAbsoluteUri: true, Scheme: "http" or "https" })
            {
                throw new ArgumentException(
                    $"{site.Name}'s address isn't an http or https URL.",
                    nameof(sites));
            }
            if (!_sites.TryAdd(site.Name, site))
                throw new ArgumentException($"Two sites are named {site.Name}.", nameof(sites));
        }
    }

    /// <summary>The sites.</summary>
    public IReadOnlyCollection<Site> Sites => _sites.Values;

    /// <summary>Reads the inventory from a JSON file such as <c>inventory.json</c>.</summary>
    /// <exception cref="JsonException">The file isn't the inventory's JSON.</exception>
    public static Inventory Load(string path)
        => new(
            JsonSerializer.Deserialize(
                File.ReadAllText(path),
                InventoryJson.Default.InventoryFile)
                ?.Sites ?? throw new JsonException($"{path} lists no sites."));

    /// <summary>Finds a site by the name a key gives.</summary>
    public bool TryGet(string name, [NotNullWhen(true)] out Site? site)
        => _sites.TryGetValue(name, out site);

    /// <summary>
    /// The value of the discovery rule <c>sites.discovery</c>: a row per site, its name as
    /// <c>{#SITE}</c>.
    /// </summary>
    public ZabbixDiscovery Discover()
        => ZabbixDiscovery.Create(
            _sites.Values.OrderBy(site => site.Name, StringComparer.Ordinal),
            site => [("{#SITE}", site.Name)]);

    private static bool IsName(string? name)
        => name is { Length: > 0 and <= 128 }
            && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.');
}

/// <summary>The file's shape: <c>{"sites": [{"name": …, "url": …}]}</c>.</summary>
internal sealed record InventoryFile(IReadOnlyList<Site> Sites);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(InventoryFile))]
internal sealed partial class InventoryJson : JsonSerializerContext;
