// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Registers a scriptblock as a running passive-proxy session's <c>zabbix.stats</c> answerer.</para>
/// <para type="description">
/// The session keeps no internal counters of its own,
/// so a real answer needs a provider: the scriptblock runs on the session's own dedicated runspace, receiving the
/// request as its argument (its <c>Type</c>, <c>queue</c> for the queue's statistics, and the queue's <c>From</c> and
/// <c>To</c>); its last output, a dictionary (a <c>@{}</c> hashtable), becomes the reply's <c>data</c> object, key by key.
/// </para>
/// </summary>
/// <remarks>
/// The session has no internal counters to answer from, so the provider's last output, a
/// <see cref="System.Collections.IDictionary"/> (a <c>@{}</c> hashtable), becomes the reply's <c>data</c> object, key
/// by key.
/// </remarks>
[Cmdlet(VerbsLifecycle.Register, "ZbxPassiveProxyStatsProvider")]
[OutputType(typeof(ZabbixPassiveProxySession))]
public sealed class RegisterZbxPassiveProxyStatsProviderCommand : ZabbixCmdlet
{
    /// <summary>The running passive-proxy session's name (<c>Start-ZbxPassiveProxy</c>'s <c>-Name</c>).</summary>
    [Parameter(Mandatory = true, Position = 0)]
    [ValidateNotNullOrWhiteSpace]
    public string Session { get; set; } = null!;

    /// <summary>The provider; receives the request (its <c>Type</c>, <c>From</c> and <c>To</c>), returns a hashtable of the reply's <c>data</c> object.</summary>
    [Parameter(Mandatory = true, Position = 1)]
    public ScriptBlock ScriptBlock { get; set; } = null!;

    /// <summary>Writes the session to the pipeline.</summary>
    [Parameter]
    public SwitchParameter PassThru { get; set; }

    /// <inheritdoc/>
    protected override void ProcessRecord()
    {
        if (!ZabbixContext.Sessions.TryGet(Session, out ZabbixPassiveProxySession? session))
        {
            WriteError(new ErrorRecord(new ItemNotFoundException($"no passive-proxy session is named '{Session}'"), "ZabbixPassiveProxyNotFound", ErrorCategory.ObjectNotFound, Session));
            return;
        }
        session.RegisterStatsProvider(ScriptBlock);
        if (PassThru) WriteObject(session);
    }
}
