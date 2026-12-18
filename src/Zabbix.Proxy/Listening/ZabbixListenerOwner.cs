// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Listening;

/// <summary>
/// A container's hold on a listener it builds and hands out by name. The listener is shared: a caller's dispose leaves it
/// running, and disposing this, which the container does when it's disposed, releases it.
/// </summary>
/// <param name="listener">The listener the container built.</param>
internal sealed class ZabbixListenerOwner(ZabbixListener listener) : IAsyncDisposable, IDisposable
{
    /// <summary>The shared listener.</summary>
    public ZabbixListener Listener { get; } = listener.Share();

    /// <summary>Releases the listener, closing what it has open.</summary>
    /// <returns>A task that completes when the listener is released.</returns>
    public ValueTask DisposeAsync() => Listener.ReleaseAsync();

    /// <summary>Releases the listener at once.</summary>
    public void Dispose() => Listener.Release();
}
