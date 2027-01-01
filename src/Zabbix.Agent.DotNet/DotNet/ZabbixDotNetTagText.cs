// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0

namespace Community.Zabbix.DotNet;

/// <summary>
/// Reads a series' tags as the runtime's metrics event source writes them: <c>name=value,name=value</c>, sorted by name
/// ordinally, each value its <c>ToString()</c>, nothing escaped (dotnet/runtime, <c>AggregatorStore.cs</c> and
/// <c>Helpers.FormatTags</c>). A value holding <c>,</c> or <c>=</c> makes the text ambiguous, so a comma splits two tags only
/// where the text after it, up to the next <c>=</c>, is a name that sorts after the previous one; and when the instrument's
/// tags are known (declared, or the documented order), a known name splits before an unknown one, which splits only when no
/// known name follows.
/// </summary>
internal static class ZabbixDotNetTagText
{
    /// <summary>Reads <paramref name="text"/> into tags, in its order.</summary>
    /// <param name="text">The tags' text; empty for none.</param>
    /// <param name="known">The instrument's known tag names; <see langword="null"/> when none are known.</param>
    /// <returns>The tags, or <see langword="null"/> when the text doesn't make tags with distinct, increasing names.</returns>
    public static KeyValuePair<string, string>[]? Parse(string text, IReadOnlySet<string>? known)
    {
        if (text.Length == 0) return [];
        var tags = new List<KeyValuePair<string, string>>();
        int at = 0;
        while (at < text.Length)
        {
            int equals = text.IndexOf('=', at);
            if (equals <= at) return null;                                             // no name, or no value
            string name = text[at..equals];
            if (name.Contains(',', StringComparison.Ordinal)) return null;
            if (tags.Count > 0 && string.CompareOrdinal(name, tags[^1].Key) <= 0) return null;
            int end = ValueEnd(text, equals + 1, name, known);
            tags.Add(new KeyValuePair<string, string>(name, text[(equals + 1)..end]));
            at = end + 1;
        }
        return [.. tags];
    }

    // Where the value that starts at `from` ends: the comma before the next tag, or the text's end.
    private static int ValueEnd(string text, int from, string name, IReadOnlySet<string>? known)
    {
        int? unknownSplit = null;
        for (int comma = text.IndexOf(',', from); comma >= 0; comma = text.IndexOf(',', comma + 1))
        {
            if (NextName(text, comma) is not { } next || string.CompareOrdinal(next, name) <= 0) continue;
            if (known is null || known.Contains(next)) return comma;
            unknownSplit ??= comma;                                                       // an unknown name: only if no known one follows
        }
        return unknownSplit ?? text.Length;
    }

    // The name a tag starting after `comma` would have: the text up to the next '=', when it holds no comma.
    private static string? NextName(string text, int comma)
    {
        int equals = text.IndexOf('=', comma + 1);
        if (equals <= comma + 1) return null;
        string name = text[(comma + 1)..equals];
        return name.Contains(',', StringComparison.Ordinal) ? null : name;
    }
}
