// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Diagnostics;

/// <summary>
/// The OpenTelemetry RPC and JSON-RPC semantic conventions the SDK writes, at v1.45.0 (the JSON-RPC page is in
/// Development there, the RPC metrics Stable). Every <c>rpc.</c> and <c>jsonrpc.</c> name lives here and nowhere else,
/// so a later version of the conventions is this class to change and one entry in the release notes.
/// </summary>
internal static class ZabbixRpcConventions
{
    /// <summary>The convention version these names are from.</summary>
    public const string Version = "1.45.0";

    /// <summary>The client call duration histogram, in seconds (RPC metrics, Stable).</summary>
    public const string ClientCallDuration = "rpc.client.call.duration";

    /// <summary>The RPC system's name: <see cref="JsonRpcSystem"/> for the API, <c>zabbix</c> for the framed-TCP wire. Required.</summary>
    public const string SystemName = "rpc.system.name";

    /// <summary>The method, or <see cref="OtherMethod"/> when it isn't one the instrumentation knows.</summary>
    public const string Method = "rpc.method";

    /// <summary>The caller's method name, set on the span when it differs from <see cref="Method"/>.</summary>
    public const string MethodOriginal = "rpc.method_original";

    /// <summary>The status code as a string; for JSON-RPC the reply's <c>error.code</c>. It replaces <c>rpc.response.status_code</c>, which v1.45.0 renamed.</summary>
    public const string StatusCode = "rpc.status_code";

    /// <summary>The value of <see cref="Method"/> for a method the instrumentation doesn't know, so a caller's name can't add a series.</summary>
    public const string OtherMethod = "_OTHER";

    /// <summary>The <see cref="SystemName"/> of JSON-RPC, and the span's name when the method is <see cref="OtherMethod"/>.</summary>
    public const string JsonRpcSystem = "jsonrpc";

    /// <summary>The JSON-RPC protocol version, set when it isn't the default <c>1.0</c>.</summary>
    public const string JsonRpcProtocolVersion = "jsonrpc.protocol.version";

    /// <summary>The request's id as a string, on the span only: it is unbounded.</summary>
    public const string JsonRpcRequestId = "jsonrpc.request.id";
}
