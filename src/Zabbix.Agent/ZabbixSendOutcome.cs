// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>
/// Specifies what became of values a send loop took off its source: what a destination answers for a batch
/// (<see cref="Delivered"/>, <see cref="Rejected"/>, <see cref="Retried"/> or <see cref="Held"/>), and, in the progress the loop
/// reports, what a stopping loop did with what it still held (<see cref="Returned"/> or <see cref="Abandoned"/>).
/// </summary>
public enum ZabbixSendOutcome
{
    /// <summary>The destination took them: the batch is acknowledged and leaves the buffer.</summary>
    Delivered,

    /// <summary>The destination refused them for good: the batch is dropped, because sending it again can't help.</summary>
    Rejected,

    /// <summary>An attempt failed (unreachable, timed out, a failure reply, a fault): the loop keeps them and sends them again after a backoff.</summary>
    Retried,

    /// <summary>
    /// The destination asked the sender to hold its data for now (Zabbix's <c>"upload":"disabled"</c>, a server whose history
    /// cache is full): the loop keeps them and offers them again after the backoff. It's back-pressure, not a failure, so it
    /// isn't logged as one.
    /// </summary>
    Held,

    /// <summary>The loop stopped before it could deliver them and handed them back to its source, which keeps them.</summary>
    Returned,

    /// <summary>
    /// The sender could not deliver them and their source could not take them back: lost. The loop stopped first; or they
    /// were rows a proxy's data provider gave for a page the server held (<see cref="Held"/>), which no store keeps.
    /// </summary>
    Abandoned,
}
