// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.DirectoryServices.Protocols;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LdapDirectory;

/// <summary>
/// What <c>searches.json</c> holds: the directory, how to bind to it, and the searches by name. A
/// key names a search and never carries a filter, so a key can't make the agent run a search of its
/// own. The password of a simple bind comes from <c>ZABBIX_LDAP_PASSWORD</c>, never from the file.
/// </summary>
internal sealed record LdapSettings
{
    // set, not init: the JSON source generator gives an init property the file leaves out its
    // type's default, not the one here.

    /// <summary>The directory server's host name.</summary>
    public string Server { get; set; } = string.Empty;

    /// <summary>Its port: 636 for LDAPS, 389 for StartTLS.</summary>
    public int Port { get; set; } = 636;

    /// <summary>Whether the connection is LDAPS.</summary>
    public bool SecureSocketLayer { get; set; } = true;

    /// <summary>Whether a plain connection is upgraded with StartTLS. Windows only.</summary>
    public bool StartTls { get; set; }

    /// <summary>
    /// The account of a simple bind, or empty to bind as the agent's own account with Negotiate
    /// (Kerberos).
    /// </summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>
    /// On Linux and macOS, the folder of PEM certificates OpenLDAP trusts; Windows trusts its own
    /// store.
    /// </summary>
    public string TrustedCertificatesDirectory { get; set; } = string.Empty;

    /// <summary>How long one request may take.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>How many entries a page of a large result holds.</summary>
    public int PageSize { get; set; } = 500;

    /// <summary>
    /// Whether <c>ad.replication.failures</c> answers: Windows only, on a member of the domain.
    /// </summary>
    public bool Replication { get; set; }

    /// <summary>The searches, by the name a key gives.</summary>
    public IReadOnlyDictionary<string, LdapSearch> Searches { get; set; } =
        new Dictionary<string, LdapSearch>();

    /// <summary>Reads the settings from a JSON file such as <c>searches.json</c>.</summary>
    /// <exception cref="JsonException">The file isn't the settings' JSON.</exception>
    public static LdapSettings Load(string path)
        => JsonSerializer.Deserialize(File.ReadAllText(path), LdapJson.Default.LdapSettings)
            ?? throw new JsonException($"{path} holds no settings.");

    /// <summary>
    /// Why these settings can't be used, or <see langword="null"/> when they can.
    /// </summary>
    public string? Problem()
    {
        if (Server.Length == 0)
            return "Set server to the directory's host name.";
        if (SecureSocketLayer && StartTls)
            return "Set secureSocketLayer or startTls, not both.";
        // Elsewhere .NET starts TLS before it has given libldap the server's address, so the
        // upgrade never reaches this server.
        if (StartTls && !OperatingSystem.IsWindows())
            return "startTls works on Windows only: set secureSocketLayer, and the port to 636.";
        // A simple bind sends the password as it is: only over a connection that's encrypted first.
        if (UserName.Length > 0 && !SecureSocketLayer && !StartTls)
            return "A simple bind sends its password in the clear: set secureSocketLayer or startTls.";
        if (PageSize is < 1 or > 1000)
            return "Set pageSize from 1 to 1000.";
        return Timeout > TimeSpan.Zero ? null : "Set timeout above zero.";
    }
}

/// <summary>One named search.</summary>
/// <param name="Base">Where it starts: <c>DC=example,DC=com</c>.</param>
/// <param name="Filter">What it finds: <c>(objectClass=computer)</c>.</param>
/// <param name="Attributes">What a discovery row holds, a macro each.</param>
/// <param name="Scope">How deep it goes: <c>Base</c>, <c>OneLevel</c> or <c>Subtree</c>.</param>
internal sealed record LdapSearch(
    string Base,
    string Filter,
    IReadOnlyList<string> Attributes,
    SearchScope Scope = SearchScope.Subtree);

/// <summary>An entry a search found: its name, and the values of the search's attributes.</summary>
/// <param name="DistinguishedName">The entry's name in the directory.</param>
/// <param name="Attributes">Each attribute the search asks for that the entry has, its values
/// joined with commas.</param>
internal sealed record LdapEntry(
    string DistinguishedName,
    IReadOnlyList<(string Name, string Value)> Attributes);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = JsonCommentHandling.Skip,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(LdapSettings))]
internal sealed partial class LdapJson : JsonSerializerContext;
