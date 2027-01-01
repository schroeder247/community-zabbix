// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections;
using System.Management.Automation;
using Community.Zabbix.PowerShell.Diagnostics;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Exports the module's logs, spans and metrics to an OpenTelemetry collector over OTLP.</para>
/// <para type="description">Turns on OTLP export for the connections and sessions opened after it, and the commands
/// that run without a connection, with the SDK's and the module's sources (Community.Zabbix.*). The OpenTelemetry SDK
/// loads at the first one that exports, in a load context of the module's own, so another module's OpenTelemetry doesn't
/// conflict with it. The exporters serve the whole process, so another endpoint is refused while connections or sessions
/// still export: close them first. What a parameter leaves out, the OTEL_* environment variables give, and
/// OTEL_EXPORTER_OTLP_ENDPOINT set before Import-Module turns export on at load.</para>
/// </summary>
/// <remarks>
/// <c>Enable</c>, as every <c>Enable-</c> command here: it supports <c>-WhatIf</c> and <c>-Force</c>, at low impact.
/// </remarks>
[Cmdlet(VerbsLifecycle.Enable, "ZbxTelemetry", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Low)]
[OutputType(typeof(ZabbixTelemetrySettings))]
public sealed class EnableZbxTelemetryCommand : ZabbixCmdlet
{
    /// <summary>The collector's OTLP endpoint: <c>http://localhost:4317</c> for gRPC, <c>http://localhost:4318</c> for HTTP.</summary>
    [Parameter(Mandatory = true, Position = 0)]
    public Uri? Endpoint { get; set; }

    /// <summary>The transport: Grpc, OpenTelemetry's default, or HttpProtobuf. Without it, OTEL_EXPORTER_OTLP_PROTOCOL or gRPC.</summary>
    [Parameter]
    public ZabbixOtlpProtocol Protocol { get; set; }

    /// <summary>
    /// Headers each export request carries, such as a collector's API key: <c>@{ 'api-key' = $key }</c>, as
    /// <c>Invoke-RestMethod -Headers</c> takes them; a value may be a SecureString. Get-ZbxTelemetry shows their names only.
    /// </summary>
    [Parameter]
    public Hashtable? Headers { get; set; }

    /// <summary>The service name the telemetry is exported under. Without it, OTEL_SERVICE_NAME or Community.Zabbix.PowerShell.</summary>
    [Parameter]
    [ValidateNotNullOrWhiteSpace]
    public string? ServiceName { get; set; }

    /// <summary>Writes the settings, as Get-ZbxTelemetry does, to the pipeline.</summary>
    [Parameter]
    public SwitchParameter PassThru { get; set; }

    /// <summary>Turns export on without the confirmation prompt a lowered <c>$ConfirmPreference</c> would raise; <c>-WhatIf</c> and an explicit <c>-Confirm</c> still apply.</summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        ZabbixTelemetryRequest request;
        try
        {
            Dictionary<string, string>? headers = Headers?.Cast<DictionaryEntry>().ToDictionary(
                entry => LanguagePrimitives.ConvertTo<string>(entry.Key),
                entry => entry.Value is System.Security.SecureString secret ? new System.Net.NetworkCredential(string.Empty, secret).Password : LanguagePrimitives.ConvertTo<string>(entry.Value) ?? string.Empty,
                StringComparer.OrdinalIgnoreCase);
            request = ZabbixTelemetryRequest.FromCommand(Endpoint!, MyInvocation.BoundParameters.ContainsKey(nameof(Protocol)) ? Protocol : null, headers, ServiceName);
        }
        catch (ArgumentException invalid)
        {
            ThrowTerminatingError(new ErrorRecord(invalid, "ZabbixTelemetryInvalid", ErrorCategory.InvalidArgument, Endpoint));
            return;
        }

        if (!ShouldProcessUnlessForced(Endpoint!.ToString(), "Export the module's telemetry over OTLP", Force)) return;
        try
        {
            ZabbixModuleTelemetry.Enable(request);
        }
        catch (InvalidOperationException busy)
        {
            ThrowTerminatingError(new ErrorRecord(busy, "ZabbixTelemetryInUse", ErrorCategory.ResourceBusy, Endpoint));
            return;
        }
        if (PassThru) WriteResult(ZabbixModuleTelemetry.Current());
    }
}
