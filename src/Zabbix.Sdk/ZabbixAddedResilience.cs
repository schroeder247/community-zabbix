// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Microsoft.Extensions.Http.Resilience;
using Polly;

namespace Community.Zabbix;

/// <summary>
/// What <see cref="ZabbixClientBuilderExtensions.AddResilience"/> added to a client's HTTP pipeline, as the client's named
/// options: the handler inside the standard one runs each, in order, when it builds its pipeline. Code only, since a strategy
/// is a delegate.
/// </summary>
internal sealed class ZabbixAddedResilience
{
    /// <summary>The strategies, in the order they were added.</summary>
    public List<Action<ResiliencePipelineBuilder<HttpResponseMessage>, ResilienceHandlerContext>> Strategies { get; } = [];
}
