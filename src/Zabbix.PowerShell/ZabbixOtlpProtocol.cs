// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.PowerShell;

/// <summary>The OTLP transport an exporter speaks: OpenTelemetry's <c>OTEL_EXPORTER_OTLP_PROTOCOL</c>.</summary>
public enum ZabbixOtlpProtocol
{
    /// <summary>OTLP over gRPC, <c>grpc</c>: a collector's port 4317.</summary>
    Grpc,

    /// <summary>OTLP over HTTP with protobuf bodies, <c>http/protobuf</c>: a collector's port 4318.</summary>
    HttpProtobuf,
}
