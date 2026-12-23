// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// Completes a parameter that takes the ids of <typeparamref name="TEntity"/>'s objects (<c>Get-ZbxHost -Id</c>,
/// <c>New-ZbxActionOperation -OperationTemplate</c>, <c>Get-ZbxItem -HostId</c>): Tab lists the objects on the command's
/// server by name and inserts the id, so an id parameter is filled without a <c>Get-</c> first. A word that is digits
/// narrows by id, any other word by name, as <see cref="ZabbixCompleterAttribute{TEntity}"/> completes names; the fetch, its
/// deadline and its cache are that completer's (<see cref="ZabbixNameCompleter{TEntity}"/>).
/// </summary>
/// <typeparam name="TEntity">The objects whose ids the parameter takes.</typeparam>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
internal sealed class ZabbixIdCompleterAttribute<TEntity> : ArgumentCompleterFactoryAttribute
{
    /// <inheritdoc/>
    public override IArgumentCompleter Create() => new ZabbixNameCompleter<TEntity>(ZabbixEntities.Of<TEntity>(), insertsId: true);
}
