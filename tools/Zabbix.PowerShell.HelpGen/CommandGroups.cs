// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;

namespace Community.Zabbix.PowerShell.HelpGen;

/// <summary>One task group of the reference index: the commands a reader looks for together.</summary>
/// <param name="Title">The group's heading (<c>Hosts and host groups</c>).</param>
/// <param name="Summary">One sentence on what the group's commands do.</param>
/// <param name="Nouns">The command nouns whose every verb is in the group, in the order the index lists them.</param>
/// <param name="Commands">Single commands in the group, whatever group their noun is in.</param>
internal sealed record CommandGroup(string Title, string Summary, IReadOnlyList<string> Nouns, IReadOnlyList<string> Commands);

/// <summary>
/// The task groups of a module's commands, from the module project's <c>CommandGroups.json</c>: the one place that says
/// under which task the reference index lists a command. A command is in the group that names it, else in the group
/// that names its noun. A command in no group, a group entry that names no command and a command or noun in two groups
/// all fail the build, so the index cannot fall behind the module.
/// </summary>
internal static class CommandGroups
{
    /// <summary>Reads the groups; <paramref name="errors"/> collects what is malformed.</summary>
    /// <param name="json">The text of <c>CommandGroups.json</c>.</param>
    /// <param name="errors">Collects the problems.</param>
    public static IReadOnlyList<CommandGroup> Read(string json, List<string> errors)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentNullException.ThrowIfNull(errors);
        var groups = new List<CommandGroup>();
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            foreach (JsonElement group in document.RootElement.GetProperty("groups").EnumerateArray())
            {
                string title = Text(group, "title");
                string summary = Text(group, "summary");
                if (title.Length == 0 || summary.Length == 0) errors.Add($"a group needs a title and a summary ('{title}')");
                groups.Add(new(title, summary, Names(group, "nouns"), Names(group, "commands")));
            }
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            errors.Add("not a { \"groups\": [ { \"title\", \"summary\", \"nouns\", \"commands\" } ] } document: " + exception.Message);
        }
        return groups;
    }

    /// <summary>Every command with its <see cref="CmdletDoc.Group"/>; <paramref name="errors"/> collects each command
    /// without a group and each group entry without a command.</summary>
    /// <param name="cmdlets">The module's commands.</param>
    /// <param name="groups">The module's groups.</param>
    /// <param name="errors">Collects the problems.</param>
    public static IReadOnlyList<CmdletDoc> Assign(IReadOnlyList<CmdletDoc> cmdlets, IReadOnlyList<CommandGroup> groups, List<string> errors)
    {
        ArgumentNullException.ThrowIfNull(cmdlets);
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(errors);
        var byCommand = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var byNoun = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (CommandGroup group in groups)
        {
            foreach (string command in group.Commands)
            {
                if (!byCommand.TryAdd(command, group.Title)) errors.Add($"{command} is in two groups: '{byCommand[command]}' and '{group.Title}'");
                if (!cmdlets.Any(cmdlet => string.Equals(cmdlet.Name, command, StringComparison.OrdinalIgnoreCase))) errors.Add($"'{group.Title}' names {command}, which is not a command of this module");
            }
            foreach (string noun in group.Nouns)
            {
                if (!byNoun.TryAdd(noun, group.Title)) errors.Add($"the noun {noun} is in two groups: '{byNoun[noun]}' and '{group.Title}'");
                if (!cmdlets.Any(cmdlet => string.Equals(cmdlet.Noun, noun, StringComparison.OrdinalIgnoreCase))) errors.Add($"'{group.Title}' names the noun {noun}, which no command of this module has");
            }
        }
        var assigned = new List<CmdletDoc>(cmdlets.Count);
        foreach (CmdletDoc cmdlet in cmdlets)
        {
            string? group = byCommand.GetValueOrDefault(cmdlet.Name) ?? byNoun.GetValueOrDefault(cmdlet.Noun);
            if (group is null) errors.Add($"{cmdlet.Name} is in no group: add the noun {cmdlet.Noun} (or the command) to a group, so the reference index lists it under a task");
            assigned.Add(cmdlet with { Group = group ?? string.Empty });
        }
        return assigned;
    }

    /// <summary>The commands of <paramref name="group"/> in the index's order: by the group's noun order, a single
    /// command after the nouns, then by verb.</summary>
    /// <param name="group">The group.</param>
    /// <param name="cmdlets">The module's commands, each with its group.</param>
    public static IEnumerable<CmdletDoc> Members(CommandGroup group, IEnumerable<CmdletDoc> cmdlets)
    {
        ArgumentNullException.ThrowIfNull(group);
        List<string> nouns = [.. group.Nouns];
        return cmdlets.Where(cmdlet => string.Equals(cmdlet.Group, group.Title, StringComparison.Ordinal))
            .OrderBy(cmdlet => nouns.FindIndex(noun => string.Equals(noun, cmdlet.Noun, StringComparison.OrdinalIgnoreCase)) is var at and >= 0 ? at : int.MaxValue)
            .ThenBy(cmdlet => cmdlet.Noun, StringComparer.Ordinal)
            .ThenBy(cmdlet => cmdlet.Verb, StringComparer.Ordinal);
    }

    private static string Text(JsonElement group, string name)
        => group.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString()!.Trim() : string.Empty;

    private static List<string> Names(JsonElement group, string name)
        => group.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Array
            ? [.. value.EnumerateArray().Select(item => item.GetString() ?? string.Empty).Where(item => item.Length > 0)]
            : [];
}
