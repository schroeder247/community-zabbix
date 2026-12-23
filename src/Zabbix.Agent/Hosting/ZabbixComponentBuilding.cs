// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Community.Zabbix.Hosting;

/// <summary>
/// The <c>Build()</c> of the components' standalone builders, on the one core every builder shares
/// (<see cref="ZabbixOptionsCheck.Build{TContainer, T}(string, Func{TContainer}, Func{TContainer, T})"/>): the builder's
/// container, built and validated as a host validates at start, the component its registration made, and the component
/// made the owner of that container.
/// </summary>
internal static class ZabbixComponentBuilding
{
    /// <summary>
    /// Builds <paramref name="services"/> and resolves the component registered in it under <paramref name="name"/>. The
    /// component owns the container from then on, and starts what the container hosts after itself.
    /// </summary>
    /// <typeparam name="TComponent">The component.</typeparam>
    /// <param name="services">The builder's own container, which can't change after this.</param>
    /// <param name="name">The component's name, the key it's registered under.</param>
    /// <param name="kind">What the component is, for the message: <c>push agent</c>.</param>
    /// <returns>The component.</returns>
    /// <exception cref="InvalidOperationException">
    /// The options don't validate, or a service registered in the container can't be built: the message says what to set.
    /// </exception>
    public static TComponent Build<TComponent>(ServiceCollection services, string name, string kind)
        where TComponent : ZabbixComponent
    {
        services.MakeReadOnly();
        return ZabbixOptionsCheck.Build($"The {kind} '{name}'", () => services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true }), container =>
        {
            TComponent component = container.GetRequiredKeyedService<TComponent>(name);
            // What the container hosts beside the component, as a host would start it: a trapper, a library's runner.
            IHostedService[] companions = [.. container.GetServices<IHostedService>().Where(hosted => hosted is not ZabbixHostedComponent)];
            component.OwnContainer(container, companions);
            return component;
        });
    }
}
