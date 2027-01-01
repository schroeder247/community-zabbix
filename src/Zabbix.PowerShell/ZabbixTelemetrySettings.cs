// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.PowerShell;

/// <summary>
/// Where the module exports its logs, spans and metrics over OTLP, as <c>Get-ZbxTelemetry</c> shows it: the setting
/// for the connections and sessions opened from now on, and how many export now. A header's value is a secret, so only
/// the names show.
/// </summary>
public sealed class ZabbixTelemetrySettings
{
    internal ZabbixTelemetrySettings(bool enabled, string source, Uri? endpoint, ZabbixOtlpProtocol? protocol, string? serviceName, IReadOnlyList<string> headerNames, int exporting)
    {
        Enabled = enabled;
        Source = source;
        Endpoint = endpoint;
        Protocol = protocol;
        ServiceName = serviceName;
        HeaderNames = headerNames;
        Exporting = exporting;
    }

    /// <summary>Whether the connections and sessions opened from now on export.</summary>
    public bool Enabled { get; }

    /// <summary>What decided it: <c>Enable-ZbxTelemetry</c>, <c>Environment</c> (the <c>OTEL_*</c> variables at load), or <c>None</c>.</summary>
    public string Source { get; }

    /// <summary>The collector's endpoint; <see langword="null"/> when export is off.</summary>
    public Uri? Endpoint { get; }

    /// <summary>The transport; <see langword="null"/> when the exporter takes <c>OTEL_EXPORTER_OTLP_PROTOCOL</c> or its own default, gRPC.</summary>
    public ZabbixOtlpProtocol? Protocol { get; }

    /// <summary>The service name exported; <see langword="null"/> when export is off.</summary>
    public string? ServiceName { get; }

    /// <summary>The names of the headers each export request carries; their values are not shown.</summary>
    public IReadOnlyList<string> HeaderNames { get; }

    /// <summary>The connections and sessions exporting now, to the settings they opened with.</summary>
    public int Exporting { get; }

    internal static ZabbixTelemetrySettings Off(int exporting) => new(false, "None", null, null, null, [], exporting);
}
