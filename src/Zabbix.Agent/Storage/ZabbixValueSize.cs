// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0

namespace Community.Zabbix.Storage;

/// <summary>What a <see cref="ZabbixValue"/> takes in memory while a store holds it, estimated: its strings are most of it.</summary>
internal static class ZabbixValueSize
{
    // The record, its key's parsed view and its place in a queue, on a 64-bit runtime.
    private const long Fixed = 176;
    private const long LogFixed = 120;

    // A string's header, length and terminator; its characters are two bytes each.
    private const long StringFixed = 24;

    public static long Of(ZabbixValue value)
        => Fixed + OfText(value.HostName) + OfText(value.Key.ToString()) + OfText(value.Value) + (value.Log is { } log ? LogFixed + OfText(log.Source) : 0);

    private static long OfText(string? text) => text is null ? 0 : StringFixed + (2L * text.Length);
}
