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
/// <para type="synopsis">Changes web scenarios (<c>httptest.update</c>).</para>
/// <para type="description">
/// The scenarios are given to <c>-Name</c>, <c>-Id</c> or the pipeline (e.g. from <c>Get-ZbxHttpTest</c>); a scenario's
/// name is unique on its host only, so a name two hosts' scenarios share is an error, and neither is changed. Only the
/// parameters you give are changed, in one call for every scenario; <c>-NewName</c> renames, and <c>-Step</c> replaces
/// all of a scenario's steps. Writes nothing unless <c>-PassThru</c>. Supports <c>-WhatIf</c>/<c>-Confirm</c>
/// (ConfirmImpact Medium).
/// </para>
/// </summary>
/// <remarks>
/// Hand-written, not generated (see <see cref="NewZbxHttpTestCommand"/>), on the base every generated <c>Set-</c> has:
/// no field here takes a piped record's property, so a piped scenario says only which scenario to change.
/// </remarks>
[Cmdlet(VerbsCommon.Set, "ZbxHttpTest", DefaultParameterSetName = ZabbixParameterSets.Pipeline, SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Medium)]
[OutputType(typeof(ZabbixHttpTest))]
public sealed class SetZbxHttpTestCommand : ZabbixSetCmdlet<ZabbixHttpTest, ZabbixHttpTestUpdateRequest>
{
    /// <summary>The web scenarios to change, by name: exact, as Zabbix stores it, with no wildcards; a name two scenarios share is an error, and neither is changed. A piped name selects the same way.</summary>
    [Parameter(Mandatory = true, Position = 0, ParameterSetName = ZabbixParameterSets.ByName)]
    [ZabbixName]
    [ValidateNotNullOrWhiteSpace]
    [ZabbixCompleter<ZabbixHttpTest>]
    public override string[]? Name { get; set; }

    /// <summary>The web scenarios to change, by id. A piped id selects the same way.</summary>
    [Parameter(Mandatory = true, ParameterSetName = ZabbixParameterSets.ById)]
    [ZabbixId]
    [ZabbixPositiveId]
    [ZabbixIdCompleter<ZabbixHttpTest>]
    public ZabbixHttpTestId[]? Id { get; set; }

    /// <inheritdoc/>
    private protected override ulong[]? IdValues
    {
        get => ZabbixIdValues.Numbers(Id);
        set => Id = ZabbixIdValues.Typed<ZabbixHttpTestId>(value);
    }

    /// <summary>Renames the web scenario to this name.</summary>
    [Parameter]
    public string? NewName { get; set; }

    /// <summary>Seconds between executions.</summary>
    [Parameter]
    [ZabbixValue<ZabbixDuration>]
    public ZabbixDuration? Delay { get; set; }

    /// <summary>Retries on a failed step.</summary>
    [Parameter]
    public int? Retries { get; set; }

    /// <summary>The User-Agent string sent.</summary>
    [Parameter]
    public string? Agent { get; set; }

    /// <summary>Enabled or disabled.</summary>
    [Parameter]
    public ZabbixHttpTestStatus? Status { get; set; }

    /// <summary>The HTTP authentication method.</summary>
    [Parameter]
    public ZabbixHttpAuthentication? Authentication { get; set; }

    /// <summary>The HTTP authentication user.</summary>
    [Parameter]
    public string? HttpUser { get; set; }

    /// <summary>The HTTP authentication password.</summary>
    [Parameter]
    public SecureString? HttpPassword { get; set; }

    /// <summary>The HTTP authentication user name and password as one credential (<c>Get-Credential</c>), for -HttpUser and -HttpPassword together: it is given instead of them, never with either.</summary>
    [Parameter]
    [Credential]
    public PSCredential? HttpCredential { get; set; }

    /// <summary>
    /// The steps, replacing the scenario's existing steps: what <c>New-ZbxHttpTestStep</c> writes,
    /// <c>ZabbixHttpTestUpdateStepRequest</c> objects, or hashtables keyed by property or API field name.
    /// </summary>
    [Parameter]
    [ZabbixHttpTestSteps<ZabbixHttpTestUpdateStepRequest>]
    public ZabbixHttpTestUpdateStepRequest[]? Step { get; set; }

    /// <summary>An HTTP proxy (<c>[protocol://][user[:password]@]proxy.example.com:1080</c>).</summary>
    [Parameter]
    public string? HttpProxy { get; set; }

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

    /// <inheritdoc/>
    private protected override ZabbixHttpTestUpdateRequest BuildRequest(ulong id)
    {
        HttpCredentials.Refuse(HttpCredential, HttpUser, HttpPassword);
        return ZabbixPropertyOverrides.Apply(new ZabbixHttpTestUpdateRequest
        {
            HttpTestId = id,
            Name = NewName,
            Delay = Delay,
            Retries = Retries,
            Agent = Agent,
            Status = Status,
            Authentication = Authentication,
            HttpUser = HttpCredential is not null ? HttpCredential.UserName : HttpUser,
            HttpPassword = HttpCredential is not null ? HttpCredential.GetNetworkCredential().Password
                : HttpPassword is null ? null : new System.Net.NetworkCredential(string.Empty, HttpPassword).Password,
            HttpProxy = HttpProxy,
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
    }

    /// <inheritdoc/>
    private protected override Task<IReadOnlyList<ulong>> UpdateAsync(ZabbixClient client, IReadOnlyList<ZabbixHttpTestUpdateRequest> requests, ZabbixBatchOptions options, CancellationToken cancellationToken)
        => ZabbixIdValues.OfAsync(client.HttpTests.UpdateAsync(requests, options, cancellationToken));
}
