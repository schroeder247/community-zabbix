// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.DirectoryServices.Protocols;
using System.Globalization;
using System.Runtime.Versioning;
using Community.Zabbix;

namespace LdapDirectory;

/// <summary>
/// A directory's named searches as counts and discovery rows, on every system, and Active
/// Directory's replication failures, on Windows. The provider is portable and lists its three keys
/// everywhere; on another system the replication key answers which system it's answered on, and a
/// host without OpenLDAP's library says so.
/// </summary>
internal sealed class DirectoryItems : ZabbixItemProvider
{
    private const string NoLibldap = "OpenLDAP's libldap isn't installed on this host.";

    private readonly LdapSettings _settings;
    private readonly Func<LdapSearch, bool, IReadOnlyList<LdapEntry>> _search;

    // The platform check, cached with the setting: the analyzer reads the field as a guard, so the
    // Windows-only call below it needs no check of its own (CA1416).
    [SupportedOSPlatformGuard("windows")]
    private readonly bool _replication;

    /// <summary>Takes the searches, and what runs one.</summary>
    /// <param name="settings">The directory and its searches.</param>
    /// <param name="search">Runs a search, given whether only the count is wanted; it may block, as
    /// LDAP calls do.</param>
    public DirectoryItems(
        LdapSettings settings,
        Func<LdapSearch, bool, IReadOnlyList<LdapEntry>> search)
    {
        _settings = settings;
        _search = search;
        _replication = OperatingSystem.IsWindows() && settings.Replication;
    }

    /// <inheritdoc/>
    public override IReadOnlyList<ZabbixItemDefinition> Items { get; } =
    [
        new("ldap.count", "How many entries a named search of searches.json finds.")
        {
            TestKey = "ldap.count[lockedAccounts]"
        },
        new(
            "ldap.discovery",
            "A named search's entries as discovery rows: {#DN}, and a macro per attribute, {#SAMACCOUNTNAME} for sAMAccountName.")
        {
            TestKey = "ldap.discovery[domainControllers]"
        },
        new(
            "ad.replication.failures",
            "How many of a domain controller's inbound replication links are failing: Windows only, on a member of the domain.")
        {
            TestKey = "ad.replication.failures[dc01.example.com]"
        },
    ];

    /// <summary>
    /// The macro for an attribute: its name in upper case, with any other character an underscore.
    /// </summary>
    public static string Macro(string attribute)
        => "{#"
            + string.Concat(
                attribute.Select(c => char.IsAsciiLetterOrDigit(c)
                    ? char.ToUpperInvariant(c)
                    : '_'))
            + "}";

    /// <inheritdoc/>
    public override async ValueTask<ZabbixAgentAnswer> GetValueAsync(
        ZabbixItemKey key,
        CancellationToken cancellationToken = default)
    {
        if (key.Name == "ad.replication.failures")
            return await ReplicationAsync(key, cancellationToken);
        if (key.Parameters.Count != 1)
        {
            return ZabbixAgentAnswer.NotSupported(
                key,
                "The key takes the name of a search in searches.json: ldap.count[lockedAccounts].");
        }
        if (!_settings.Searches.TryGetValue(key[0], out LdapSearch? search))
        {
            return ZabbixAgentAnswer.NotSupported(
                key,
                $"No search is named {key[0]}. searches.json names {string.Join(", ", _settings.Searches.Keys.Order(StringComparer.Ordinal))}.");
        }

        bool count = key.Name == "ldap.count";
        IReadOnlyList<LdapEntry> entries;
        try
        {
            // LDAP calls block: the search runs on a pool thread within the settings' timeout, and
            // the check's deadline ends only this wait.
            entries = await Task.Run(() => _search(search, count), cancellationToken)
                .WaitAsync(cancellationToken);
        }
        catch (DllNotFoundException)
        {
            return ZabbixAgentAnswer.NotSupported(key, NoLibldap);
        }
        catch (TypeInitializationException failure)
            when (failure.InnerException is DllNotFoundException)
        {
            return ZabbixAgentAnswer.NotSupported(key, NoLibldap);
        }
        catch (LdapException failure) when (!string.IsNullOrWhiteSpace(failure.ServerErrorMessage))
        {
            // The message says that it failed, such as "The connection cannot be established.";
            // this one says why.
            return ZabbixAgentAnswer.NotSupported(
                key,
                $"{failure.Message.Trim()} {failure.ServerErrorMessage.Trim()}");
        }

        return ZabbixAgentAnswer.Supported(key, count
            ? entries.Count.ToString(CultureInfo.InvariantCulture)
            : ZabbixDiscovery.Create(
                entries,
                entry =>
                [
                    ("{#DN}", entry.DistinguishedName),
                    .. entry.Attributes
                        .Select(attribute => (Macro(attribute.Name), (string?)attribute.Value))
                ])
                .ToString());
    }

    private async ValueTask<ZabbixAgentAnswer> ReplicationAsync(
        ZabbixItemKey key,
        CancellationToken cancellationToken)
    {
        if (key.Parameters.Count != 1 || key[0].Length == 0)
        {
            return ZabbixAgentAnswer.NotSupported(
                key,
                "The key takes a domain controller's name: ad.replication.failures[dc01.example.com].");
        }
        if (!_replication)
        {
            return OperatingSystem.IsWindows()
                ? ZabbixAgentAnswer.NotSupported(
                    key,
                    "Replication is off: set replication to true in searches.json, on a member of the domain.")
                : ZabbixAgentAnswer.NotSupportedOn(key, "Windows");
        }

        int failing = await ReplicationReader.FailingLinksAsync(key[0], cancellationToken);
        return ZabbixAgentAnswer.Supported(key, failing.ToString(CultureInfo.InvariantCulture));
    }
}
