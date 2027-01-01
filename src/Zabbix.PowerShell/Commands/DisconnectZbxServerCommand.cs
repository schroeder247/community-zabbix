// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Closes a connection and removes it from the session.</para>
/// <para type="description">Closes the connection given (the current one by default): the object Connect-ZbxServer
/// -PassThru wrote or Get-ZbxContext holds, piped or as -Connection, or its name, as every command's -Connection takes it.
/// -Name closes a connection by its name, and a name no connection has is a non-terminating error there, so a script's
/// cleanup can close a connection only if it is there (-ErrorAction SilentlyContinue). A call still in flight on the
/// connection finishes first. A connection that logged in with <c>-Credential</c> is logged out (<c>user.logout</c>) before the
/// command returns, so its session does not wait on the server to expire; Ctrl+C stops the wait, not the logout. A
/// logout that fails is logged and the session is left to expire.</para>
/// </summary>
[Cmdlet(VerbsCommunications.Disconnect, "ZbxServer", DefaultParameterSetName = ByConnection)]
public sealed class DisconnectZbxServerCommand : ZabbixCmdlet
{
    private const string ByConnection = "ByConnection";

    /// <summary>The connection to close: a connection name from <c>Get-ZbxContext</c>, or the connection object. The current server when omitted.</summary>
    [Parameter(Position = 0, ValueFromPipeline = true, ParameterSetName = ByConnection)]
    [ZabbixConnectionTransformation]
    [ZabbixConnectionCompleter]
    public ZabbixConnection? Connection { get; set; }

    /// <summary>The name of the connection to close; a name no connection has is a non-terminating error.</summary>
    [Parameter(Mandatory = true, ValueFromPipelineByPropertyName = true, ParameterSetName = ZabbixParameterSets.ByName)]
    [ValidateNotNullOrWhiteSpace]
    [ZabbixConnectionCompleter]
    public string? Name { get; set; }

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        // The object names one connection: a connection made under its name since it was closed is another one.
        ZabbixConnection? connection = ParameterSetName == ByConnection ? Connection ?? ZabbixContext.Current : null;
        string? name = connection?.Name ?? Name;
        if (name is null
            || !(connection is null ? ZabbixContext.TryRemove(name, out connection) : ZabbixContext.TryRemove(connection)))
        {
            WriteError(new ErrorRecord(new ItemNotFoundException(name is null ? "no server is connected" : $"this session has no connection '{name}'"),
                "ZabbixConnectionNotFound", ErrorCategory.ObjectNotFound, name));
            return;
        }
        // The logout, when this was the last lease out; a call still in flight logs out when it returns.
        Task loggedOut = connection.LoggedOut;
        TryRun(cancellationToken => loggedOut.WaitAsync(cancellationToken), name);
    }
}
