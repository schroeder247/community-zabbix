// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using Community.Zabbix;

namespace BlazorConsole.Management;

/// <summary>
/// The items the console's agents answer beside Zabbix's own. This is the file to change for keys
/// of yours: every active and passive agent answers what's here, and every push agent sends
/// <see cref="Memory"/>.
/// </summary>
public static class AppItems
{
    /// <summary>The application's version.</summary>
    public static readonly ZabbixItemKey<string> Version = new("app.version");

    /// <summary>The memory the application's objects use, in bytes.</summary>
    public static readonly ZabbixItemKey<long> Memory = new("app.memory");

    /// <summary>The free space of the disk its parameter names, in bytes.</summary>
    public static readonly ZabbixItemKey<long> DiskFree = new("app.disk.free");

    /// <summary>Gets each item as a person would type it.</summary>
    public static IReadOnlyList<string> Examples { get; } =
    [
        $"{Version}",
        $"{Memory}",
        $"{DiskFree}[/]"
    ];

    /// <summary>Reads <see cref="Memory"/>.</summary>
    /// <returns>The bytes in use.</returns>
    public static long ReadMemory() => GC.GetTotalMemory(forceFullCollection: false);

    /// <summary>Adds the items to an agent.</summary>
    /// <typeparam name="TBuilder">The agent's builder.</typeparam>
    /// <param name="agent">The builder.</param>
    /// <returns>The builder.</returns>
    public static TBuilder AddAppItems<TBuilder>(this TBuilder agent)
        where TBuilder : IZabbixItemsBuilder
        => agent
            .AddItem(Version, ReadVersion)
            .AddItem(Memory, ReadMemory)
            .AddItem(DiskFree, key => new DriveInfo(key[0]).AvailableFreeSpace);

    private static string ReadVersion()
        => typeof(AppItems).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion ?? "unknown";
}
