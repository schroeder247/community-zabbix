// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// The module's ids are plain numbers (a pipeline reads <c>-Id 10084</c>, and a record's id binds by property name), where
/// the SDK types each object's id (docs/adr/0034-typed-ids.md). The generated commands pass what the SDK answers through
/// <c>Of</c>, which takes either: a typed id gives its number, a number stays itself, so a command need not know which.
/// </summary>
internal static class ZabbixIdValues
{
    // Match the SDK's decimal grammar where a string could also be a name. Even NumberStyles.None accepts trailing NULs.
    public static bool TryParse(string? text, out ulong id)
    {
        id = 0;
        return !string.IsNullOrEmpty(text) && text[^1] != '\0' && ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out id);
    }

    // The ids among names, for an object whose only name is its id.
    public static IEnumerable<ulong> Among(IReadOnlyList<string> names)
    {
        foreach (string name in names)
            if (TryParse(name, out ulong id)) yield return id;
    }

    // The macro names among names: no macro has a name that isn't one.
    public static IEnumerable<ZabbixMacroName> Macros(IReadOnlyList<string> names)
    {
        foreach (string name in names)
            if (ZabbixMacroName.TryParse(name, out ZabbixMacroName macro)) yield return macro;
    }

    public static ulong Of(ulong id) => id;

    public static ulong Of<TId>(TId id)
        where TId : struct, IZabbixId<TId>
        => id.Value;

    public static ulong? Of(ulong? id) => id;

    public static ulong? Of<TId>(TId? id)
        where TId : struct, IZabbixId<TId>
        => id?.Value;

    public static IReadOnlyList<ulong> Of(IReadOnlyList<ulong> ids) => ids;

    public static IReadOnlyList<ulong> Of<TId>(IReadOnlyList<TId> ids)
        where TId : struct, IZabbixId<TId>
        => [.. ids.Select(static id => id.Value)];

    public static IReadOnlyList<TId>? Ids<TId>(IReadOnlyList<ulong>? ids)
        where TId : struct, IZabbixId<TId>
        => ids is null ? null : [.. ids.Select(TId.FromUInt64)];

    // -Id as the base commands read it: the typed parameter's numbers, and back.
    public static ulong[]? Numbers<TId>(TId[]? ids)
        where TId : struct, IZabbixId<TId>
        => ids is null ? null : [.. ids.Select(static id => id.Value)];

    public static TId[]? Typed<TId>(ulong[]? ids)
        where TId : struct, IZabbixId<TId>
        => ids is null ? null : [.. ids.Select(TId.FromUInt64)];

    public static Task<IReadOnlyList<ulong>> OfAsync(Task<IReadOnlyList<ulong>> ids) => ids;

    public static async Task<IReadOnlyList<ulong>> OfAsync<TId>(Task<IReadOnlyList<TId>> ids)
        where TId : struct, IZabbixId<TId>
        => Of(await ids.ConfigureAwait(false));
}
