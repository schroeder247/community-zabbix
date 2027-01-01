// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Microsoft.Extensions.DependencyInjection;

namespace Community.Zabbix;

/// <summary>A push agent's trapper being set up: the agent's name and container, which the interface's verbs write to.</summary>
/// <param name="name">The agent's name.</param>
/// <param name="services">The agent's container.</param>
internal sealed class ZabbixTrapperBuilder(string name, IServiceCollection services) : IZabbixTrapperBuilder
{
    /// <inheritdoc/>
    public string Name { get; } = name;

    /// <inheritdoc/>
    public IServiceCollection Services { get; } = services;
}
