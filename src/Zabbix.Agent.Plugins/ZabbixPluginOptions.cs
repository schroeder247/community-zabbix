// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Microsoft.Extensions.Configuration;

namespace Community.Zabbix;

/// <summary>
/// Which plugins an agent loads, and from where: Zabbix's <c>LoadModulePath</c> and <c>LoadModule</c> lines, or agent
/// 2's <c>Plugins.&lt;Name&gt;.System.Path</c>. Only the plugins <see cref="Assemblies"/> names are loaded; a file in the
/// folder that nothing lists is never opened. A configuration binder fills it from a section's <c>Path</c> and
/// <c>Assemblies</c>, an array: a binder leaves a comma-separated list out, which <c>AddPlugins(options, configuration)</c>
/// refuses when its section holds one. Each plugin's own settings go to <c>AddPlugins</c> beside it.
/// </summary>
public sealed class ZabbixPluginOptions
{
    /// <summary>
    /// Gets or sets the folder the plugins are in: one subfolder per plugin, <c>&lt;Path&gt;/&lt;Name&gt;/</c>, holding
    /// the output of <c>dotnet publish</c> for the plugin's project, its assembly <c>&lt;Name&gt;.dll</c> among it.
    /// Required when <see cref="Assemblies"/> names a plugin.
    /// </summary>
    public string? Path { get; set; }

    /// <summary>
    /// Gets the plugins to load, in order, each by its assembly's name: <c>SqlServer</c> loads
    /// <c>&lt;Path&gt;/SqlServer/SqlServer.dll</c>.
    /// </summary>
    public IList<string> Assemblies { get; } = [];

    /// <summary>What a configuration section lists: <c>Path</c>, and <c>Assemblies</c> as an array or a comma-separated list.</summary>
    /// <param name="configuration">The section.</param>
    internal static ZabbixPluginOptions From(IConfiguration configuration)
    {
        var options = new ZabbixPluginOptions { Path = configuration["Path"] };
        IConfigurationSection assemblies = configuration.GetSection("Assemblies");
        IEnumerable<string?> names = assemblies.Value is { } list
            ? list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : assemblies.GetChildren().Select(name => name.Value);
        foreach (string? name in names)
            if (name is not null)
                options.Assemblies.Add(name);
        return options;
    }
}
