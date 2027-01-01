// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections;
using System.Globalization;
using System.Management.Automation;
using Microsoft.Extensions.Configuration;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// The parameters both agent starters take: the session's name, the host name, and the TLS words of
/// <see cref="ZabbixTlsCmdlet"/>; the active agent adds <c>-Tls</c> (Zabbix's <c>TLSConnect</c>), the passive agent
/// <c>-TlsAccept</c>.
/// </summary>
public abstract class ZabbixAgentSessionCommand : ZabbixTlsCmdlet
{
    /// <summary>Initializes the command; only the modules' own commands derive from this class.</summary>
    private protected ZabbixAgentSessionCommand()
    {
    }

    /// <summary>The name this session is kept under; unique among the runspace's agent sessions, active and passive alike.</summary>
    [Parameter(Mandatory = true, Position = 0)]
    [ValidateNotNullOrWhiteSpace]
    public string Name { get; set; } = null!;

    /// <summary>
    /// What <c>agent.hostname</c> answers, and (for an active agent) the host the server assigns items to: the machine's host
    /// name when omitted, as Zabbix's agent answers it (the whole name on Linux and macOS, the NetBIOS name on Windows).
    /// </summary>
    [Parameter]
    [ValidateNotNullOrWhiteSpace]
    public string HostName { get; set; } = new ZabbixActiveAgentOptions().HostName;   // the SDK's default, the machine's host name

    /// <summary>
    /// The settings a Zabbix agent configuration file holds for this kind of agent, given by <c>-Path</c>: the section the SDK's
    /// options bind. Ends the command when the file can't be read, or holds none of them.
    /// </summary>
    /// <param name="path">The file's full path.</param>
    /// <param name="agents"><c>ActiveAgents</c> or <c>PassiveAgents</c>.</param>
    /// <param name="parameter">The parameter of the file without which Zabbix's agent runs no such checks.</param>
    private protected IConfigurationSection ReadAgentFile(string path, string agents, string parameter)
    {
        // The row's name is the file's alone: a session's name may hold a ':', which a configuration key can't.
        const string Row = "file";
        IConfigurationSection? settings = null;
        try
        {
            settings = new ConfigurationBuilder().AddZabbixAgentFile(path, Row).Build().GetSection($"{ZabbixConfigurationSections.Section}:{agents}:{Row}");
        }
        catch (Exception failure) when (failure is FormatException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // The provider wraps what the reader said; the reader's words name the file, the line and the parameter.
            Exception said = failure is InvalidDataException { InnerException: { } inner } ? inner : failure;
            ThrowTerminatingError(new ErrorRecord(said, "ZabbixAgentFileInvalid", said is FormatException ? ErrorCategory.InvalidData : ErrorCategory.ReadError, path));
        }
        if (settings?.Exists() != true)
        {
            ThrowTerminatingError(new ErrorRecord(new InvalidDataException($"The file sets no {parameter}, so Zabbix's agent runs no {(agents == ZabbixConfigurationSections.ActiveAgents ? "active" : "passive")} checks with it: {path}"),
                "ZabbixAgentFileInvalid", ErrorCategory.InvalidData, path));
        }
        return settings!;
    }

    /// <summary>Whether the parameter was given, so it wins over the file's setting.</summary>
    /// <param name="parameter">The parameter's name.</param>
    private protected bool Given(string parameter) => MyInvocation.BoundParameters.ContainsKey(parameter);

    /// <summary>Writes the session to the pipeline.</summary>
    [Parameter]
    public SwitchParameter PassThru { get; set; }

    /// <summary>
    /// Handlers the agent answers from its first check: <c>New-ZbxAgentHandler</c>'s bindings, put in its table before it
    /// starts. A handler that <c>Register-ZbxAgentHandler</c> adds after the start answers from then on, so a check
    /// before it is sent as not supported. A binding for a built-in key answers in its place, as an application's own key
    /// does: unregistering it leaves the key unanswered.
    /// </summary>
    [Parameter]
    [ValidateNotNull]
    public ZabbixAgentHandlerBinding[] Handler { get; set; } = [];

    /// <summary>
    /// Which keys the agent answers, as lines of Zabbix's agent configuration, tried in order, the first that matches
    /// deciding: <c>'AllowKey=vfs.file.*[*]', 'DenyKey=*'</c>. In a pattern <c>*</c> matches any characters, in the name
    /// or in a parameter. Without it the agent answers every key but <c>system.run</c>, as Zabbix's agents do. A denied
    /// key is answered as one nobody answers.
    /// </summary>
    [Parameter]
    [ValidateNotNullOrEmpty]
    public string[]? KeyRule { get; set; }

    /// <summary>
    /// Leaves out the bundled items, Zabbix's own system, process, file, network and web keys: the session answers the
    /// four keys every agent answers, its scriptblock handlers and its plugins only.
    /// </summary>
    [Parameter]
    public SwitchParameter NoBundledItems { get; set; }

    /// <summary>
    /// <see cref="Handler"/>, each binding's scriptblock taken as this command's session gives it where
    /// <c>New-ZbxAgentHandler</c> did not take it already (<see cref="ZabbixCmdlet.CaptureScript"/>). On the pipeline thread.
    /// </summary>
    /// <summary>A key given without <c>-PskIdentity</c> goes by the host's name, as the SDK's <c>WithPsk(key)</c> takes its agent's.</summary>
    private protected override string? DefaultPskIdentity => HostName;

    /// <summary>
    /// Ends the command with <paramref name="failure"/>: an argument that cannot be used, said before the command asks to
    /// be confirmed or starts anything, and terminating, as an argument that does not bind is.
    /// </summary>
    /// <param name="failure">What is wrong with the argument.</param>
    private protected void RefuseArguments(ZabbixParameterException failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        ThrowTerminatingError(ZabbixErrors.From(failure, failure.ParamName));
    }

    private protected IReadOnlyList<ZabbixAgentHandlerBinding> CapturedHandlers()
        => [.. Handler.Select(binding => binding.Script is null ? binding with { Script = CaptureScript(binding.ScriptBlock) } : binding)];

    // The key rules and the bundled items, as the agent's options take them.
    private protected void ApplyKeys(IList<string> keyRules, Action<bool> bundled)
    {
        // -KeyRule is the whole list: the file's rules are tried in order too, and two lists joined would let one hide the other.
        if (KeyRule is not null) keyRules.Clear();
        foreach (string rule in KeyRule ?? []) keyRules.Add(rule);
        bundled(!NoBundledItems.IsPresent);
    }

    /// <summary>
    /// Plugins to load into the agent, by name: each a folder under <c>-PluginPath</c> holding a plugin's
    /// <c>dotnet publish</c> output, whose item keys the agent then answers beside the built-in keys and the session's
    /// scriptblock handlers. A plugin that cannot be loaded fails the start, and a plugin whose files other accounts can
    /// write is refused on Linux and macOS.
    /// </summary>
    [Parameter]
    [ValidateNotNullOrEmpty]
    public string[]? Plugin { get; set; }

    /// <summary>The folder the plugins <c>-Plugin</c> names are in.</summary>
    [Parameter]
    [ValidateNotNullOrWhiteSpace]
    public string? PluginPath { get; set; }

    /// <summary>
    /// Each plugin's settings, under its name: <c>@{ SqlServer = @{ ConnectionString = '…' } }</c>. A nested hashtable
    /// is a configuration section, as a JSON object is.
    /// </summary>
    [Parameter]
    public Hashtable? PluginSetting { get; set; }

    // The plugins -Plugin lists, as an application's AddPlugins takes them; null when none is listed. -Plugin with nowhere
    // to load from ends the command: an argument that cannot be used, as one that does not bind.
    private protected bool TryPluginOptions(out ZabbixPluginOptions? plugins, out IConfiguration? settings)
    {
        plugins = null;
        settings = null;
        if (Plugin is null) return true;
        if (PluginPath is null)
        {
            ThrowTerminatingError(new ErrorRecord(new ArgumentException("-Plugin needs -PluginPath, the folder the plugins are in."),
                "ZabbixPluginPathMissing", ErrorCategory.InvalidArgument, Plugin));
            return false;
        }
        plugins = new ZabbixPluginOptions { Path = SessionState.Path.GetUnresolvedProviderPathFromPSPath(PluginPath) };
        foreach (string name in Plugin) plugins.Assemblies.Add(name);
        settings = new ConfigurationBuilder().AddInMemoryCollection(Flatten(PluginSetting, prefix: null)).Build();
        return true;
    }

    // A hashtable as configuration keys: nested hashtables are sections (SqlServer:ConnectionString), a list's items
    // are numbered (Assemblies:0), and a value is its invariant text.
    private static IEnumerable<KeyValuePair<string, string?>> Flatten(IDictionary? table, string? prefix)
    {
        if (table is null) yield break;
        foreach (DictionaryEntry entry in table)
        {
            string key = prefix is null ? Convert.ToString(entry.Key, CultureInfo.InvariantCulture)! : prefix + ":" + Convert.ToString(entry.Key, CultureInfo.InvariantCulture);
            object? value = entry.Value is PSObject wrapped ? wrapped.BaseObject : entry.Value;
            if (value is IDictionary section)
            {
                foreach (KeyValuePair<string, string?> nested in Flatten(section, key)) yield return nested;
            }
            else if (value is IEnumerable list and not string)
            {
                int index = 0;
                foreach (object? item in list)
                    yield return new(key + ":" + (index++).ToString(CultureInfo.InvariantCulture), Convert.ToString(item is PSObject p ? p.BaseObject : item, CultureInfo.InvariantCulture));
            }
            else
            {
                yield return new(key, Convert.ToString(value, CultureInfo.InvariantCulture));
            }
        }
    }

    private protected bool NameInUse<TSession>() where TSession : class, IZabbixSession
    {
        if (!ZabbixContext.Sessions.TryGet(Name, out TSession? _)) return false;
        WriteError(new ErrorRecord(new InvalidOperationException($"an agent session named '{Name}' is already running"), "ZabbixAgentNameInUse", ErrorCategory.ResourceExists, Name));
        return true;
    }
}
