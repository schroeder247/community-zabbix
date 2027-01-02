// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.DirectoryServices.Protocols;
using Microsoft.Extensions.Options;

namespace WindowsHostDiscovery;

/// <summary>
/// Active Directory's computers, through the DirSync control: the first search returns every
/// computer and a cookie, and a search with the cookie returns only what changed since, down to the
/// attribute.
/// </summary>
/// <remarks>
/// It binds as the account the service runs as (Negotiate, so Kerberos in a domain), and holds no
/// password. The control's object security option makes it work for any domain account. Without
/// that option it needs the right to replicate directory changes, which can be used to read
/// password hashes, and which a discovery service must not have.
/// </remarks>
internal sealed partial class ActiveDirectory(
    IOptions<DiscoveryOptions> options,
    ILogger<ActiveDirectory> logger) : IComputerDirectory
{
    // "name" is here because it's the attribute a move to another unit changes.
    private static readonly string[] s_attributes =
    [
        "name", "dNSHostName", "operatingSystem", "userAccountControl", "isDeleted", "objectGUID"
    ];

    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(20);

    private byte[]? _cookie;

    /// <inheritdoc/>
    /// <remarks>The LDAP client blocks, so the read has a pool thread to itself.</remarks>
    public Task<DirectoryRead> ReadAsync(bool full, CancellationToken cancellationToken)
        => Task.Run(
            () =>
            {
                using LdapConnection connection = Connect();
                if (full || _cookie is null)
                    return Read(connection, null, cancellationToken);
                try
                {
                    return Read(connection, _cookie, cancellationToken);
                }
                catch (DirectoryOperationException refused)
                {
                    // A cookie is good on the domain's other controllers too, but one may refuse
                    // it, after an upgrade for example. Microsoft's advice is to start over.
                    LogCookieRefused(logger, refused);
                    return Read(connection, null, cancellationToken);
                }
            },
            cancellationToken);

    private DirectoryRead Read(
        LdapConnection connection,
        byte[]? cookie,
        CancellationToken cancellationToken)
    {
        bool isFull = cookie is null;
        // DirSync reads a whole domain, whatever units are wanted: HostPlan leaves the others out.
        var root = (SearchResponse)connection.SendRequest(new SearchRequest(
            string.Empty,
            "(objectClass=*)",
            SearchScope.Base,
            "defaultNamingContext"));
        string domain = (string)root.Entries[0].Attributes["defaultNamingContext"][0];
        List<ComputerChange> changes = [];
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var request = new SearchRequest(
                domain,
                "(objectClass=computer)",
                SearchScope.Subtree,
                s_attributes);
            request.Controls.Add(new DirSyncRequestControl(
                cookie,
                DirectorySynchronizationOptions.ObjectSecurity));
            var response = (SearchResponse)connection.SendRequest(request);
            changes.AddRange(response.Entries.Cast<SearchResultEntry>().Select(Change));
            DirSyncResponseControl page = response.Controls.OfType<DirSyncResponseControl>()
                .Single();
            cookie = page.Cookie;
            if (page.MoreData)
                continue;
            _cookie = cookie; // kept only now, so a read cut short is read again
            return new DirectoryRead(isFull, changes);
        }
    }

    private static ComputerChange Change(SearchResultEntry entry)
    {
        // An attribute that isn't here didn't change, and one with no value was cleared.
        Dictionary<string, string?> values = entry.Attributes.Values.Cast<DirectoryAttribute>()
            .Where(attribute =>
                s_attributes.Contains(attribute.Name, StringComparer.OrdinalIgnoreCase)
                && !attribute.Name.Equals("objectGUID", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(
                attribute => attribute.Name,
                attribute => attribute.Count == 0
                    ? null
                    : (string)attribute.GetValues(typeof(string))[0],
                StringComparer.OrdinalIgnoreCase);
        return new ComputerChange(
            new Guid((byte[])entry.Attributes["objectGUID"].GetValues(typeof(byte[]))[0]),
            entry.DistinguishedName,
            values.GetValueOrDefault("isDeleted") == "TRUE",
            values);
    }

    private LdapConnection Connect()
    {
        // With no name, Windows finds a controller of the machine's own domain.
        string? server = options.Value.Domain is { Length: > 0 } domain ? domain : null;
        var connection = new LdapConnection(
            new LdapDirectoryIdentifier(server, options.Value.Port),
            null,
            AuthType.Negotiate)
        {
            Timeout = s_timeout
        };
        bool bound = false;
        try
        {
            connection.SessionOptions.ProtocolVersion = 3;
            connection.SessionOptions.ReferralChasing = ReferralChasingOptions.None;
            if (OperatingSystem.IsWindows())
            {
                connection.SessionOptions.Signing = true;
                // encrypted with the Kerberos session's key, no certificate needed
                connection.SessionOptions.Sealing = true;
            }

            connection.Bind();
            bound = true;
            return connection;
        }
        finally
        {
            if (!bound)
                connection.Dispose();
        }
    }

    [LoggerMessage(
        110,
        LogLevel.Warning,
        "The domain controller refused to continue from the last read, so every computer is read again")]
    private static partial void LogCookieRefused(ILogger logger, Exception refused);
}
