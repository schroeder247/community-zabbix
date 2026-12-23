// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Microsoft.Extensions.DependencyInjection;

namespace Community.Zabbix;

/// <summary>
/// Represents a builder of an agent that sends or answers an application's meters: the push and the active agent.
/// <see cref="ZabbixMeterBuilderExtensions"/> holds the verbs that choose and shape them, <c>AddMeter</c> and
/// <c>ConfigureMeters</c>, so each verb is written once for both builders.
/// </summary>
/// <remarks>
/// It has the name and the container every builder has, as <c>IHttpClientBuilder</c> does. The name is also the name of the
/// agent's metrics listener, which Microsoft's metrics rules name (<c>EnableMetrics(meterName, listenerName: "web-01")</c>). The
/// agent's own builder says where its meter settings are kept: in its options' <c>Meters</c>. Only those builders implement it.
/// </remarks>
public interface IZabbixMeterBuilder
{
    /// <summary>Gets the agent's name: the name of its options, the key it's registered under, and the name of its metrics listener.</summary>
    string Name { get; }

    /// <summary>Gets the container the agent is registered in.</summary>
    IServiceCollection Services { get; }

    /// <summary>Applies a verb's change to the agent's meter options, in order with the builder's other verbs.</summary>
    /// <param name="configure">What the verb changes.</param>
    internal void ConfigureMeterOptions(Action<ZabbixMeterOptions> configure);
}
