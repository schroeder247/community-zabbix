// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.DirectoryServices.ActiveDirectory;
using System.Runtime.Versioning;

namespace LdapDirectory;

/// <summary>
/// Active Directory's replication, from System.DirectoryServices: Windows only, on a member of the
/// domain.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class ReplicationReader
{
    /// <summary>
    /// How many of <paramref name="domainController"/>'s inbound replication links are failing now.
    /// </summary>
    /// <remarks>
    /// It blocks while it asks, so it runs on a pool thread; the check's deadline ends only the
    /// wait.
    /// </remarks>
    public static Task<int> FailingLinksAsync(
        string domainController,
        CancellationToken cancellationToken)
        => Task.Run(() => FailingLinks(domainController), cancellationToken)
            .WaitAsync(cancellationToken);

    private static int FailingLinks(string domainController)
    {
        var context = new DirectoryContext(DirectoryContextType.DirectoryServer, domainController);
        using DomainController controller = DomainController.GetDomainController(context);
        return controller.GetAllReplicationNeighbors()
            .Cast<ReplicationNeighbor>()
            .Count(neighbor => neighbor.ConsecutiveFailureCount > 0);
    }
}
