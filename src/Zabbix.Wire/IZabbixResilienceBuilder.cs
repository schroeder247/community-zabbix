// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Microsoft.Extensions.DependencyInjection;

namespace Community.Zabbix;

/// <summary>
/// Represents a builder of a component that connects to a server and retries what fails: the wire client, the push and
/// active agents, and the active proxy. <see cref="ZabbixResilienceBuilderExtensions"/> holds the verbs that tune and add to
/// its resilience pipelines, <c>ConfigureResilience</c> and <c>AddResilience</c>, so each verb is written once for every
/// such builder.
/// </summary>
/// <remarks>
/// It has the name and the container every builder has, as <c>IHttpClientBuilder</c> does. The component's own builder says
/// where its pipelines' settings are kept: in its options' <c>Resilience</c>. Only those builders implement it; a passive
/// proxy's server connects to it, so it has nothing to retry.
/// </remarks>
public interface IZabbixResilienceBuilder
{
    /// <summary>The component's name: the name of its options, and the key it's registered under.</summary>
    string Name { get; }

    /// <summary>The container the component is registered in.</summary>
    IServiceCollection Services { get; }

    /// <summary>Applies a verb's change to the component's resilience options, in order with the builder's other verbs.</summary>
    /// <param name="configure">What the verb changes.</param>
    internal void ConfigureResilienceOptions(Action<ZabbixResilienceOptions> configure);
}
