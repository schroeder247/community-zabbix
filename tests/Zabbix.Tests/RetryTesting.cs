// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Tests;

/// <summary>
/// The resilience options of a test whose subject is not how long a retry waits: the defaults (each role's gate, and the
/// wire client's three retries), with no delay before a wire client's retry, so a call the gate retries is tried again at
/// once and a test of a failure still sees the failure it always saw, soon.
/// </summary>
internal static class RetryTesting
{
    /// <summary>The defaults, with the wire client's <see cref="ZabbixResilienceOptions.Request"/> retrying at once.</summary>
    public static ZabbixResilienceOptions RequestAtOnce() => new() { Request = { Retry = { Delay = TimeSpan.Zero } } };

    /// <summary>A wire client's options with the request retrying at once: <paramref name="options"/>, or new ones.</summary>
    /// <param name="options">The options to change; new ones when <see langword="null"/>.</param>
    /// <returns>The options.</returns>
    public static ZabbixWireClientOptions RetryingAtOnce(this ZabbixWireClientOptions? options)
    {
        options ??= new ZabbixWireClientOptions();
        options.Resilience.Request.Retry.Delay = TimeSpan.Zero;
        return options;
    }
}
