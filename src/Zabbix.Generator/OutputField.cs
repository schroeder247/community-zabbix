// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Generator;

/// <summary>
/// A field a select option takes (its <c>API_OUTPUT</c> rule's <c>in</c>), and the versions that take it when not every
/// version with a list does: <see cref="Since"/> the first, <see cref="Removed"/> the first that no longer does.
/// </summary>
internal sealed record OutputField(string Wire, string? Since, string? Removed)
{
    /// <summary>
    /// The sentence that documents what <paramref name="field"/>, a select option, takes, the same for the SDK's member and
    /// the cmdlet's parameter; empty when it has no list.
    /// </summary>
    public static string Sentence(FieldDescription field)
    {
        if (field.OutputFields.Length == 0) return string.Empty;
        var names = new List<string>();
        foreach (IGrouping<string, OutputField> wire in field.OutputFields.GroupBy(f => f.Wire, StringComparer.Ordinal))
        {
            string[] edges = [.. wire.Where(f => f.Since is not null || f.Removed is not null).Select(Edge)];
            names.Add(edges.Length == 0 || edges.Length < wire.Count() ? wire.Key : wire.Key + " (" + string.Join("; ", edges) + ")");
        }
        string list = names.Count == 1 ? names[0] : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1];
        string sentence = "A field list takes only " + list + "; the server refuses any other field.";
        return field.OutputFieldsSince is { } since ? sentence + " Before Zabbix " + since + " it takes any field." : sentence;
    }

    private static string Edge(OutputField f) => (f.Since, f.Removed) switch
    {
        ({ } since, { } removed) => "Zabbix " + since + " up to " + removed,
        ({ } since, null) => "Zabbix " + since + " and later",
        (null, { } removed) => "before Zabbix " + removed,
        _ => string.Empty,
    };
}
