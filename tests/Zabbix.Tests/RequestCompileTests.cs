// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Community.Zabbix.Tests;

/// <summary>
/// What the compiler makes of a write as a caller types it (ADR 0013, section 4): an initializer that leaves out a required
/// field doesn't compile, a constructor stands in for the required fields, a node's lambda can't change the id, and each
/// read, create and update binds the overload a reader expects (ADR 0013, section 6), with and without a token: nothing, a
/// statement lambda, an expression lambda, the parameters, a target-typed request and a list of them.
/// </summary>
/// <remarks>Compiling allocates, so these run in the probes' collection, as the documents' samples do.</remarks>
[Collection(nameof(ChannelsProbeTests))]
// Reads only the repository: the same on every system, so CI runs it once, on Linux (docs/TESTING.md, "Traits").
[Trait("Scope", "Repository")]
public sealed class RequestCompileTests
{
    private const string Usings = """
        using System;
        using System.Collections.Generic;
        using System.Net;
        using System.Threading;
        using System.Threading.Tasks;
        using Community.Zabbix;
        using Community.Zabbix.Requests;

        """;

    private const string Declarations = """
        ZabbixClient zabbix = null!;
        ulong linux = 42;
        ulong itemId = 7;
        ZabbixHostGetParameters parameters = new() { Limit = 10 };
        CancellationToken cancellationToken = default;
        ZabbixItemKey<ulong> pending = new("orders.pending");
        ZabbixItemKey<long> balance = new("account.balance");
        ZabbixItemKey<string> line = new("app.log");

        """;

    private static readonly SymbolDisplayFormat Signature = new(
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameOnly,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        memberOptions: SymbolDisplayMemberOptions.IncludeContainingType | SymbolDisplayMemberOptions.IncludeParameters,
        parameterOptions: SymbolDisplayParameterOptions.IncludeType,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes);

    private static readonly Lazy<IReadOnlyList<MetadataReference>> s_references = new(() =>
        [.. MetadataReferences.Platform(path => !Path.GetFileName(path).StartsWith("xunit", StringComparison.OrdinalIgnoreCase)
            && !Path.GetFileName(path).StartsWith("Microsoft.Testing", StringComparison.OrdinalIgnoreCase)
            && !Path.GetFileName(path).Contains("Zabbix.Tests", StringComparison.Ordinal))]);

    [Fact]
    public void A_request_initializer_that_leaves_out_a_required_field_does_not_compile()
    {
        Diagnostic missing = Assert.Single(Errors("""var request = new ZabbixHostCreateRequest { HostName = "web-02" };"""));

        Assert.Equal("CS9035", missing.Id);
        Assert.Contains("ZabbixHostCreateRequest.Groups", missing.GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Fact]
    public void The_constructor_sets_the_required_fields_and_an_initializer_or_a_setter_the_others()
        => Assert.Empty(Errors("""
            var request = new ZabbixHostCreateRequest("web-02", [1UL]) { Tags = [("env", "prod")] };
            request.Status = ZabbixHostStatus.Disabled;
            ZabbixTagRequest tag = ("env", "prod");
            ZabbixHostMacroRequest macro = ("{$SNMP_COMMUNITY}", "public");
            """));

    [Fact]
    public void A_test_s_null_cause_binds_one_constructor_of_each_exception_the_api_client_throws()
        => Assert.Empty(Errors("""
            Exception[] thrown =
            [
                new ZabbixVersionException("m", null),
                new ZabbixNotFoundException("m", null),
                new ZabbixApiException("m", null),
                new ZabbixMfaRequiredException("m", null),
                new ZabbixVersionException(null),
                new ZabbixVersionException("too old", new Version(6, 0), null),
                ZabbixNotFoundException.ForName("host", "web-03"),
                ZabbixNotFoundException.ForId("host", 10084UL),
            ];
            """));

    [Fact]
    public void An_item_s_key_is_a_ZabbixItemKey_and_text_is_no_typed_key()
    {
        Assert.NotEmpty(Errors("""await zabbix.Items.CreateAsync(1UL, "Requests", ZabbixItemType.Trapper, "app.requests", ZabbixItemValueType.Unsigned);"""));
        Assert.NotEmpty(Errors("""await zabbix.Items.CreateAsync(1UL, "app.requests", ZabbixItemType.Trapper);"""));
        Assert.Empty(Errors("""var item = new ZabbixItemCreateRequest(1UL, "Requests", ZabbixItemType.Trapper, ZabbixItemKey.Parse("app.requests"), ZabbixItemValueType.Unsigned) { Name = "Pending orders" };"""));
    }

    [Fact]
    public void A_node_s_lambda_cannot_change_the_id_it_updates()
    {
        Diagnostic refused = Assert.Single(Errors("""await zabbix.Hosts.ById(1UL).UpdateAsync(h => h.HostId = 2);"""));

        Assert.Equal("CS8852", refused.Id);
    }

    [Fact]
    public void Typed_fields_values_and_a_field_the_sdk_does_not_know_compile_where_a_caller_writes_them()
        => Assert.Empty(Errors("""
            var hosts = new ZabbixHostGetParameters
            {
                Output = [ZabbixHostFields.HostId, ZabbixHostFields.VisibleName, new ZabbixField<ZabbixHost>("a_new_field")],
                SelectInterfaces = ZabbixOutput.Extend,
                SelectTags = [ZabbixTagFields.Tag, ZabbixTagFields.Value],
                SelectItems = [ZabbixItemFields.ItemId, ZabbixItemFields.Key],
                Sort = [ZabbixHostFields.VisibleName.Descending(), ZabbixHostFields.HostId],
            };
            NewestFirst(hosts, ZabbixHostFields.HostId);
            await zabbix.Items.CreateAsync(1UL, "Requests", ZabbixItemType.Trapper, ZabbixItemKey.Parse("app.requests"), ZabbixItemValueType.Unsigned, i =>
            {
                i.TrapperHosts = [IPNetwork.Parse("10.0.0.0/8"), IPAddress.IPv6Loopback, ZabbixPeer.Parse("{HOST.CONN}")];
                i.History = TimeSpan.FromDays(90);
                i.Trends = TimeSpan.Zero;
            });
            await zabbix.Items.ById(itemId).UpdateAsync(i =>
            {
                i.Delay = ZabbixInterval.Parse("1m;10s/1-5,09:00-18:00");
                i.Timeout = ZabbixDuration.Parse("{$AGENT.TIMEOUT}");
            });
            await zabbix.HostInterfaces.CreateAsync(10084, ZabbixInterface.Agent(IPAddress.Parse("10.0.0.2")) with { Port = ZabbixPort.Parse("{$AGENT_PORT}") });
            ZabbixHostInterfaceRequest snmp = ZabbixInterface.Snmp(IPAddress.Parse("10.0.0.2")) with { Port = 1161 };

            static void NewestFirst<TRecord>(IZabbixGetParameters<TRecord> parameters, ZabbixField<TRecord> field) => parameters.Sort = [field.Descending()];
            """));

    // Each refusal is the compiler's "cannot convert": a field converts only to its own record's output and sort, and text
    // only through Parse.
    [Theory]
    [InlineData("""var q = new ZabbixItemGetParameters { Output = [ZabbixHostFields.HostId] };""")]
    [InlineData("""var q = new ZabbixItemGetParameters { Sort = [ZabbixHostFields.HostId] };""")]
    [InlineData("""var q = new ZabbixItemGetParameters { Sort = [ZabbixHostFields.HostId.Descending()] };""")]
    [InlineData("""var q = new ZabbixHostGetParameters { SelectInterfaces = [ZabbixHostFields.HostId] };""")]
    [InlineData("""var q = new ZabbixHostGetParameters { Output = ["hostid"] };""")]
    [InlineData("""await zabbix.Items.ById(itemId).UpdateAsync(i => i.Delay = "5m");""")]
    [InlineData("""await zabbix.Items.ById(itemId).UpdateAsync(i => i.TrapperHosts = "10.0.0.0/8");""")]
    [InlineData("""ZabbixHostInterfaceRequest agent = ZabbixInterface.Agent(IPAddress.Loopback) with { Port = "10050" };""")]
    public void A_field_of_another_record_or_text_where_a_typed_value_goes_does_not_compile(string statement)
        => Assert.Equal("CS0029", Assert.Single(Errors(statement)).Id);

    // Every overload takes an optional token last (ADR 0013, section 6): a call with the token and one without bind the same
    // overload, and a read takes nothing, a lambda or the parameters.
    public static TheoryData<string, string> Calls => new()
    {
        { """await zabbix.Hosts.ListAsync(new() { Limit = 1 });""", "ZabbixHostClient.ListAsync(ZabbixHostGetParameters, CancellationToken)" },
        { """await zabbix.Hosts.ListAsync(new() { Limit = 1 }, cancellationToken);""", "ZabbixHostClient.ListAsync(ZabbixHostGetParameters, CancellationToken)" },
        { """await zabbix.Hosts.GetAsync(10084, cancellationToken);""", "ZabbixHostClient.GetAsync(ZabbixHostId, CancellationToken)" },
        { """await zabbix.Hosts.GetByNameAsync("00042", cancellationToken);""", "ZabbixHostClient.GetByNameAsync(string, CancellationToken)" },
        { """await zabbix.Hosts.FindByNameAsync("web-01");""", "ZabbixHostClient.FindByNameAsync(string, CancellationToken)" },
        { """await zabbix.Hosts.ListAsync();""", "ZabbixHostClient.ListAsync(CancellationToken)" },
        { """await zabbix.Hosts.ListAsync(cancellationToken);""", "ZabbixHostClient.ListAsync(CancellationToken)" },
        { """await zabbix.Hosts.ListAsync(q => q.Search.VisibleName = "web");""", "ZabbixHostClient.ListAsync(Action<ZabbixHostGetParameters>, CancellationToken)" },
        { """await zabbix.Hosts.ListAsync(q => { q.Limit = 10; q.Filter.Status = [ZabbixHostStatus.Enabled]; }, cancellationToken);""", "ZabbixHostClient.ListAsync(Action<ZabbixHostGetParameters>, CancellationToken)" },
        { """await zabbix.Hosts.ListAsync(parameters);""", "ZabbixHostClient.ListAsync(ZabbixHostGetParameters, CancellationToken)" },
        { """await zabbix.Hosts.ListAsync(parameters, cancellationToken);""", "ZabbixHostClient.ListAsync(ZabbixHostGetParameters, CancellationToken)" },
        { """await zabbix.Hosts.ListAsync(new ZabbixHostGetParameters { Limit = 10 });""", "ZabbixHostClient.ListAsync(ZabbixHostGetParameters, CancellationToken)" },
        { """await zabbix.Hosts.CountAsync();""", "ZabbixHostClient.CountAsync(CancellationToken)" },
        { """await zabbix.Hosts.CountAsync(q => q.Search.VisibleName = "web", cancellationToken);""", "ZabbixHostClient.CountAsync(Action<ZabbixHostGetParameters>, CancellationToken)" },
        { """await zabbix.Hosts.CountAsync(parameters);""", "ZabbixHostClient.CountAsync(ZabbixHostGetParameters, CancellationToken)" },
        {
            """
            ZabbixHostId id = await zabbix.Hosts.CreateAsync("web-02", [linux], h =>
            {
                h.Interfaces = [ZabbixInterface.Agent(IPAddress.Parse("10.0.0.2"))];
                h.Tags = [("env", "prod")];
            });
            """,
            "ZabbixHostClient.CreateAsync(string, IReadOnlyList<ZabbixHostGroupRequest>, Action<ZabbixHostCreateRequest>, CancellationToken)"
        },
        { """await zabbix.Hosts.CreateAsync("web-02", [linux], h => h.Status = ZabbixHostStatus.Disabled);""", "ZabbixHostClient.CreateAsync(string, IReadOnlyList<ZabbixHostGroupRequest>, Action<ZabbixHostCreateRequest>, CancellationToken)" },
        { """await zabbix.Hosts.CreateAsync("web-02", [linux], h => h.Status = ZabbixHostStatus.Disabled, cancellationToken);""", "ZabbixHostClient.CreateAsync(string, IReadOnlyList<ZabbixHostGroupRequest>, Action<ZabbixHostCreateRequest>, CancellationToken)" },
        { """await zabbix.Hosts.CreateAsync("web-02", [linux]);""", "ZabbixHostClient.CreateAsync(string, IReadOnlyList<ZabbixHostGroupRequest>, CancellationToken)" },
        { """await zabbix.Hosts.CreateAsync("web-02", [linux], cancellationToken);""", "ZabbixHostClient.CreateAsync(string, IReadOnlyList<ZabbixHostGroupRequest>, CancellationToken)" },
        { """await zabbix.Hosts.CreateAsync(new("web-02", [linux]) { Tags = [("env", "prod")] });""", "ZabbixHostClient.CreateAsync(ZabbixHostCreateRequest, CancellationToken)" },
        { """await zabbix.Hosts.CreateAsync(new("web-02", [linux]) { Tags = [("env", "prod")] }, cancellationToken);""", "ZabbixHostClient.CreateAsync(ZabbixHostCreateRequest, CancellationToken)" },
        { """await zabbix.Hosts.CreateAsync([new("web-02", [linux]), new("web-03", [linux])]);""", "ZabbixHostClient.CreateAsync(IEnumerable<ZabbixHostCreateRequest>, CancellationToken)" },
        { """await zabbix.HostGroups.CreateAsync(new("Linux servers") { Uuid = "6f1ed29f0b1a4b4e8c3a8c4b2e5d7a90" });""", "ZabbixHostGroupClient.CreateAsync(ZabbixHostGroupCreateRequest, CancellationToken)" },
        { """await zabbix.HostGroups.CreateAsync("Linux servers");""", "ZabbixHostGroupClient.CreateAsync(string, CancellationToken)" },
        { """await zabbix.HostGroups.CreateAsync("Linux servers", g => g.Uuid = "6f1ed29f0b1a4b4e8c3a8c4b2e5d7a90");""", "ZabbixHostGroupClient.CreateAsync(string, Action<ZabbixHostGroupCreateRequest>, CancellationToken)" },
        { """await zabbix.Items.CreateAsync(1UL, "Requests", ZabbixItemType.Trapper, ZabbixItemKey.Parse("app.requests"), ZabbixItemValueType.Unsigned, i => { i.TrapperHosts = [IPNetwork.Parse("10.0.0.0/8"), IPAddress.IPv6Loopback]; i.Delay = TimeSpan.Zero; });""", "ZabbixItemClient.CreateAsync(ZabbixHostId, string, ZabbixItemType, ZabbixItemKey, ZabbixItemValueType, Action<ZabbixItemCreateRequest>, CancellationToken)" },
        { """await zabbix.Items.CreateAsync(1UL, "Requests", ZabbixItemType.Trapper, ZabbixItemKey.Parse("app.requests"), ZabbixItemValueType.Unsigned);""", "ZabbixItemClient.CreateAsync(ZabbixHostId, string, ZabbixItemType, ZabbixItemKey, ZabbixItemValueType, CancellationToken)" },
        // the typed key's create beside the short create: its value type from the key, its name the key's until the lambda names it
        { """await zabbix.Items.CreateAsync(1UL, pending, ZabbixItemType.Trapper);""", "ZabbixItemClient.CreateAsync<ulong>(ZabbixHostId, ZabbixItemKey<ulong>, ZabbixItemType, CancellationToken)" },
        { """await zabbix.Items.CreateAsync(1UL, pending, ZabbixItemType.Trapper, cancellationToken);""", "ZabbixItemClient.CreateAsync<ulong>(ZabbixHostId, ZabbixItemKey<ulong>, ZabbixItemType, CancellationToken)" },
        { """await zabbix.Items.CreateAsync(1UL, pending, ZabbixItemType.Trapper, i => i.Name = "Pending orders");""", "ZabbixItemClient.CreateAsync<ulong>(ZabbixHostId, ZabbixItemKey<ulong>, ZabbixItemType, Action<ZabbixItemCreateRequest>, CancellationToken)" },
        { """await zabbix.Items.CreateAsync(1UL, balance, ZabbixItemType.Trapper, ZabbixItemValueType.Float);""", "ZabbixItemClient.CreateAsync<long>(ZabbixHostId, ZabbixItemKey<long>, ZabbixItemType, ZabbixItemValueType, CancellationToken)" },
        { """await zabbix.Items.CreateAsync(1UL, line, ZabbixItemType.Trapper, ZabbixItemValueType.Log, i => i.LogTimeFormat = "yyyy-MM-dd hh:mm:ss", cancellationToken);""", "ZabbixItemClient.CreateAsync<string>(ZabbixHostId, ZabbixItemKey<string>, ZabbixItemType, ZabbixItemValueType, Action<ZabbixItemCreateRequest>, CancellationToken)" },
        { """await zabbix.Hosts.UpdateAsync(new(10084) { Status = ZabbixHostStatus.Disabled });""", "ZabbixHostClient.UpdateAsync(ZabbixHostUpdateRequest, CancellationToken)" },
        { """await zabbix.Hosts.ByName("web-02").UpdateAsync(h => h.Status = ZabbixHostStatus.Disabled);""", "ZabbixHostResource.UpdateAsync(Action<ZabbixHostUpdateRequest>, CancellationToken)" },
        { """await zabbix.Hosts.ById(10084).UpdateAsync(h => { h.Status = ZabbixHostStatus.Disabled; h.Tags = [("env", "prod")]; });""", "ZabbixHostResource.UpdateAsync(Action<ZabbixHostUpdateRequest>, CancellationToken)" },
        { """await zabbix.Items.ById(itemId).UpdateAsync(i => i.Delay = TimeSpan.FromMinutes(5));""", "ZabbixItemResource.UpdateAsync(Action<ZabbixItemUpdateRequest>, CancellationToken)" },
        { """await zabbix.HostGroups.ByName("Linux").UpdateAsync(g => g.Name = "Linux servers");""", "ZabbixHostGroupResource.UpdateAsync(Action<ZabbixHostGroupUpdateRequest>, CancellationToken)" },
        { """await zabbix.HostGroups.ById(5).UpdateAsync(g => g.Name = "Linux servers", cancellationToken);""", "ZabbixHostGroupResource.UpdateAsync(Action<ZabbixHostGroupUpdateRequest>, CancellationToken)" },
        { """await zabbix.Hosts.ByName("web-01").Items.ByKey("agent.ping").UpdateAsync(i => i.Status = ZabbixItemStatus.Disabled);""", "ZabbixItemResource.UpdateAsync(Action<ZabbixItemUpdateRequest>, CancellationToken)" },
        { """await zabbix.HostInterfaces.CreateAsync(10084, ZabbixInterface.Snmp(IPAddress.Parse("10.0.0.2")));""", "ZabbixHostInterfaceClient.CreateAsync(ZabbixHostId, ZabbixHostInterfaceRequest, CancellationToken)" },
    };

    [Theory]
    [MemberData(nameof(Calls))]
    public void A_call_binds_the_overload_a_reader_expects(string call, string overload)
    {
        (CSharpCompilation compilation, SyntaxTree tree) = Compile(Declarations + call);

        Assert.Empty(Errors(compilation));
        InvocationExpressionSyntax invocation = tree.GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<InvocationExpressionSyntax>()
            .First(candidate => candidate.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "GetAsync" or "ListAsync" or "GetByNameAsync" or "FindByNameAsync" or "CountAsync" or "CreateAsync" or "UpdateAsync" });
        var bound = (IMethodSymbol)compilation.GetSemanticModel(tree).GetSymbolInfo(invocation, TestContext.Current.CancellationToken).Symbol!;
        Assert.Equal(overload, bound.ToDisplayString(Signature));
    }

    private static List<Diagnostic> Errors(string statements) => Errors(Compile(Declarations + statements).Compilation);

    private static List<Diagnostic> Errors(CSharpCompilation compilation)
        => [.. compilation.GetDiagnostics(TestContext.Current.CancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)];

    private static (CSharpCompilation Compilation, SyntaxTree Tree) Compile(string statements)
    {
        SyntaxTree tree = CSharpSyntaxTree.ParseText(Usings + statements, new CSharpParseOptions(LanguageVersion.CSharp14), cancellationToken: TestContext.Current.CancellationToken);
        CSharpCompilation compilation = CSharpCompilation.Create(
            "RequestProbe",
            [tree],
            s_references.Value,
            new CSharpCompilationOptions(OutputKind.ConsoleApplication, nullableContextOptions: NullableContextOptions.Enable));
        return (compilation, tree);
    }
}
