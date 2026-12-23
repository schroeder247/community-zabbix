// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.PowerShell.Commands;

/// <summary>What a proxy session's <c>-BufferMode</c> and <c>-BufferPath</c> are to the SDK's builders.</summary>
internal static class ZabbixProxyBuffer
{
    /// <summary>Keeps the proxy's history as <paramref name="mode"/> says; the builder's own store, in memory, for <see cref="ZabbixBufferMode.Memory"/>.</summary>
    /// <typeparam name="TBuilder">The proxy's builder.</typeparam>
    /// <param name="builder">The builder.</param>
    /// <param name="mode">Where the values wait.</param>
    /// <param name="path">The directory, which the commands make mandatory beside a mode that keeps values on disk.</param>
    /// <returns>The builder.</returns>
    public static TBuilder UseBuffer<TBuilder>(this TBuilder builder, ZabbixBufferMode mode, string? path)
        where TBuilder : IZabbixStoreBuilder
        => mode switch
        {
            ZabbixBufferMode.Disk => builder.UseFileStore(path!),
            ZabbixBufferMode.Hybrid => builder.UseHybridStore(path!),
            _ => builder,
        };
}
