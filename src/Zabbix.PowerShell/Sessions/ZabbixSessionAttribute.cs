// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Sessions;

/// <summary>
/// Binds a <c>-Session</c>: the session object as it is (what <c>Get-</c> and <c>-PassThru</c> write), or the name of a
/// running session of its kind, looked up in the runspace's context, as <c>-Connection</c> binds a connection. A name
/// that no running session has, or a session that was stopped, fails the binding with the names that are running.
/// </summary>
/// <typeparam name="TSession">The kind of session the parameter takes.</typeparam>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
internal sealed class ZabbixSessionAttribute<TSession> : ArgumentTransformationAttribute
    where TSession : class, IZabbixSessionKind<TSession>
{
    /// <inheritdoc/>
    public override object? Transform(EngineIntrinsics engineIntrinsics, object? inputData)
    {
        object? input = inputData is PSObject wrapped ? wrapped.BaseObject : inputData;
        ZabbixSessions? sessions = ZabbixContext.TryGetCurrent(out ZabbixContext? context) ? context.Sessions : null;
        return input switch
        {
            null => null,
            // The object from an earlier command: still the one running under its name, or it was stopped.
            TSession session when sessions is not null && sessions.TryGet(session.Name, out TSession? running) && ReferenceEquals(running, session) => session,
            TSession session => throw new ArgumentTransformationMetadataException($"the {TSession.KindName} session '{session.Name}' is no longer running{Running(sessions)}"),
            string name when sessions is not null && sessions.TryGet(name, out TSession? found) => found,
            string name => throw new ArgumentTransformationMetadataException($"no {TSession.KindName} session is named '{name}'{Running(sessions)}"),
            _ => throw new ArgumentTransformationMetadataException($"'{input}' is not a {TSession.KindName} session or the name of one"),
        };
    }

    // The names a user could have meant, for the message.
    private static string Running(ZabbixSessions? sessions)
        => sessions?.OfType<TSession>() is { Count: > 0 } running ? "; running: " + string.Join(", ", running.Select(session => session.Name)) : string.Empty;
}
