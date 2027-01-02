// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;

namespace BlazorConsole.Components.Controls;

/// <summary>Writes how long ago something was, as a person says it.</summary>
internal static class Age
{
    /// <summary>The time between two instants, in its two largest units.</summary>
    /// <param name="since">When it began; <see langword="null"/> for never.</param>
    /// <param name="now">The current time.</param>
    /// <returns>Such as <c>3h 12m</c>.</returns>
    public static string Of(DateTimeOffset? since, DateTimeOffset now)
    {
        if (since is not { } start || start <= DateTimeOffset.UnixEpoch)
            return "never";
        TimeSpan age = now > start ? now - start : TimeSpan.Zero;
        return age switch
        {
            { TotalDays: >= 1 } => string.Create(
                CultureInfo.InvariantCulture,
                $"{(int)age.TotalDays}d {age.Hours}h"),
            { TotalHours: >= 1 } => string.Create(
                CultureInfo.InvariantCulture,
                $"{age.Hours}h {age.Minutes}m"),
            { TotalMinutes: >= 1 } => string.Create(
                CultureInfo.InvariantCulture,
                $"{age.Minutes}m {age.Seconds}s"),
            _ => string.Create(CultureInfo.InvariantCulture, $"{age.Seconds}s"),
        };
    }
}
