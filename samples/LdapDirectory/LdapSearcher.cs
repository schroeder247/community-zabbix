// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.DirectoryServices.Protocols;
using System.Net;

namespace LdapDirectory;

/// <summary>
/// Runs a named search with System.DirectoryServices.Protocols, which is Windows' own LDAP client
/// there and OpenLDAP's libldap on Linux and macOS. A large result is read in pages.
/// </summary>
internal static class LdapSearcher
{
    /// <summary>
    /// The searcher <see cref="DirectoryItems"/> takes: a search, and whether only the count is
    /// wanted.
    /// </summary>
    public static Func<LdapSearch, bool, IReadOnlyList<LdapEntry>> For(LdapSettings settings)
        => (search, count) => Search(settings, search, count);

    private static List<LdapEntry> Search(LdapSettings settings, LdapSearch search, bool count)
    {
        using LdapConnection connection = Connect(settings);
        // "1.1" asks for no attributes at all: a count needs only the entries.
        var request = new SearchRequest(
            search.Base,
            search.Filter,
            search.Scope,
            count ? ["1.1"] : [.. search.Attributes]);
        var paging = new PageResultRequestControl(settings.PageSize);
        request.Controls.Add(paging);
        var entries = new List<LdapEntry>();
        while (true)
        {
            var response = (SearchResponse)connection.SendRequest(request, settings.Timeout);
            foreach (SearchResultEntry entry in response.Entries)
                entries.Add(Read(entry, count ? [] : search.Attributes));
            PageResultResponseControl? page = response.Controls
                .OfType<PageResultResponseControl>()
                .FirstOrDefault();
            if (page is not { Cookie.Length: > 0 })
                return entries;
            paging.Cookie = page.Cookie;
        }
    }

    private static LdapEntry Read(SearchResultEntry entry, IReadOnlyList<string> attributes)
        => new(
            entry.DistinguishedName,
            [
                .. attributes
                    .Where(entry.Attributes.Contains)
                    .Select(name => (name, Joined(entry.Attributes[name])))
            ]);

    private static string Joined(DirectoryAttribute attribute)
        => string.Join(",", attribute.GetValues(typeof(string)).Cast<string>());

    private static LdapConnection Connect(LdapSettings settings)
    {
        NetworkCredential? credential = settings.UserName.Length > 0
            ? new NetworkCredential(
                settings.UserName,
                Environment.GetEnvironmentVariable("ZABBIX_LDAP_PASSWORD"))
            : null;
        var connection = new LdapConnection(
            new LdapDirectoryIdentifier(settings.Server, settings.Port),
            credential,
            credential is null ? AuthType.Negotiate : AuthType.Basic)
        {
            Timeout = settings.Timeout,
        };
        bool bound = false;
        try
        {
            LdapSessionOptions options = connection.SessionOptions;
            options.ProtocolVersion = 3;
            if (!OperatingSystem.IsWindows() && settings.TrustedCertificatesDirectory.Length > 0)
            {
                // libldap reads its trust from a folder, and only a new TLS context picks it up.
                // Windows trusts its own store.
                options.TrustedCertificatesDirectory = settings.TrustedCertificatesDirectory;
                options.StartNewTlsSessionContext();
            }

            if (settings.SecureSocketLayer)
                options.SecureSocketLayer = true;
            else if (settings.StartTls)
                options.StartTransportLayerSecurity(null);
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
}
