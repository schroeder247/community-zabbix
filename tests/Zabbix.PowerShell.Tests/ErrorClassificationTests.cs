// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// A failure's category is read from its kind, and one exception type stands for one error id.
/// </summary>
public sealed class ErrorClassificationTests
{
    [Fact]
    public void Diagnostic_urls_omit_user_info_queries_and_fragments_without_changing_transport_settings()
    {
        var endpoint = new Uri("https://user:marker@zabbix.example:8443/api_jsonrpc.php?key=marker#marker");
        const string shown = "https://zabbix.example:8443/api_jsonrpc.php";
        Assert.Equal(shown, Commands.ZabbixEndpoint.Shown(endpoint));
        var failure = new TimeoutException("timeout");
        ErrorRecord record = ZabbixErrors.From(failure, endpoint);
        Assert.Equal(shown, record.TargetObject!.ToString());
        Assert.Same(failure, record.Exception);
        var request = ZabbixTelemetryRequest.FromCommand(endpoint, null, null, null);
        Assert.Equal(shown, request.EndpointText);
        Assert.Equal(endpoint.ToString(), request.Settings[ZabbixTelemetryRequest.EndpointVariable]);

        var target = new Uri("https://zabbix.example:8443/api_jsonrpc.php?key=marker#marker");
        using ZabbixConnection connection = ZabbixConnection.Open("probe", target, new ZabbixApiTokenCredential("test"), exportTelemetry: false);
        Assert.Equal(shown, connection.Endpoint.ToString());
        Assert.DoesNotContain("marker", connection.ToString(), StringComparison.Ordinal);
        Assert.Equal(target.Query, connection.Client.Endpoint.Query);
    }

    [Fact]
    public void An_unavailable_method_suggests_a_compatible_release()
    {
        var method = new ZabbixApiMethod("apmtrace.get");
        var failure = Assert.Throws<ZabbixVersionException>(() => ZabbixApiMethods.EnsureSupported(method, new Version(7, 4)));
        ErrorRecord record = ZabbixErrors.From(failure, method);
        Assert.Equal("ZabbixApi.VersionUnsupported", record.FullyQualifiedErrorId);
        Assert.Contains("Zabbix 8.0", record.ErrorDetails!.RecommendedAction, StringComparison.Ordinal);
        Assert.Same(failure, record.Exception);
    }

    [Fact]
    public void A_version_that_lacks_the_method_is_NotImplemented_as_the_server_s_own_MethodNotFound_is()
    {
        Assert.Equal(ErrorCategory.NotImplemented, ZabbixErrors.CategoryOf(new ZabbixVersionException("ceprule.get needs Zabbix 7.0 or later")));
        Assert.Equal(ErrorCategory.NotImplemented, ZabbixErrors.CategoryOf(new NotSupportedException()));
    }

    [Fact]
    public async Task A_name_several_objects_share_is_one_exception_type_among_the_targets_and_in_a_field()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("10084", "web"), ("10085", "web")));
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run targets = shell.Invoke("Remove-ZbxTestHost web -Force");
        Run field = shell.Invoke("New-ZbxHttpTest -Name login -Host web -Step @{ name = 'Home'; url = 'http://localhost/' } -Force");

        ZabbixParameterException target = Assert.IsType<ZabbixParameterException>(Assert.Single(targets.Errors).Exception);
        ZabbixParameterException reference = Assert.IsType<ZabbixParameterException>(Assert.Single(field.Errors).Exception);
        Assert.Equal(("ZabbixReferenceAmbiguous", "ZabbixReferenceAmbiguous"), (target.ErrorId, reference.ErrorId));
    }
}
