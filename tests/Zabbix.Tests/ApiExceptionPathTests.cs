// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Text;
using System.Text.Json;

namespace Community.Zabbix.Tests;

/// <summary>
/// A refusal keeps what the server's validator said in parts a caller reads without parsing: the parameter's path and the
/// reason, and the error object as it was sent.
/// </summary>
public sealed class ApiExceptionPathTests
{
    [Fact]
    public void A_caller_supplied_error_outlives_its_document()
    {
        ZabbixApiException exception;
        using (JsonDocument document = JsonDocument.Parse("""{"data":{"field":42}}"""))
            exception = new ZabbixApiException(-32602, "Invalid params.", null, "host.create", document.RootElement, null);

        Assert.Equal(42, exception.Error!.Value.GetProperty("data").GetProperty("field").GetInt32());
    }

    [Theory]
    [InlineData("Invalid parameter \"/\": unexpected parameter \"hostname\".", "/", "unexpected parameter \"hostname\"")]
    [InlineData("Invalid parameter \"/1/host\": cannot be empty.", "/1/host", "cannot be empty")]
    [InlineData("Invalid parameter \"/1/interfaces/2/ip\": an IP address is expected.", "/1/interfaces/2/ip", "an IP address is expected")]
    public void A_validators_refusal_gives_the_parameters_path_and_the_reason(string data, string path, string reason)
    {
        var refused = new ZabbixApiException(-32602, "Invalid params.", data, "host.create");

        Assert.Equal(path, refused.ParameterPath);
        Assert.Equal(reason, refused.Reason);
    }

    [Theory]
    [InlineData("No permissions to referred object or it does not exist!")]
    [InlineData("Invalid parameter without a path.")]
    [InlineData(null)]
    public void Any_other_data_gives_neither_a_path_nor_a_reason(string? data)
    {
        var refused = new ZabbixApiException(-32602, "Invalid params.", data, "host.create");

        Assert.Null(refused.ParameterPath);
        Assert.Null(refused.Reason);
        Assert.Null(refused.Error);
    }

    private sealed class Refusing(string error) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent($$"""{"jsonrpc":"2.0","error":{{error}},"id":1}""", Encoding.UTF8, "application/json"),
            });
    }

    [Fact]
    public async Task The_error_object_survives_whole_with_its_debug_array()
    {
        using var server = new Refusing("""{"code":-32602,"message":"Invalid params.","data":"Invalid parameter \"/2/interfaces/1/ip\": an IP address is expected.","debug":[{"file":"CApiInputValidator.php","line":101}]}""");
        using Harness harness = TransportHarness.Build(server);

        ZabbixApiException refused = await Assert.ThrowsAsync<ZabbixApiException>(async () =>
            await harness.Transport.SendAsync("host.create", new OutputParameters("extend"), TestJson.Default.OutputParameters, TestContext.Current.CancellationToken));

        Assert.Equal("/2/interfaces/1/ip", refused.ParameterPath);
        Assert.Equal("an IP address is expected", refused.Reason);
        JsonElement error = Assert.NotNull(refused.Error);
        Assert.Equal(101, error.GetProperty("debug")[0].GetProperty("line").GetInt32());
        Assert.Equal(-32602, error.GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task Data_that_isnt_text_is_kept_in_the_error_object()
    {
        using var server = new Refusing("""{"code":-32500,"message":"Application error.","data":{"reason":"custom"}}""");
        using Harness harness = TransportHarness.Build(server);

        ZabbixApiException refused = await Assert.ThrowsAsync<ZabbixApiException>(async () =>
            await harness.Transport.SendAsync("host.get", new OutputParameters("extend"), TestJson.Default.OutputParameters, TestContext.Current.CancellationToken));

        Assert.Null(refused.Detail);
        Assert.Equal("custom", Assert.NotNull(refused.Error).GetProperty("data").GetProperty("reason").GetString());
    }
}
