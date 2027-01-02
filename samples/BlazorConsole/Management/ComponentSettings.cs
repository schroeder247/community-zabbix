// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace BlazorConsole.Management;

/// <summary>
/// What the page lets a person set for an agent or a proxy. The SDK checks the values when it's
/// built, and says what's wrong.
/// </summary>
/// <remarks>
/// The properties have setters because the configuration binding source generator doesn't bind
/// init-only ones.
/// </remarks>
public sealed record ComponentSettings
{
    /// <summary>
    /// Gets or sets what it is. It never changes: another kind is another agent or proxy.
    /// </summary>
    public ComponentKind Kind { get; set; }

    /// <summary>
    /// Gets or sets its name: an agent's host, or a proxy's name, as the server knows it.
    /// </summary>
    public string Name { get; set; } = "";

    /// <summary>
    /// Gets or sets a value indicating whether it runs, now and after the application starts again.
    /// </summary>
    public bool Runs { get; set; } = true;

    /// <summary>
    /// Gets or sets the servers: each one an agent reports to, every node of the HA cluster an
    /// active proxy reports to, or who may configure a passive proxy. A passive agent has none.
    /// </summary>
    public IReadOnlyList<string> Servers { get; set; } = [];

    /// <summary>Gets or sets the port a passive agent or a proxy listens on.</summary>
    public int Port { get; set; }

    /// <summary>
    /// Gets or sets who may connect to that port: addresses, networks and DNS names.
    /// </summary>
    public IReadOnlyList<string> AllowedPeers { get; set; } = [];

    /// <summary>
    /// Gets or sets a value indicating whether an active or passive agent answers Zabbix's own keys
    /// too.
    /// </summary>
    public bool AnswersZabbixKeys { get; set; } = true;

    /// <summary>
    /// Gets or sets the keys an active or passive agent refuses, each as a <c>DenyKey</c> pattern.
    /// </summary>
    public IReadOnlyList<string> DeniedKeys { get; set; } = [];

    /// <summary>Gets or sets how many seconds a push agent waits between two values.</summary>
    public int IntervalSeconds { get; set; } = 30;

    /// <summary>
    /// Gets or sets how many hours a proxy keeps a value the server hasn't taken.
    /// </summary>
    public int OfflineHours { get; set; } = 1;

    /// <summary>
    /// Gets or sets the server's major and minor version, which a passive proxy can't ask it for.
    /// </summary>
    public string ServerVersion { get; set; } = "7.0";

    /// <summary>Gets a value indicating whether it's a proxy.</summary>
    public bool IsProxy => Kind is ComponentKind.ActiveProxy or ComponentKind.PassiveProxy;

    /// <summary>Gets a value indicating whether it opens a port.</summary>
    public bool Listens => IsProxy || Kind == ComponentKind.PassiveAgent;

    /// <summary>
    /// Gets a value indicating whether it answers item keys that a server asks for.
    /// </summary>
    public bool AnswersKeys => Kind is ComponentKind.ActiveAgent or ComponentKind.PassiveAgent;

    /// <summary>Settings to start from, with the ports Zabbix gives each kind.</summary>
    /// <param name="kind">What it is.</param>
    /// <returns>The settings, without a name.</returns>
    public static ComponentSettings For(ComponentKind kind) => new()
    {
        Kind = kind,
        Port = kind switch
        {
            ComponentKind.PassiveAgent => 10050,
            ComponentKind.ActiveProxy or ComponentKind.PassiveProxy => 10051,
            _ => 0,
        },
    };
}
