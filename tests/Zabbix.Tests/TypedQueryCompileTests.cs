// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Community.Zabbix.Tests;

/// <summary>
/// What the compiler makes of a typed query (ADR 0032): what Zabbix can send compiles, and what it can't is an error at
/// the line that asks for it, with the message saying what to write instead, never a request the server reads otherwise.
/// </summary>
/// <remarks>Compiling allocates, so these run in the probes' collection, as the request compile tests do.</remarks>
[Collection(nameof(ChannelsProbeTests))]
[Trait("Scope", "Repository")]
public sealed class TypedQueryCompileTests
{
    private const string Prelude = """
        using System;
        using System.Linq;
        using System.Threading.Tasks;
        using Community.Zabbix;

        ZabbixClient zabbix = null!;
        DateTimeOffset since = DateTimeOffset.UtcNow.AddHours(-1);

        """;

    private static readonly Lazy<IReadOnlyList<MetadataReference>> s_references = new(() =>
        [.. MetadataReferences.Platform(path => !Path.GetFileName(path).StartsWith("xunit", StringComparison.OrdinalIgnoreCase)
            && !Path.GetFileName(path).StartsWith("Microsoft.Testing", StringComparison.OrdinalIgnoreCase)
            && !Path.GetFileName(path).Contains("Zabbix.Tests", StringComparison.Ordinal))]);

    [Fact]
    public void What_zabbix_can_send_compiles()
        => Assert.Empty(Errors("""
            var problems = zabbix.Problems
                .Where(p => p.Clock >= since && !p.Acknowledged && p.Severity.In(ZabbixSeverity.High, ZabbixSeverity.Disaster))
                .Where(p => p.Tags["env"] == "prod" || p.Tags["env"] == "staging")
                .OrderByDescending(p => p.EventId)
                .Take(50);
            var hosts = zabbix.Hosts
                .Where(h => (h.HostName == "web-01" || h.Status == ZabbixHostStatus.Disabled) && h.GroupId.In(4UL))
                .Where(h => h.VisibleName.Contains("web") || h.VisibleName.StartsWith("db"))
                .Select(h => new { h.HostId, h.HostName });
            var traces = zabbix.ApmTraces.Where(t => t.Timestamp >= since && t.Timestamp < DateTimeOffset.UtcNow).Skip(100).Take(100);
            var withGroups = zabbix.Hosts.AsQuery().Include(h => h.HostGroups);
            var stale = zabbix.Hosts.Where(h => h.VisibleName.StartsWith("tmp-")).DeleteAsync();
            var disabled = zabbix.Hosts.Where(h => h.VisibleName.StartsWith("tmp-")).UpdateAsync(h => h.Status = ZabbixHostStatus.Disabled);
            var grouped = zabbix.Hosts.Where(h => h.VisibleName.StartsWith("web-")).MassAddAsync(r => r.Groups = [new ZabbixHostGroupId(4)]);
            var ungrouped = zabbix.Templates.Where(t => t.VisibleName.StartsWith("Legacy ")).MassRemoveAsync(r => r.GroupIds = [new ZabbixTemplateGroupId(12)]);
            var ack = zabbix.Problems.Where(p => !p.Acknowledged).AcknowledgeAsync(ZabbixEventActions.Acknowledge);
            var perTrigger = zabbix.Events.Where(e => e.Severity == ZabbixSeverity.High).CountByObjectAsync();
            var scenarios = zabbix.HttpTests.Where(t => t.Name.Contains("login") && t.Monitored).ToListAsync();
            ZabbixWireClient wire = null!;
            var late = wire.Queue.Where(q => q.Delay >= TimeSpan.FromMinutes(5)).CountAsync();
            var byProxy = wire.Queue.CountByAsync(q => q.Proxy);
            var count = zabbix.Items.Where(i => i.Key.Like("system.cpu.*") && i.Status == ZabbixItemStatus.Active).CountAsync();
            """));

    public static TheoryData<string, string, string> Refused => new()
    {
        { "not equal on a filter", """zabbix.Hosts.Where(h => h.Status != ZabbixHostStatus.Enabled);""", "CS0619|no 'not equal'" },
        { "ordering on a filter", """zabbix.Hosts.Where(h => h.ProxyId > 5UL);""", "CS0619|equality only" },
        { "equality on a search-only field", """zabbix.Hosts.Where(h => h.Description == "x");""", "CS0619|search this field but not filter" },
        { "a filter OR a search", """zabbix.Hosts.Where(h => h.HostName == "a" || h.Description.Contains("b"));""", "CS0619|'||' joins two filters" },
        { "not equal on a range", """zabbix.Events.Where(e => e.EventId != 5UL);""", "CS0619|can't exclude one value" },
        { "an upper bound on a lower-bound-only field", """zabbix.Triggers.Where(t => t.MinSeverity <= ZabbixSeverity.High);""", "CS0619|only a lower bound" },
        { "a delete on a get whose service can't delete", """zabbix.Problems.Where(p => p.Recent).DeleteAsync();""", "CS1929|DeleteAsync" },
        { "an update on a get whose service can't update", """zabbix.Problems.Where(p => p.Recent).UpdateAsync(p => { });""", "CS1929|UpdateAsync" },
        { "a mass add on a get whose service has none", """zabbix.Items.Where(i => i.Key.StartsWith("x")).MassAddAsync(r => { });""", "CS1929|MassAddAsync" },
        { "a list of a delay range", """ZabbixWireClient wire = null!; wire.Queue.Where(q => q.Delay >= TimeSpan.FromMinutes(5)).ToListAsync();""", "CS0619|Queue.Take(n).ToListAsync()" },
        { "an offset", """zabbix.Hosts.Where(h => h.Status == ZabbixHostStatus.Enabled).Skip(10);""", "CS0619|no offset" },
        { "a last", """zabbix.Hosts.Where(h => h.Status == ZabbixHostStatus.Enabled).LastAsync();""", "CS0619|OrderByDescending and use FirstAsync" },
        { "a last or default", """zabbix.Hosts.AsQuery().LastOrDefaultAsync();""", "CS0619|OrderByDescending and use FirstAsync" },
        { "a group", """zabbix.Hosts.AsQuery().GroupBy(h => h.Status);""", "CS0619|doesn't group" },
        { "a distinct", """zabbix.Hosts.AsQuery().Distinct();""", "CS0619|answers each record once" },
        { "a field the get can't query", """zabbix.Hosts.Where(h => h.NoSuchField == 1);""", "CS1061|NoSuchField" },
        { "another get's condition", """Func<ZabbixItemWhere, ZabbixCondition<ZabbixItem>> named = i => i.Name == "x"; zabbix.Hosts.Where(named);""", "CS1929|Where" },
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public void What_zabbix_cannot_send_is_a_compile_error_that_says_what_to_write(string what, string statement, string expected)
    {
        string[] parts = expected.Split('|');
        List<Diagnostic> errors = Errors(statement);

        Assert.True(errors.Any(error => error.Id == parts[0] && error.GetMessage(CultureInfo.InvariantCulture).Contains(parts[1], StringComparison.Ordinal)),
            $"{what}: expected {parts[0]} saying \"{parts[1]}\", got {string.Join("; ", errors.Select(error => error.Id + " " + error.GetMessage(CultureInfo.InvariantCulture)))}");
    }

    private static List<Diagnostic> Errors(string statements)
    {
        SyntaxTree tree = CSharpSyntaxTree.ParseText(Prelude + statements, new CSharpParseOptions(LanguageVersion.CSharp14), cancellationToken: TestContext.Current.CancellationToken);
        CSharpCompilation compilation = CSharpCompilation.Create("QueryProbe", [tree], s_references.Value,
            new CSharpCompilationOptions(OutputKind.ConsoleApplication, nullableContextOptions: NullableContextOptions.Enable));
        return [.. compilation.GetDiagnostics(TestContext.Current.CancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)];
    }
}
