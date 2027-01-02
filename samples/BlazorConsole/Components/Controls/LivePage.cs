// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Microsoft.AspNetCore.Components;

namespace BlazorConsole.Components.Controls;

/// <summary>
/// A page that shows what the agents and proxies are doing: it's drawn again every second, for as
/// long as someone looks at it.
/// </summary>
public abstract class LivePage : ComponentBase, IDisposable
{
    private PeriodicTimer? _second;

    /// <inheritdoc/>
    protected override void OnAfterRender(bool firstRender)
    {
        if (!firstRender)
            return;
        _second = new PeriodicTimer(TimeSpan.FromSeconds(1));
        _ = DrawAsync(_second);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Stops drawing the page.</summary>
    /// <param name="disposing">Whether <see cref="Dispose()"/> called this.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
            _second?.Dispose();
    }

    // Disposing the timer ends the wait with false, and with it the loop.
    private async Task DrawAsync(PeriodicTimer second)
    {
        while (await second.WaitForNextTickAsync())
            await InvokeAsync(StateHasChanged);
    }
}
