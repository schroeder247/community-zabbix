// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// Provides the base of every <c>Set-Zbx&lt;Singleton&gt;</c> cmdlet: no <c>-Id</c> (there is exactly one object to
/// change), no pipeline of references to resolve first — every field is an ordinary optional <c>[Parameter]</c> on
/// the derived class, left <see langword="null"/> when not bound; <see cref="BuildRequest"/> passes them straight through to
/// <typeparamref name="TRequest"/> (whose members are all nullable), so an unbound parameter is never sent — the JSON
/// context ignores a <see langword="null"/> member, exactly as <see cref="ZabbixSetCmdlet{TEntity,TRequest}"/> already
/// relies on. One confirmation with <see cref="Cmdlet.ShouldProcess(string, string)"/> alone (the derived class's
/// <c>[Cmdlet]</c> attribute carries <c>ConfirmImpact.Medium</c>, the same contract every generated
/// <c>New-</c>/<c>Set-Zbx&lt;Entity&gt;</c> uses), one update call, then, with <c>-PassThru</c>, one
/// <see cref="GetAsync"/> read-back so it writes the settings object the way <see cref="ZabbixSingletonGetCmdlet{TEntity}"/>
/// does; without it a sink. <c>-AdditionalProperty</c> is merged onto the request last, as on every generated
/// <c>Set-</c>, so a field a newer Zabbix adds is sent without a new parameter.
/// </summary>
/// <typeparam name="TRequest">What <c>.update</c> takes.</typeparam>
public abstract class ZabbixSingletonSetCmdlet<TRequest> : ZabbixServerCmdlet
    where TRequest : notnull
{
    /// <summary>Initializes the command; only the modules' own commands derive from this class.</summary>
    private protected ZabbixSingletonSetCmdlet()
    {
    }

    /// <summary>Extra fields merged onto the request last, winning over every parameter: keys are the API's field
    /// names (or the request's property names, case-insensitively); a nested value may be a hashtable or an array.</summary>
    [Parameter]
    public System.Collections.Hashtable? AdditionalProperty { get; set; }

    /// <summary>
    /// Changes without a confirmation prompt; <c>-WhatIf</c> and an explicit <c>-Confirm</c> still apply
    /// (<see cref="ZabbixCmdlet.ShouldProcessUnlessForced"/>).
    /// </summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    /// <summary>Writes the settings as they are after the change, read back in one <c>.get</c>; without it the command writes nothing.</summary>
    [Parameter]
    public SwitchParameter PassThru { get; set; }

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        if (!ShouldProcessUnlessForced(Subject, "Set settings", Force)) return;
        if (TryRun(UpdateAndReadBackAsync, out object? result, Subject) && PassThru)
        {
            WriteResult(result switch { System.Text.Json.JsonElement json => ZabbixJsonShape.ToShell(json), _ => result });
        }
    }

    private async Task<object?> UpdateAndReadBackAsync(CancellationToken cancellationToken)
    {
        await PrepareRequestAsync(cancellationToken).ConfigureAwait(false);
        await UpdateAsync(ZabbixClient, ZabbixPropertyOverrides.Apply(BuildRequest(), AdditionalProperty), cancellationToken).ConfigureAwait(false);
        return PassThru ? await GetAsync(cancellationToken).ConfigureAwait(false) : null;
    }

    /// <summary>What the confirmation prompt names, e.g. <c>"the housekeeping settings"</c>.</summary>
    private protected abstract string Subject { get; }

    /// <summary>
    /// Resolves the references the parameters name (<c>Set-ZbxAuthentication -Mfa</c>) into the ids
    /// <see cref="BuildRequest"/> sends, all of them or nothing is changed (<see cref="ZabbixServerCmdlet.ResolveFieldAsync{TEntity}"/>).
    /// The base does nothing.
    /// </summary>
    /// <param name="cancellationToken">The operation's token.</param>
    private protected virtual Task PrepareRequestAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>The request built from whichever parameters were bound.</summary>
    private protected abstract TRequest BuildRequest();

    /// <summary>The one call: <c>client.&lt;Singleton&gt;.UpdateAsync(request, cancellationToken)</c>.</summary>
    /// <param name="client">The server.</param>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">The stop token.</param>
    private protected abstract Task<object?> UpdateAsync(ZabbixClient client, TRequest request, CancellationToken cancellationToken);

    /// <summary>The read-back after <see cref="UpdateAsync"/>: <c>client.&lt;Singleton&gt;.GetAsync(null, cancellationToken)</c>, the same call the paired <c>Get-Zbx&lt;Singleton&gt;</c> makes.</summary>
    /// <param name="cancellationToken">The stop token.</param>
    private protected abstract Task<object?> GetAsync(CancellationToken cancellationToken);
}
