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
/// Creates the scenario on <c>-Host</c>, then reads it back (<c>httptest.get</c>) and writes the created
/// <c>ZabbixHttpTest</c>; there is no <c>-PassThru</c>. <c>-Step</c> takes <c>ZabbixHttpTestStepRequest</c> objects
/// (e.g. from <c>New-ZbxHttpTestStep</c>) or plain hashtables whose keys are either the property names or the API's
/// field names, e.g. <c>@{name='Homepage'; url='http://localhost/'; status_codes='200'}</c>. Supports
/// <c>-WhatIf</c>/<c>-Confirm</c> (ConfirmImpact Medium) and <c>-Force</c>.
/// </para>
/// </summary>
/// <remarks>
/// <para>
/// Hand-written, not generated, on the base every generated <c>New-</c> has (<see cref="ZabbixNewCmdlet{TEntity}"/>), so
/// it prompts, batches, reads back and reports as they do: <c>-Step</c> numbers the steps by their position, which no
/// generated parameter does.
/// </para>
/// <para>
/// A <c>-Step</c> hashtable is built into a step at binding, through the step's own JSON contract
/// (<see cref="ZabbixHttpTestStepsAttribute{TStep}"/>).
/// </para>
/// </remarks>
[Cmdlet(VerbsCommon.New, "ZbxHttpTest", DefaultParameterSetName = ZabbixParameterSets.Fields, SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Medium)]
[OutputType(typeof(ZabbixHttpTest))]
public sealed class NewZbxHttpTestCommand : ZabbixNewCmdlet<ZabbixHttpTest>
{
    /// <summary>The scenario's name; no two scenarios of a host may share it.</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipelineByPropertyName = true, ParameterSetName = ZabbixParameterSets.Fields)]
    [Parameter(Position = 0, ValueFromPipelineByPropertyName = true, ParameterSetName = ZabbixParameterSets.AdditionalProperty)]
    public string? Name { get; set; }

    /// <summary>The host the scenario belongs to: an id, a technical name, or a <c>ZabbixHost</c> object.</summary>
    [Parameter(Mandatory = true, Position = 1, ValueFromPipelineByPropertyName = true, ParameterSetName = ZabbixParameterSets.Fields)]
    [Parameter(Position = 1, ValueFromPipelineByPropertyName = true, ParameterSetName = ZabbixParameterSets.AdditionalProperty)]
    [Alias("Host", "HostId")]
    [ZabbixReference<ZabbixHost>]
    [ZabbixCompleter<ZabbixHost>]
    public ZabbixReference<ZabbixHost>? HostReference { get; set; }

    /// <summary>
    /// The steps, in order: what <c>New-ZbxHttpTestStep</c> writes, <c>ZabbixHttpTestStepRequest</c> objects, or
    /// hashtables keyed by property or API field name. A step that names no number (<c>no</c>) is numbered by its
    /// position, 1 for the first.
    /// </summary>
    [Parameter(Mandatory = true, Position = 2, ValueFromPipelineByPropertyName = true, ParameterSetName = ZabbixParameterSets.Fields)]
    [Parameter(Position = 2, ValueFromPipelineByPropertyName = true, ParameterSetName = ZabbixParameterSets.AdditionalProperty)]
    [ZabbixHttpTestSteps<ZabbixHttpTestStepRequest>(NumberByPosition = true)]
    public ZabbixHttpTestStepRequest[]? Step { get; set; }

    /// <summary>Seconds between executions (e.g. <c>60s</c>).</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    [ZabbixValue<ZabbixDuration>]
    public ZabbixDuration? Delay { get; set; }

    /// <summary>Retries on a failed step.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    public int? Retries { get; set; }

    /// <summary>The User-Agent string sent.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    public string? Agent { get; set; }

    /// <summary>An HTTP proxy (<c>[protocol://][user[:password]@]proxy.example.com:1080</c>).</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    public string? HttpProxy { get; set; }

    /// <summary>Enabled or disabled.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    public ZabbixHttpTestStatus? Status { get; set; }

    /// <summary>HTTP authentication method.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    public ZabbixHttpAuthentication? Authentication { get; set; }

    /// <summary>The HTTP authentication username.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    public string? HttpUser { get; set; }

    /// <summary>The HTTP authentication password.</summary>
    [Parameter]
    public SecureString? HttpPassword { get; set; }

    /// <summary>The HTTP authentication user name and password as one credential (<c>Get-Credential</c>), for -HttpUser and -HttpPassword together: it is given instead of them, never with either.</summary>
    [Parameter]
    [Credential]
    public PSCredential? HttpCredential { get; set; }

    /// <summary>Verify the peer's SSL certificate. Left out, the server's default applies (it does not verify); <c>-VerifyPeer:$false</c> sends that it does not.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    [ZabbixSwitchText]
    public SwitchParameter VerifyPeer { get; set; }

    /// <summary>Verify the host name in the peer's SSL certificate. Left out, the server's default applies (it does not verify); <c>-VerifyHost:$false</c> sends that it does not.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    [ZabbixSwitchText]
    public SwitchParameter VerifyHost { get; set; }

    /// <summary>The SSL client certificate file (<c>ssl_cert_file</c>), relative to the server's <c>SSLCertLocation</c>.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    public string? SslCertificateFile { get; set; }

    /// <summary>The SSL private key file (<c>ssl_key_file</c>), relative to the server's <c>SSLKeyLocation</c>.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    public string? SslKeyFile { get; set; }

    /// <summary>The SSL private key's password (<c>ssl_key_password</c>).</summary>
    [Parameter]
    public SecureString? SslKeyPassword { get; set; }

    /// <summary>Scenario variables (<c>variables</c>): a hashtable of <c>{macro}</c> name to value, or <c>{name, value}</c> records.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    [ZabbixNameValueList<ZabbixHttpTestVariableRequest>("name")]
    public ZabbixHttpTestVariableRequest[]? Variable { get; set; }

    /// <summary>Request headers sent by every step (<c>headers</c>): a hashtable of header name to value (<c>[ordered]</c> keeps the order), or <c>{name, value}</c> records.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    [ZabbixNameValueList<ZabbixHttpTestHeaderRequest>("name")]
    public ZabbixHttpTestHeaderRequest[]? Header { get; set; }

    /// <summary>The scenario's tags (<c>tags</c>): a hashtable of tag name to value, or <c>{tag, value}</c> records.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    [ZabbixNameValueList<ZabbixTagRequest>("tag")]
    public ZabbixTagRequest[]? Tag { get; set; }

    /// <summary>Extra fields merged onto the request last, winning over every parameter: keys are the API's field
    /// names (or the request's property names, case-insensitively); a nested value may be a hashtable or an array. Given, the fields the server requires are optional parameters, as it may carry them.</summary>
    [Parameter(Mandatory = true, ParameterSetName = ZabbixParameterSets.AdditionalProperty)]
    public Hashtable? AdditionalProperty { get; set; }

    /// <inheritdoc/>
    private protected override async Task<object> BuildRequestAsync(CancellationToken cancellationToken)
    {
        HttpCredentials.Refuse(HttpCredential, HttpUser, HttpPassword);
        Require(nameof(Name), nameof(ZabbixHttpTestCreateRequest.Name), "name", "-Name");
        Require(nameof(HostReference), nameof(ZabbixHttpTestCreateRequest.HostId), "hostid", "-Host");
        Require(nameof(Step), nameof(ZabbixHttpTestCreateRequest.Steps), "steps", "-Step");
        var request = new ZabbixHttpTestCreateRequest
        {
            // A host that matches nothing, or several, is the one error, and nothing is sent.
            HostId = HostReference is null ? 0UL : (await ResolveFieldAsync([HostReference], nameof(HostReference), cancellationToken).ConfigureAwait(false))[0],
            Name = Name!,
            Delay = Delay,
            Retries = Retries,
            Agent = Agent,
            HttpProxy = HttpProxy,
            Status = Status,
            Authentication = Authentication,
            HttpUser = HttpCredential is not null ? HttpCredential.UserName : HttpUser,
            HttpPassword = HttpCredential is not null ? HttpCredential.GetNetworkCredential().Password
                : HttpPassword is null ? null : new System.Net.NetworkCredential(string.Empty, HttpPassword).Password,
            // A switch that is not written leaves the field out, so the server's default stands.
            VerifyPeer = MyInvocation.BoundParameters.ContainsKey(nameof(VerifyPeer)) ? VerifyPeer.IsPresent : null,
            VerifyHost = MyInvocation.BoundParameters.ContainsKey(nameof(VerifyHost)) ? VerifyHost.IsPresent : null,
            SslCertificateFile = SslCertificateFile,
            SslKeyFile = SslKeyFile,
            SslKeyPassword = SslKeyPassword is null ? null : new System.Net.NetworkCredential(string.Empty, SslKeyPassword).Password,
            Variables = Variable,
            Headers = Header,
            Tags = Tag,
            Steps = Step!,
        };
        return ZabbixPropertyOverrides.Apply(request, AdditionalProperty);
    }

    // A field the server requires comes from its parameter or from -AdditionalProperty, as on a generated New-.
    private void Require(string parameter, string property, string wire, string written)
    {
        if (!MyInvocation.BoundParameters.ContainsKey(parameter) && !ZabbixPropertyOverrides.SuppliesWireField(AdditionalProperty, property, wire))
            throw new ZabbixParameterException("ZabbixRequiredFieldMissing", parameter, $"'{wire}' ({written}) is required: supply it directly or via -AdditionalProperty.");
    }

    /// <inheritdoc/>
    private protected override Task<ZabbixCreateOutcome> CreateAsync(IReadOnlyList<object> requests, ZabbixBatchOptions options, CancellationToken cancellationToken)
        => CreatedAsync<ZabbixHttpTestCreateRequest>(requests, batch => ZabbixIdValues.OfAsync(ZabbixClient.HttpTests.CreateAsync(batch, options, cancellationToken)),
            async one => ZabbixIdValues.Of(await ZabbixClient.HttpTests.CreateAsync(one, cancellationToken).ConfigureAwait(false)));

    /// <inheritdoc/>
    private protected override string? CreatedName => Name ?? AdditionalProperty?["name"]?.ToString();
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
