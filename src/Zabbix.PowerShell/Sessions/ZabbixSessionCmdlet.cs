// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Sessions;

/// <summary>
/// Give PowerShell an exact array match before conversion to the default string[] -Name.
/// A session's display name can also name another running session of a different kind.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
internal sealed class ZabbixSessionInputAttribute : ArgumentTransformationAttribute
{
    /// <inheritdoc/>
    public override object? Transform(EngineIntrinsics engineIntrinsics, object? inputData)
        => (inputData is PSObject wrapped ? wrapped.BaseObject : inputData) is IZabbixSession session
            ? new IZabbixSession[] { session }
            : inputData;
}

/// <summary>
/// Provides what the <c>ZbxSession</c> commands share: sessions of every kind, selected by name, by kind or as the
/// objects themselves.
/// </summary>
public abstract class ZabbixSessionCmdlet : ZabbixCmdlet
{
    /// <summary>Initializes the command; only the modules' own commands derive from this class.</summary>
    private protected ZabbixSessionCmdlet()
    {
    }

    /// <summary>
    /// The sessions' names (the <c>-Name</c> each was started with), with wildcards. Abstract so the derived command says
    /// whether it is mandatory.
    /// </summary>
    public abstract string[]? Name { get; set; }

    /// <summary>
    /// The sessions themselves, given or piped from <c>Get-ZbxSession</c> or a start's <c>-PassThru</c>, of any kinds
    /// together. One that has stopped is passed over.
    /// </summary>
    [Parameter(Mandatory = true, ValueFromPipeline = true, ParameterSetName = ZabbixParameterSets.Pipeline)]
    [ZabbixSessionInput]
    [ValidateNotNullOrEmpty]
    public IZabbixSession[]? InputObject { get; set; }

    /// <summary>
    /// Only sessions of these kinds: <c>ActiveAgent</c>, <c>PassiveAgent</c>, <c>ActiveProxy</c>, <c>PassiveProxy</c> or
    /// <c>Watch</c>. An agent, a proxy and a watch may have the same name, and this tells them apart.
    /// </summary>
    [Parameter]
    [ValidateNotNullOrEmpty]
    public ZabbixSessionKind[]? Kind { get; set; }

    /// <summary>Whether the command has something to do with <paramref name="session"/>; every session unless a command says less.</summary>
    /// <param name="session">A running session.</param>
    private protected virtual bool Concerns(IZabbixSession session) => true;

    /// <summary>
    /// The running sessions this record selects, each once, oldest first: the piped ones that still run, or those
    /// <see cref="Name"/> selects (every one when it is <see langword="null"/>), of <see cref="Kind"/>. A name without
    /// wildcards that no session has is a non-terminating <c>ObjectNotFound</c> error, and the others are still answered;
    /// a pattern that selects none is no error, as with <c>Get-Process</c>.
    /// </summary>
    private protected IReadOnlyList<IZabbixSession> Selected()
    {
        IZabbixSession[] running = [.. ZabbixContext.Sessions.All.Where(session => (Kind is null || Kind.Contains(session.Kind)) && Concerns(session))];
        if (InputObject is { } given) return [.. running.Where(session => given.Any(asked => ReferenceEquals(asked, session)))];
        IReadOnlyList<IZabbixSession> selected = ZabbixSessionNames.Select(running, Name, out IReadOnlyList<string> missing);
        foreach (string name in missing)
            WriteError(new ErrorRecord(new ItemNotFoundException($"no {(Kind is null ? "session" : string.Join(" or ", Kind) + " session")} is named '{name}'"), "ZabbixSessionNotFound", ErrorCategory.ObjectNotFound, name));
        return selected;
    }
}
