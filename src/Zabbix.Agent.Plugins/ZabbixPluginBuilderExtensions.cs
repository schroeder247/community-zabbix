// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using Community.Zabbix.Hosting;
using Microsoft.Extensions.Configuration;

namespace Community.Zabbix;

/// <summary>
/// Loads plugins into an agent that answers keys, the active or the passive one: each plugin listed by name, from a
/// folder its configuration names, in a load context of its own; its entry registers its item providers as a library's
/// registration does (docs/adr/0008-item-providers-and-plugins.md). The plugins load when this is called, while the
/// agent's registration runs, and a listed plugin that cannot be loaded throws <see cref="InvalidOperationException"/>,
/// so the agent does not start without it. A running agent loads plugins through its items' <c>Register</c>:
/// <c>agent.Items.Register(items =&gt; items.AddPlugins(section))</c>.
/// </summary>
/// <remarks>
/// A plugin runs in the agent's process, with its account. A handler that throws is answered as not supported, as any
/// handler is; a crash on a thread of the plugin's own ends the process. Nothing unloads: a plugin is updated by
/// restarting the process. On Linux and macOS a plugin whose files other accounts can write, or another account than root
/// or the agent's own owns, is refused, as is one under a folder they could replace it from.
/// </remarks>
[SuppressMessage("Design", "CA1034:Nested types should not be visible",
    Justification = "The extension block is C# 14 syntax for extension members; the type the compiler emits for it is not one a caller names.")]
public static class ZabbixPluginBuilderExtensions
{
    private const string Reason = "Plugins load assemblies at run time, which trimming and native AOT do not support.";

    extension<TBuilder>(TBuilder builder) where TBuilder : IZabbixItemsBuilder
    {
        /// <summary>
        /// Loads the plugins a configuration section lists: <c>Path</c> (the folder), <c>Assemblies</c> (the names, an array
        /// or a comma-separated list) and, for each plugin, its settings in the subsection named after it.
        /// </summary>
        /// <param name="configuration">The section, conventionally the agent's own <c>Plugins</c> (<c>Zabbix:ActiveAgents:web-01:Plugins</c>).</param>
        /// <returns>The builder.</returns>
        /// <exception cref="InvalidOperationException">A listed plugin cannot be loaded, or its entry fails to register.</exception>
        /// <example>
        /// <code>
        /// "Plugins": {
        ///   "Path": "/opt/zabbix-dotnet/plugins",
        ///   "Assemblies": [ "SqlServer" ],
        ///   "SqlServer": { "ConnectionString": "Server=db-01;…" }
        /// }
        /// </code>
        /// </example>
        [RequiresUnreferencedCode(Reason)]
        [RequiresDynamicCode(Reason)]
        public TBuilder AddPlugins(IConfiguration configuration)
        {
            ArgumentNullException.ThrowIfNull(configuration);
            return builder.AddPlugins(ZabbixPluginOptions.From(configuration), configuration);
        }

        /// <summary>Loads the plugins <paramref name="options"/> lists, each with no settings of its own.</summary>
        /// <param name="options">The folder and the names.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="InvalidOperationException">A listed plugin cannot be loaded, or its entry fails to register.</exception>
        [RequiresUnreferencedCode(Reason)]
        [RequiresDynamicCode(Reason)]
        public TBuilder AddPlugins(ZabbixPluginOptions options)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(options);
            ZabbixPluginLoader.Load(builder, options, settings: null);
            return builder;
        }

        /// <summary>
        /// Loads the plugins <paramref name="options"/> lists, each with its settings from the subsection of
        /// <paramref name="configuration"/> named after it: <c>configuration:SqlServer</c> is what the <c>SqlServer</c> plugin's entry
        /// receives.
        /// </summary>
        /// <param name="options">The folder and the names.</param>
        /// <param name="configuration">Where each plugin's settings are, one subsection per plugin.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="InvalidOperationException">A listed plugin cannot be loaded, or its entry fails to register; or
        /// <paramref name="options"/> list none and <paramref name="configuration"/>'s <c>Assemblies</c> is a comma-separated list,
        /// which a configuration binder leaves out of the options it fills.</exception>
        [RequiresUnreferencedCode(Reason)]
        [RequiresDynamicCode(Reason)]
        public TBuilder AddPlugins(ZabbixPluginOptions options, IConfiguration configuration)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(options);
            ArgumentNullException.ThrowIfNull(configuration);
            ZabbixPluginLoader.Load(builder, options, configuration);
            return builder;
        }
    }
}
