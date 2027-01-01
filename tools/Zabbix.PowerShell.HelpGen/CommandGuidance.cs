// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0

namespace Community.Zabbix.PowerShell.HelpGen;

/// <summary>Reader guidance shared by the installed MAML and the generated reference pages.</summary>
internal static class CommandGuidance
{
    internal static IReadOnlyList<CmdletDoc> Apply(IReadOnlyList<CmdletDoc> commands)
    {
        // Only match an exact output type, including its array element form. A similar name
        // (such as a create request beside an update request) cannot establish compatibility.
        ILookup<string, string> builders = commands.Where(IsBuilder)
            .SelectMany(command => command.OutputTypes.Select(type => (Type: type, command.Name)))
            .ToLookup(pair => pair.Type, pair => pair.Name, StringComparer.Ordinal);
        return [.. commands.Select(command => Describe(command, builders))];
    }

    internal static bool IsBuilder(CmdletDoc command) =>
        command.Verb == "New" && command.Synopsis.StartsWith("Builds ", StringComparison.Ordinal);

    private static CmdletDoc Describe(CmdletDoc command, ILookup<string, string> builders)
    {
        var related = new HashSet<string>(StringComparer.Ordinal);
        List<ParameterDoc> parameters = [];
        foreach (ParameterDoc parameter in command.Parameters)
        {
            string text = parameter.Description;
            if (!parameter.Hidden)
            {
                string type = parameter.DisplayType;
                foreach (string builder in builders[type.EndsWith("[]", StringComparison.Ordinal) ? type[..^2] : type])
                {
                    if (builder == command.Name) continue;
                    related.Add(builder);
                    if (!text.Contains(builder, StringComparison.Ordinal)) text += $" Use {builder} to build a value for this parameter.";
                }
                if (!parameter.Uses.Any(use => use.ValueFromPipeline || use.ValueFromPipelineByPropertyName)
                    && text.Contains("piped", StringComparison.OrdinalIgnoreCase))
                    text += $" The command handles incoming objects separately. PowerShell does not bind the pipeline directly to -{parameter.Name}.";
            }
            parameters.Add(parameter with { Description = text });
        }

        string description = command.Description;
        if (command.SupportsShouldProcess && !description.Contains("-WhatIf", StringComparison.OrdinalIgnoreCase))
            description += " Use -WhatIf to preview the operation before applying it.";
        bool pipeline = parameters.Any(parameter => parameter.Uses.Any(use => use.ValueFromPipeline || use.ValueFromPipelineByPropertyName));
        string? notes = null;
        List<string> topics = [];
        if (pipeline || command.SupportsPaging)
        {
            topics.Add("about_Community.Zabbix_Pipeline");
            notes = "For longer multi-item operations, use -ProgressAction SilentlyContinue to hide progress for this command.";
        }
        if (command.SupportsPaging) topics.Add("about_Community.Zabbix_Filters");
        if (related.Count > 0 || IsBuilder(command)) topics.Add("about_Community.Zabbix_Properties");
        if (command.SupportsShouldProcess) topics.Add("about_Community.Zabbix_ErrorHandling");
        if (command.Noun.Contains("Session", StringComparison.Ordinal) || parameters.Any(parameter => parameter.Name == "Session"))
            topics.Add("about_Community.Zabbix_Sessions");
        if (command.Setup is { HasPrerequisites: true }) topics.Add("about_Community.Zabbix_Examples");

        return command with { Description = description, Notes = notes, Parameters = parameters, Builders = related, Topics = topics };
    }
}
