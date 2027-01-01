// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.PowerShell;

/// <summary>
/// A request for export: the <c>OTEL_*</c> settings the exporters take in place of the environment's, and what
/// <c>Get-ZbxTelemetry</c> shows of them. Two requests are equal when their settings are.
/// </summary>
internal sealed class ZabbixTelemetryRequest : IEquatable<ZabbixTelemetryRequest>
{
    internal const string EndpointVariable = "OTEL_EXPORTER_OTLP_ENDPOINT";
    private const string ProtocolVariable = "OTEL_EXPORTER_OTLP_PROTOCOL";
    private const string HeadersVariable = "OTEL_EXPORTER_OTLP_HEADERS";
    private const string ServiceNameVariable = "OTEL_SERVICE_NAME";

    private readonly SortedDictionary<string, string?> _settings;
    private readonly string _source;
    private readonly Uri? _endpoint;
    private readonly ZabbixOtlpProtocol? _protocol;
    private readonly string? _serviceName;
    private readonly IReadOnlyList<string> _headerNames;

    private ZabbixTelemetryRequest(SortedDictionary<string, string?> settings, string source, Uri? endpoint, ZabbixOtlpProtocol? protocol, string? serviceName, IReadOnlyList<string> headerNames)
    {
        _settings = settings;
        _source = source;
        _endpoint = endpoint;
        _protocol = protocol;
        _serviceName = serviceName;
        _headerNames = headerNames;
    }

    /// <summary>The settings the exporters take in place of the environment's, by their variable names.</summary>
    public IReadOnlyDictionary<string, string?> Settings => _settings;

    /// <summary>The endpoint, for a message.</summary>
    public string EndpointText => _endpoint is null ? "(unset)" : Commands.ZabbixEndpoint.Shown(_endpoint);

    /// <summary>The environment's request at load: <see langword="null"/> unless <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> is set.</summary>
    public static ZabbixTelemetryRequest? FromEnvironment()
    {
        string? endpoint = Environment.GetEnvironmentVariable(EndpointVariable);
        if (string.IsNullOrWhiteSpace(endpoint)) return null;
        Uri.TryCreate(endpoint.Trim(), UriKind.Absolute, out Uri? parsed);
        ZabbixOtlpProtocol? protocol = Environment.GetEnvironmentVariable(ProtocolVariable)?.Trim() switch
        {
            "grpc" => ZabbixOtlpProtocol.Grpc,
            "http/protobuf" => ZabbixOtlpProtocol.HttpProtobuf,
            _ => null,
        };
        string? names = Environment.GetEnvironmentVariable(HeadersVariable);
        string[] headers = string.IsNullOrWhiteSpace(names) ? [] : [.. names.Split(',').Select(pair => Uri.UnescapeDataString(pair.Split('=')[0].Trim())).Where(name => name.Length > 0)];
        return new ZabbixTelemetryRequest([], "Environment", parsed, protocol, Environment.GetEnvironmentVariable(ServiceNameVariable), headers);
    }

    /// <summary>A request from <c>Enable-ZbxTelemetry</c>'s parameters; what it leaves out, the environment's variables give.</summary>
    /// <param name="endpoint">The collector's endpoint, <c>http</c> or <c>https</c>.</param>
    /// <param name="protocol">The transport; <see langword="null"/> for the environment's or gRPC.</param>
    /// <param name="headers">The headers each request carries; <see langword="null"/> for the environment's.</param>
    /// <param name="serviceName">The service name; <see langword="null"/> for the environment's or the module's.</param>
    /// <exception cref="ArgumentException">The endpoint isn't an absolute <c>http</c> or <c>https</c> URI, or a header has no name.</exception>
    public static ZabbixTelemetryRequest FromCommand(Uri endpoint, ZabbixOtlpProtocol? protocol, IReadOnlyDictionary<string, string>? headers, string? serviceName)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        if (!endpoint.IsAbsoluteUri || (endpoint.Scheme != Uri.UriSchemeHttp && endpoint.Scheme != Uri.UriSchemeHttps))
            throw new ArgumentException($"'{Commands.ZabbixEndpoint.Shown(endpoint)}' isn't an OTLP endpoint: give an absolute http or https URI, such as http://localhost:4317.", nameof(endpoint));
        var settings = new SortedDictionary<string, string?>(StringComparer.Ordinal) { [EndpointVariable] = endpoint.ToString() };
        if (protocol is { } transport) settings[ProtocolVariable] = transport == ZabbixOtlpProtocol.HttpProtobuf ? "http/protobuf" : "grpc";
        string[] names = [];
        if (headers is not null)
        {
            if (headers.Keys.Any(string.IsNullOrWhiteSpace)) throw new ArgumentException("A header has no name.", nameof(headers));
            // The W3C baggage list OpenTelemetry reads: each name and value percent-encoded, so a ',' or '=' in one stays in it.
            settings[HeadersVariable] = string.Join(',', headers.OrderBy(header => header.Key, StringComparer.Ordinal)
                .Select(header => Uri.EscapeDataString(header.Key.Trim()) + "=" + Uri.EscapeDataString(header.Value ?? string.Empty)));
            names = [.. headers.Keys.Select(name => name.Trim()).Order(StringComparer.Ordinal)];
        }
        if (!string.IsNullOrWhiteSpace(serviceName)) settings[ServiceNameVariable] = serviceName;
        return new ZabbixTelemetryRequest(settings, "Enable-ZbxTelemetry", endpoint, protocol, serviceName, names);
    }

    /// <summary>What <c>Get-ZbxTelemetry</c> shows of this request.</summary>
    /// <param name="defaultServiceName">The service name exported when neither the request nor the environment names one.</param>
    /// <param name="exporting">The connections and sessions exporting now.</param>
    public ZabbixTelemetrySettings Describe(string defaultServiceName, int exporting)
    {
        string serviceName = !string.IsNullOrWhiteSpace(_serviceName) ? _serviceName
            : Environment.GetEnvironmentVariable(ServiceNameVariable) is { Length: > 0 } environment ? environment : defaultServiceName;
        return new ZabbixTelemetrySettings(true, _source, _endpoint is null ? null : Community.Zabbix.Diagnostics.ZabbixDiagnosticUri.ForDisplay(_endpoint), _protocol, serviceName, _headerNames, exporting);
    }

    public bool Equals(ZabbixTelemetryRequest? other)
        => other is not null && _settings.Count == other._settings.Count
            && _settings.All(setting => other._settings.TryGetValue(setting.Key, out string? value) && string.Equals(setting.Value, value, StringComparison.Ordinal));

    public override bool Equals(object? obj) => Equals(obj as ZabbixTelemetryRequest);

    public override int GetHashCode() => _settings.Count;
}
