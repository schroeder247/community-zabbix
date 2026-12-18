// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections;
using System.Management.Automation;
using System.Security;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Creates a web scenario (<c>httptest.create</c>).</para>
/// <para type="description">
/// Creates the scenario on <c>-HostReference</c>, then reads it back (<c>httptest.get</c>) and writes the created
/// <c>ZabbixHttpTest</c>; there is no <c>-PassThru</c>. <c>-Step</c> takes <c>ZabbixHttpTestStepRequest</c> objects
/// (e.g. from <c>New-ZbxHttpTestStep</c>) or plain hashtables whose keys are either the property names or the API's
/// field names, e.g. <c>@{name='Homepage'; url='http://localhost/'; status_codes='200'}</c>. Supports
/// <c>-WhatIf</c>/<c>-Confirm</c> (ConfirmImpact Medium) and <c>-Force</c>.
/// </para>
/// </summary>
/// <remarks>
/// <para>
/// Hand-written, not generated: <c>ZabbixHttpTestGetParameters</c> carries <c>filter</c>/<c>search</c> but no
/// <c>searchWildcardsEnabled</c>, so it cannot implement <see cref="IZabbixGetParameters"/>, the generated table has no
/// shape for the entity (<see cref="ZabbixEntities"/> adds one by hand), and <c>ZabbixNewCmdlet&lt;TEntity&gt;</c> does
/// not fit it. It follows the same contract by hand: confirms the scenario by name, resolves the host all or nothing,
/// creates, then reads the created object back in one <c>httptest.get</c> and writes the entity, and a failed read-back
/// names the created id.
/// </para>
/// <para>
/// A <c>-Step</c> hashtable is built into a step at binding, through the step's own JSON contract
/// (<see cref="ZabbixHttpTestStepsAttribute{TStep}"/>).
/// </para>
/// </remarks>
[Cmdlet(VerbsCommon.New, "ZbxHttpTest", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Medium)]
[OutputType(typeof(ZabbixHttpTest))]
public sealed class NewZbxHttpTestCommand : ZabbixServerCmdlet
{
    /// <summary>The scenario's name.</summary>
    [Parameter(Mandatory = true, Position = 0)]
    public string Name { get; set; } = string.Empty;

    /// <summary>The host the scenario belongs to: an id, a technical name, or a <c>ZabbixHost</c> object.</summary>
    [Parameter(Mandatory = true, Position = 1)]
    [Alias("Host", "HostId")]
    [ZabbixReference<ZabbixHost>]
    [ZabbixCompleter<ZabbixHost>]
    public ZabbixReference<ZabbixHost>? HostReference { get; set; }

    /// <summary>
    /// The steps, in order: what <c>New-ZbxHttpTestStep</c> writes, <c>ZabbixHttpTestStepRequest</c> objects, or
    /// hashtables keyed by property or API field name. A step that names no number (<c>no</c>) is numbered by its
    /// position, 1 for the first.
    /// </summary>
    [Parameter(Mandatory = true, Position = 2)]
    [ZabbixHttpTestSteps<ZabbixHttpTestStepRequest>(NumberByPosition = true)]
    public ZabbixHttpTestStepRequest[] Step { get; set; } = [];

    /// <summary>Seconds between executions (e.g. <c>60s</c>).</summary>
    [Parameter]
    [ZabbixValue<ZabbixDuration>]
    public ZabbixDuration? Delay { get; set; }

    /// <summary>Retries on a failed step.</summary>
    [Parameter]
    public int? Retries { get; set; }

    /// <summary>The User-Agent string sent.</summary>
    [Parameter]
    public string? Agent { get; set; }

    /// <summary>An HTTP proxy (<c>[protocol://][user[:password]@]proxy.example.com:1080</c>).</summary>
    [Parameter]
    public string? HttpProxy { get; set; }

    /// <summary>Enabled or disabled.</summary>
    [Parameter]
    public ZabbixHttpTestStatus? Status { get; set; }

    /// <summary>HTTP authentication method.</summary>
    [Parameter]
    public ZabbixHttpAuthentication? Authentication { get; set; }

    /// <summary>The HTTP authentication username.</summary>
    [Parameter]
    public string? HttpUser { get; set; }

    /// <summary>The HTTP authentication password.</summary>
    [Parameter]
    public SecureString? HttpPassword { get; set; }

    /// <summary>The HTTP authentication user name and password as one credential (<c>Get-Credential</c>), for -HttpUser and -HttpPassword together: it is given instead of them, never with either.</summary>
    [Parameter]
    [Credential]
    public PSCredential? HttpCredential { get; set; }

    /// <summary>Verify the peer's SSL certificate.</summary>
    [Parameter]
    public bool? VerifyPeer { get; set; }

    /// <summary>Verify the host name in the peer's SSL certificate.</summary>
    [Parameter]
    public bool? VerifyHost { get; set; }

    /// <summary>The SSL client certificate file (<c>ssl_cert_file</c>), relative to the server's <c>SSLCertLocation</c>.</summary>
    [Parameter]
    public string? SslCertificateFile { get; set; }

    /// <summary>The SSL private key file (<c>ssl_key_file</c>), relative to the server's <c>SSLKeyLocation</c>.</summary>
    [Parameter]
    public string? SslKeyFile { get; set; }

    /// <summary>The SSL private key's password (<c>ssl_key_password</c>).</summary>
    [Parameter]
    public SecureString? SslKeyPassword { get; set; }

    /// <summary>Scenario variables (<c>variables</c>): a hashtable of <c>{macro}</c> name to value, or <c>{name, value}</c> records.</summary>
    [Parameter]
    [ZabbixNameValueList<ZabbixHttpTestVariableRequest>("name")]
    public ZabbixHttpTestVariableRequest[]? Variable { get; set; }

    /// <summary>Request headers sent by every step (<c>headers</c>): a hashtable of header name to value (<c>[ordered]</c> keeps the order), or <c>{name, value}</c> records.</summary>
    [Parameter]
    [ZabbixNameValueList<ZabbixHttpTestHeaderRequest>("name")]
    public ZabbixHttpTestHeaderRequest[]? Header { get; set; }

    /// <summary>The scenario's tags (<c>tags</c>): a hashtable of tag name to value, or <c>{tag, value}</c> records.</summary>
    [Parameter]
    [ZabbixNameValueList<ZabbixTagRequest>("tag")]
    public ZabbixTagRequest[]? Tag { get; set; }

    /// <summary>Extra fields merged onto the request last: keys match a request property by name, case-insensitively.</summary>
    [Parameter]
    public Hashtable? AdditionalProperty { get; set; }

    /// <summary>Creates without the confirmation prompt a lowered <c>$ConfirmPreference</c> would raise; <c>-WhatIf</c> and an explicit <c>-Confirm</c> still apply.</summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    /// <inheritdoc/>
    protected override void ProcessRecord()
    {
        string target = $"httptest '{Name}'";
        if (!ShouldProcessUnlessForced(target, "New httptest", Force)) return;
        if (!TryRun(cancellationToken => CreateAndReadBackAsync(target, cancellationToken), out IReadOnlyList<ZabbixHttpTest>? created, Name)) return;
        foreach (ZabbixHttpTest test in created) WriteObject(test);
    }

    private async Task<IReadOnlyList<ZabbixHttpTest>> CreateAndReadBackAsync(string target, CancellationToken cancellationToken)
    {
        HttpCredentials.Refuse(HttpCredential, HttpUser, HttpPassword);
        // A request field, as a generated New-'s: a host that matches nothing, or several, is the one error, and nothing is sent.
        ulong hostId = (await ResolveFieldAsync([HostReference!], nameof(HostReference), cancellationToken).ConfigureAwait(false))[0];
        var request = ZabbixPropertyOverrides.Apply(new ZabbixHttpTestCreateRequest
        {
            HostId = hostId,
            Name = Name,
            Delay = Delay,
            Retries = Retries,
            Agent = Agent,
            HttpProxy = HttpProxy,
            Status = Status,
            Authentication = Authentication,
            HttpUser = HttpCredential is not null ? HttpCredential.UserName : HttpUser,
            HttpPassword = HttpCredential is not null ? HttpCredential.GetNetworkCredential().Password
                : HttpPassword is null ? null : new System.Net.NetworkCredential(string.Empty, HttpPassword).Password,
            VerifyPeer = VerifyPeer,
            VerifyHost = VerifyHost,
            SslCertificateFile = SslCertificateFile,
            SslKeyFile = SslKeyFile,
            SslKeyPassword = SslKeyPassword is null ? null : new System.Net.NetworkCredential(string.Empty, SslKeyPassword).Password,
            Variables = Variable,
            Headers = Header,
            Tags = Tag,
            Steps = Step,
        }, AdditionalProperty);
        ZabbixHttpTestId id = await ZabbixClient.HttpTests.CreateAsync(request, cancellationToken).ConfigureAwait(false);
        try
        {
            return await ZabbixClient.HttpTests.GetAsync(new ZabbixHttpTestGetParameters { HttpTestIds = [id] }, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failure) when (CreatedThenFailed(failure, target, [id.Value], cancellationToken))
        {
            return [];
        }
    }
}

/// <summary>What <c>New-ZbxHttpTest</c> and <c>Set-ZbxHttpTest</c> share about <c>-HttpCredential</c>.</summary>
internal static class HttpCredentials
{
    /// <summary>
    /// Refuses a credential given with either half of the pair it stands for, as every generated command's credential is
    /// refused: one <see cref="ZabbixParameterException"/>, before anything is sent.
    /// </summary>
    /// <param name="credential">The <c>-HttpCredential</c>.</param>
    /// <param name="user">The <c>-HttpUser</c>.</param>
    /// <param name="password">The <c>-HttpPassword</c>.</param>
    /// <exception cref="ZabbixParameterException">The credential and a half of the pair are both given.</exception>
    public static void Refuse(PSCredential? credential, string? user, SecureString? password)
    {
        if (credential is not null && (user is not null || password is not null))
            throw new ZabbixParameterException("ZabbixCredentialConflict", nameof(NewZbxHttpTestCommand.HttpCredential), "-HttpCredential gives the user name and the password: leave out -HttpUser and -HttpPassword.");
    }
}
