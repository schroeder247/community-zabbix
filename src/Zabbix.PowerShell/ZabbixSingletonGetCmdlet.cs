// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.PowerShell;

/// <summary>
/// Provides the base of every <c>Get-Zbx&lt;Singleton&gt;</c> cmdlet: <c>housekeeping</c>, <c>authentication</c>,
/// <c>autoregistration</c> and the frontend's <c>settings</c> are not collections — the server holds exactly one of
/// each, so there is no <c>-Id</c>, no <c>-Name</c>, no <c>-Filter</c>, no <see cref="ZabbixGetCmdlet{TEntity,TParameters}"/>
/// parameter-set machinery to select from. The derived class supplies the one call.
/// </summary>
/// <typeparam name="TEntity">The settings object <c>.get</c> returns.</typeparam>
public abstract class ZabbixSingletonGetCmdlet<TEntity> : ZabbixServerCmdlet
{
    /// <summary>Initializes the command; only the modules' own commands derive from this class.</summary>
    private protected ZabbixSingletonGetCmdlet()
    {
    }

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        if (TryRun(GetAsync, out TEntity? entity, Connected.Name)) WriteResult(entity);
    }

    /// <summary>The one call: <c>client.&lt;Singleton&gt;.GetAsync(cancellationToken)</c>.</summary>
    /// <param name="cancellationToken">The stop token.</param>
    private protected abstract Task<TEntity> GetAsync(CancellationToken cancellationToken);
}
