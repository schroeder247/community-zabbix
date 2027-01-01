// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix.PowerShell.Diagnostics;
using Community.Zabbix.PowerShell.Sessions;
using Community.Zabbix.Proxy;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// Represents a proxy kept running as a session, active (<see cref="ZabbixActiveProxySession"/>) or passive
/// (<see cref="ZabbixPassiveProxySession"/>): what the commands that serve both kinds act on. Each kind takes data
/// providers, a task handler and history values in the same way, and differs only in who opens the connection.
/// </summary>
public abstract class ZabbixProxySession : IZabbixSessionKind<ZabbixProxySession>, IZabbixLoggedSession
{
    private protected ZabbixProxySession(string name, DateTimeOffset started)
    {
        Name = name;
        Started = started;
    }

    /// <inheritdoc/>
    public string Name { get; }

    /// <inheritdoc/>
    public abstract ZabbixSessionKind Kind { get; }

    /// <inheritdoc/>
    public DateTimeOffset Started { get; }

    /// <summary>The names of the registered data providers, in the order they are asked for a page.</summary>
    public abstract IReadOnlyList<string> DataProviders { get; }

    /// <summary>Whether a task handler is registered (<c>Register-ZbxProxyTaskHandler</c>); without one the server's tasks fail.</summary>
    public abstract bool HasTaskHandler { get; }

    /// <summary>The session's name, so the object binds where a name goes and reads as its name in a string.</summary>
    /// <returns><see cref="Name"/>.</returns>
    public override string ToString() => Name;

    /// <inheritdoc/>
    static string IZabbixSessionKind<ZabbixProxySession>.KindName => "proxy";

    /// <summary>What the store takes: a value of an enabled item of a monitored host in the configuration held now.</summary>
    internal abstract ZabbixProxyAdmission Admission { get; }

    /// <summary>The store the server's data comes from; where <c>Write-ZbxProxyHistory</c> writes.</summary>
    internal abstract ZabbixStore<ZabbixValue>? Store { get; }

    /// <summary>The bridge from the session's own loggers to whichever command next flushes it.</summary>
    internal abstract ZabbixPowerShellLoggerProvider Logs { get; }

    /// <inheritdoc/>
    ZabbixPowerShellLoggerProvider IZabbixLoggedSession.Logs => Logs;

    /// <summary>Registers <paramref name="script"/> as the provider <paramref name="providerName"/>, in place of one already under that name.</summary>
    /// <param name="providerName">The provider's name.</param>
    /// <param name="script">What answers with a page.</param>
    /// <param name="arguments">The values it receives after the configuration.</param>
    internal abstract void RegisterDataProvider(string providerName, ZabbixHandlerScript script, IReadOnlyList<object?> arguments);

    /// <summary>Takes the data provider under <paramref name="providerName"/> away; <see langword="false"/> when there is none.</summary>
    /// <param name="providerName">The provider's name.</param>
    internal abstract bool UnregisterDataProvider(string providerName);

    /// <summary>Registers <paramref name="script"/> as what runs the server's tasks, in place of the earlier one.</summary>
    /// <param name="script">What runs a task.</param>
    /// <param name="arguments">The values it receives after the task.</param>
    internal abstract void RegisterTaskHandler(ZabbixHandlerScript script, IReadOnlyList<object?> arguments);

    /// <summary>Takes the task handler away; <see langword="false"/> when none is registered.</summary>
    internal abstract bool UnregisterTaskHandler();

    private protected abstract ValueTask StopAsync();

    /// <summary>
    /// Stops the session. Implemented explicitly: the session is the runspace's, stopped by <c>Stop-ZbxSession</c>, so a
    /// script holding it has no <c>DisposeAsync()</c> that would leave it listed after it stopped.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1033:Interface methods should be callable by child types", Justification = "The module's own two sessions derive from this class, and override StopAsync; no other type can (its constructor is private protected).")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA1816:Dispose methods should call SuppressFinalize", Justification = "No session has a finalizer, and no type outside the module derives from one.")]
    ValueTask IAsyncDisposable.DisposeAsync() => StopAsync();
}
