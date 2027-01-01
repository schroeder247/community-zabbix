// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Tests an LDAP directory and a user's login through it (<c>userdirectory.test</c>).</para>
/// <para type="description">
/// The server connects to the directory, binds, searches for the user of <c>-Credential</c> and checks the password, as the
/// Test button of the frontend's directory form does. <c>-UserDirectory</c> tests a directory that Zabbix has, with its
/// stored settings and bind password; any setting given beside it is tested in place of the stored one. Without it, the
/// settings given are tested before a directory is made of them. Nothing is saved. Only LDAP directories can be tested.
/// </para>
/// </summary>
[Cmdlet(VerbsDiagnostic.Test, "ZbxUserDirectory", DefaultParameterSetName = SettingsSet)]
[OutputType(typeof(ZabbixUserDirectoryTestResult))]
public sealed class TestZbxUserDirectoryCommand : ZabbixServerCmdlet
{
    private const string SettingsSet = "Settings";
    private const string StoredSet = "Stored";

    /// <summary>The directory to test, one that Zabbix has: an id, a name, or the object from <c>Get-ZbxUserDirectory</c>.</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true, ParameterSetName = StoredSet)]
    [Alias("UserDirectoryId")]
    [ZabbixReference<ZabbixUserDirectory>]
    [ZabbixCompleter<ZabbixUserDirectory>]
    public ZabbixReference<ZabbixUserDirectory>? UserDirectory { get; set; }

    /// <summary>The user whose login is tested, and the password.</summary>
    [Parameter(Mandatory = true)]
    [Credential]
    public PSCredential Credential { get; set; } = null!;

    /// <summary>The LDAP server's host name, IP address or <c>ldaps://</c> address.</summary>
    [Parameter(Mandatory = true, ParameterSetName = SettingsSet)]
    [Parameter(ParameterSetName = StoredSet)]
    [Alias("Host")]
    [ValidateNotNullOrWhiteSpace]
    public string? LdapHost { get; set; }

    /// <summary>The LDAP server's TCP port; 389 when omitted, or the stored directory's.</summary>
    [Parameter]
    [ValidateRange(1, 65535)]
    public int? Port { get; set; }

    /// <summary>The path under which users are searched, for example <c>ou=Users,dc=example,dc=org</c>.</summary>
    [Parameter(Mandatory = true, ParameterSetName = SettingsSet)]
    [Parameter(ParameterSetName = StoredSet)]
    [ValidateNotNullOrWhiteSpace]
    public string? BaseDN { get; set; }

    /// <summary>The attribute matched with the login name, for example <c>uid</c> or <c>sAMAccountName</c>.</summary>
    [Parameter(Mandatory = true, ParameterSetName = SettingsSet)]
    [Parameter(ParameterSetName = StoredSet)]
    [ValidateNotNullOrWhiteSpace]
    public string? SearchAttribute { get; set; }

    /// <summary>The account that binds and searches: its distinguished name and password. Without it the bind is anonymous, or the stored directory's.</summary>
    [Parameter]
    [Credential]
    public PSCredential? BindCredential { get; set; }

    /// <summary>Upgrades the connection to TLS with StartTLS; not for an <c>ldaps://</c> server.</summary>
    [Parameter]
    public SwitchParameter StartTls { get; set; }

    /// <summary>The LDAP filter that finds the user, with the <c>%{attr}</c> and <c>%{user}</c> placeholders; the server's default when omitted.</summary>
    [Parameter]
    public string? SearchFilter { get; set; }

    /// <summary>
    /// The request's other fields, such as the group settings and the provisioning mappings, by the API's field names or
    /// the request's property names; they win over the parameters.
    /// </summary>
    [Parameter]
    public System.Collections.Hashtable? AdditionalProperty { get; set; }

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        if (TryRun(TestAsync, out ZabbixUserDirectoryTestResult? result, UserDirectory?.Name ?? LdapHost))
            WriteResult(result);
    }

    private async Task<ZabbixUserDirectoryTestResult> TestAsync(CancellationToken cancellationToken)
    {
        ZabbixUserDirectory? stored = null;
        if (UserDirectory is not null)
        {
            ulong id = (await ResolveFieldAsync([UserDirectory], nameof(UserDirectory), cancellationToken).ConfigureAwait(false))[0];
            IReadOnlyList<ZabbixUserDirectory> found = await ZabbixClient.UserDirectories.ListAsync(new ZabbixUserDirectoryGetParameters { UserDirectoryIds = [id] }, cancellationToken).ConfigureAwait(false);
            stored = found.Count == 1 ? found[0] : throw new ItemNotFoundException($"no user directory has the id {id}");
        }
        // userdirectory.test takes the stored bind password for a directory it is given the id of, and wants the rest said.
        var request = new ZabbixUserDirectoryTestRequest
        {
            UserDirectoryId = stored?.UserDirectoryId,
            Host = LdapHost ?? stored?.Host ?? string.Empty,
            Port = Port ?? stored?.Port ?? 389,
            BaseDN = BaseDN ?? stored?.BaseDN ?? string.Empty,
            SearchAttribute = SearchAttribute ?? stored?.SearchAttribute ?? string.Empty,
            BindDN = BindCredential?.UserName ?? stored?.BindDN,
            BindPassword = BindCredential?.GetNetworkCredential().Password,
            StartTls = IsBound(nameof(StartTls)) ? StartTls.IsPresent : stored?.StartTls,
            SearchFilter = SearchFilter ?? stored?.SearchFilter,
            TestUserName = Credential.UserName,
            TestPassword = Credential.GetNetworkCredential().Password,
        };
        return await ZabbixClient.UserDirectories.TestAsync(ZabbixPropertyOverrides.Apply(request, AdditionalProperty), cancellationToken).ConfigureAwait(false);
    }
}
