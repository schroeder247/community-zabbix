// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>
/// Specifies what a connection to a server is for, which decides how its resilience pipeline retries a failed attempt:
/// each role is one of <see cref="ZabbixResilienceOptions"/>' pipelines, and a component uses the roles it has.
/// </summary>
public enum ZabbixConnectionRole
{
    /// <summary>
    /// A call and its reply: every request of the wire client. Three retries, from 2 seconds with exponential backoff and
    /// jitter, within 30 seconds in all.
    /// </summary>
    Request,

    /// <summary>
    /// A component asking for its configuration: the active agent's <c>active checks</c> and the active proxy's
    /// <c>proxy config</c>. Retried until it succeeds, from 2 to 60 seconds with exponential backoff and jitter.
    /// </summary>
    Config,

    /// <summary>
    /// A component delivering what it collected: the push agent's <c>sender data</c>, the active agent's <c>agent data</c>
    /// and the active proxy's <c>proxy data</c>. Retried until delivered, from 0.5 to 30 seconds with exponential backoff
    /// and jitter.
    /// </summary>
    Upload,
}
