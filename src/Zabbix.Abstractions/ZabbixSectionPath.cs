// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Community.Zabbix;

/// <summary>
/// The check every <c>BindConfiguration(configurationSectionPath)</c> makes at the call: a path is read from the host's configuration, the
/// <see cref="IConfiguration"/> in the container, so a builder over a container without one, such as a <c>CreateBuilder</c>'s,
/// is refused there, naming the verb that works, rather than when the options are first read.
/// </summary>
internal static class ZabbixSectionPath
{
    /// <summary>Throws unless <paramref name="services"/> holds an <see cref="IConfiguration"/>.</summary>
    /// <param name="services">The builder's container.</param>
    /// <param name="configurationSectionPath">The path the caller passed, which the message names.</param>
    /// <exception cref="InvalidOperationException">The container has no <see cref="IConfiguration"/>.</exception>
    internal static void RequireConfiguration(IServiceCollection services, string configurationSectionPath)
    {
        foreach (ServiceDescriptor descriptor in services)
            if (descriptor.ServiceType == typeof(IConfiguration)) return;
        throw new InvalidOperationException(
            $"Bind(\"{configurationSectionPath}\") reads the host's configuration, and this builder's container has none: pass the section, Bind(configuration.GetSection(\"{configurationSectionPath}\")).");
    }
}
