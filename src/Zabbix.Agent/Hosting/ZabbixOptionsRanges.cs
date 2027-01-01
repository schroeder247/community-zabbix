// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Buffers;
using System.ComponentModel.DataAnnotations;

namespace Community.Zabbix.Hosting;

/// <summary>
/// The range checks of the hosts' options, for their <see cref="IValidatableObject.Validate"/>: <c>[Range]</c> over a
/// <see cref="TimeSpan"/> converts its bounds through a type converter, which is not trim-safe, so the bounds are code.
/// The longest a duration may be is what a <see cref="CancellationTokenSource"/> and a <see cref="PeriodicTimer"/> take.
/// </summary>
internal static class ZabbixOptionsRanges
{
    /// <summary>The longest duration a timer or a deadline takes (<see cref="int.MaxValue"/> milliseconds, about 24.8 days).</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromMilliseconds(int.MaxValue);

    /// <summary>A hybrid store's <c>MemoryBufferAge</c>: Zabbix's <c>ProxyMemoryBufferAge</c>, 600 to 864,000 seconds, and no longer than the values are kept.</summary>
    /// <param name="value">The age.</param>
    /// <param name="member">The option's name.</param>
    /// <param name="kept">How long the values are kept, when there is a limit.</param>
    /// <returns>What is wrong with it, or <see langword="null"/>.</returns>
    public static ValidationResult? MemoryBufferAge(TimeSpan value, string member, TimeSpan? kept = null)
    {
        TimeSpan longest = TimeSpan.FromDays(10);
        return Duration(value, member, longest: kept < longest ? kept : longest, shortest: TimeSpan.FromMinutes(10));
    }

    // The longest host name Zabbix takes, and the characters it allows (zabbix_agentd.conf's Hostname).
    private const int MostHostNameLength = 128;
    private static readonly SearchValues<char> s_hostNameCharacters = SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789 ._-");

    /// <summary>
    /// A failure when <paramref name="value"/> is not above zero (or, with <paramref name="zeroAllowed"/>, below it; or below
    /// <paramref name="shortest"/>, when given) or beyond <paramref name="longest"/>.
    /// </summary>
    public static ValidationResult? Duration(TimeSpan value, string member, bool zeroAllowed = false, TimeSpan? longest = null, TimeSpan? shortest = null)
    {
        TimeSpan most = longest ?? Longest;
        bool low = shortest is { } least ? value < least : zeroAllowed ? value < TimeSpan.Zero : value <= TimeSpan.Zero;
        string floor = shortest is { } at ? $"at least {at}" : zeroAllowed ? "zero or more" : "more than zero";
        return low || value > most
            ? new ValidationResult($"{member} must be {floor} and at most {most}; it is {value}.", [member])
            : null;
    }

    /// <summary>
    /// A failure when <paramref name="value"/> is not whole seconds from <paramref name="least"/> to <paramref name="most"/>,
    /// as Zabbix's configuration parameter <paramref name="parameter"/> takes it.
    /// </summary>
    public static ValidationResult? Seconds(TimeSpan value, string member, int least, int most, string parameter)
        => value.Ticks % TimeSpan.TicksPerSecond != 0 || value < TimeSpan.FromSeconds(least) || value > TimeSpan.FromSeconds(most)
            ? new ValidationResult($"{member} must be whole seconds from {least} to {most}, as Zabbix's {parameter} is; it is {value}.", [member])
            : null;

    /// <summary>
    /// A failure when <paramref name="value"/> is not a host name Zabbix takes (zabbix_agentd.conf's <c>Hostname</c>): one
    /// to 128 characters, each an ASCII letter or digit, a space, '.', '_' or '-'.
    /// </summary>
    public static ValidationResult? HostName(string? value, string member)
    {
        if (string.IsNullOrEmpty(value)) return new ValidationResult($"{member} must be set: it is the host as the Zabbix server knows it.", [member]);
        if (value.Length > MostHostNameLength)
            return new ValidationResult($"{member} is {value.Length} characters long, and a Zabbix host name is at most {MostHostNameLength}.", [member]);
        int wrong = value.AsSpan().IndexOfAnyExcept(s_hostNameCharacters);
        return wrong < 0 ? null
            : new ValidationResult($"{member} \"{value}\" has '{value[wrong]}', and a Zabbix host name has only letters, digits, spaces, '.', '_' and '-'.", [member]);
    }

    /// <summary>A failure when <paramref name="rules"/> are not Zabbix's <c>AllowKey</c>/<c>DenyKey</c> lines (<see cref="ZabbixKeyRules.Parse"/>).</summary>
    public static ValidationResult? KeyRules(IEnumerable<string> rules, string member)
    {
        try
        {
            _ = ZabbixKeyRules.Parse(rules);
            return null;
        }
        catch (FormatException invalid)
        {
            return new ValidationResult($"{member}: {invalid.Message}", [member]);
        }
    }

    /// <summary>The failures among <paramref name="checks"/>.</summary>
    public static IEnumerable<ValidationResult> Failures(params ValidationResult?[] checks)
    {
        foreach (ValidationResult? check in checks)
            if (check is not null) yield return check;
    }
}
