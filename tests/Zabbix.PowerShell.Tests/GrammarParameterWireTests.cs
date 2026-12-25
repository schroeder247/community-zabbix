// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
extern alias ZabbixGenerator;

using System.Collections;
using System.Globalization;
using System.Management.Automation;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using ZabbixGenerator::Community.Zabbix.Generator;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// What every parameter of one of Zabbix's grammars sends, enumerated, not sampled: each such parameter of every command
/// (an update interval, a length of time, a port, the allowed hosts, an item key) is given the forms a script writes it
/// in (unquoted as PowerShell reads a number with a suffix, quoted, a user macro, an LLD macro, a time span, the SDK's
/// own value, a number, empty text, text outside the grammar, a row whose columns are text as <c>Import-Csv</c> gives
/// them), and what reaches the wire is the text Zabbix writes for it: the SDK type's reading of the text the form stands
/// for, as the command sent it when the parameter was a string the request parsed. Text the type refuses is refused at
/// binding, naming the parameter, before any write.
/// </summary>
public sealed class GrammarParameterWireTests
{
    private const int Parts = 4;
    private const string PipedId = "4711";

    /// <summary>One part of every grammar parameter the test runs.</summary>
    /// <param name="part">The part, from 0.</param>
    internal static TheoryData<string> CasesOf(int part) => [.. Grammar.Cases.Value.Select(c => c.Key).Where((_, index) => index % Parts == part)];

    [Fact]
    public void Every_grammar_parameter_of_a_request_and_every_hand_written_one_is_enumerated()
    {
        string[] keys = [.. Grammar.Cases.Value.Select(c => c.Key)];

        Assert.True(keys.Length >= 150, $"{keys.Length} grammar parameters");
        Assert.Contains("New-ZbxItem -TrapperHosts", keys);
        Assert.Contains("Set-ZbxItem -Key", keys);
        Assert.Contains("New-ZbxHttpTestStep -Timeout", keys);
        Assert.Contains("Set-ZbxHousekeeping -CompressOlder", keys);
        Assert.Contains("New-ZbxHost -InterfacePort", keys);
        Assert.Contains("Send-ZbxData -Key", keys);
        Assert.Contains("Start-ZbxWatch -Key", keys);
        Assert.Contains("Copy-ZbxItem -Key", keys);
        Assert.Contains("Get-ZbxAgentItem -Key", keys);
        Assert.Contains("Initialize-ZbxAgentHost -Key", keys);
    }

    // A_grammar_parameter_sends_each_form_as_Zabbix_writes_it, for one parameter.
    internal static async Task RunAsync(string key)
    {
        Grammar.Case grammarCase = Grammar.Cases.Value.Single(c => c.Key == key);
        List<string> violations = [];
        // A command that leaves work running can have a request on its way when it is stopped, which a server shared with the
        // next form would count as that form's: each of its forms has a server of its own.
        IEnumerable<Grammar.Form[]> batches = grammarCase.Cleanup is null ? [[.. grammarCase.Forms()]] : grammarCase.Forms().Select(static form => new[] { form });
        foreach (Grammar.Form[] forms in batches) await RunAsync(grammarCase, forms, violations);

        Assert.True(violations.Count == 0, key + "\n" + string.Join('\n', violations));
    }

    private static async Task RunAsync(Grammar.Case grammarCase, Grammar.Form[] forms, List<string> violations)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        await using FakeTrapper trapper = FakeTrapper.Start();
        trapper.On("sender data", FakeTrapper.Success(1, 0));
        trapper.Otherwise = _ => "1";
        string version = grammarCase.Command.EndsWith("-ZbxHostInterface", StringComparison.Ordinal) ? "7.4.16" : "8.0.0";
        server.On("apiinfo.version", "\"" + version + "\"");
        // A singleton's update answers the names of the fields it changed, which the generic server doesn't know.
        server.On("housekeeping.update", "[]").On("authentication.update", "[]").On("settings.update", "[]");
        grammarCase.Setup?.Invoke(server);
        server.OnAny(PipelineMatrixTests.Matrix.Answer);
        using Shell shell = Shell.Open();
        shell.Connect(server, "-Trapper 127.0.0.1:" + trapper.Port.ToString(CultureInfo.InvariantCulture));

        foreach (Grammar.Form form in forms)
        {
            int calls = server.Calls.Count;
            int frames = trapper.Frames.Count;
            string script = form.Script.Replace("{trapper}", trapper.Port.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
            Run run = shell.Invoke(script);
            string? expected = Grammar.Expected(grammarCase.Type, form.Text);
            string? sent = await grammarCase.ReadAsync(run, server, calls, trapper, frames);
            if (grammarCase.Cleanup is { } cleanup) shell.Invoke(cleanup);
            if (expected is not null)
            {
                foreach (ErrorRecord error in run.Errors) violations.Add($"{form.Name}: error {error.FullyQualifiedErrorId}: {error.Exception.Message}");
                if (sent != expected) violations.Add($"{form.Name}: sent {Said(sent)}, expected {Said(expected)}");
                continue;
            }
            // Refused at binding, naming the parameter, with nothing written: by the transformation, or an empty text by the
            // binder's own cast (ZabbixPipedRecord.IsEmptyCell).
            if (!run.Errors.Any(error => error.Exception is ParameterBindingException binding
                    && string.Equals(binding.ParameterName, grammarCase.Parameter, StringComparison.OrdinalIgnoreCase)
                    && (error.FullyQualifiedErrorId.StartsWith("ParameterArgumentValidationError", StringComparison.Ordinal)
                        || error.FullyQualifiedErrorId.StartsWith("ParameterArgumentTransformationError", StringComparison.Ordinal)
                        || (form.Text.Length == 0 && error.FullyQualifiedErrorId.StartsWith("CannotConvertArgument", StringComparison.Ordinal)))))
                violations.Add($"{form.Name}: expected a binding error naming -{grammarCase.Parameter}, got " + (run.Errors.Count == 0 ? "none" : string.Join(", ", run.Errors.Select(e => e.FullyQualifiedErrorId))));
            if (sent is not null) violations.Add($"{form.Name}: refused text reached the wire as {Said(sent)}");
        }
    }

    private static string Said(string? text) => text is null ? "nothing" : "'" + text + "'";

    /// <summary>The model: the grammar parameters, the forms of each grammar, and where each command's value is read.</summary>
    internal static class Grammar
    {
        public static readonly Lazy<IReadOnlyList<Case>> Cases = new(Build);

        // The forms of each grammar: the script fragment, and the text it stands for, as the command took it when the
        // parameter was a string (a time span the length Zabbix writes; a list the comma-separated text).
        private static readonly Dictionary<Type, (string Script, string Text)[]> s_forms = new()
        {
            [typeof(ZabbixDuration)] =
            [
                ("90d", "90d"), ("30s", "30s"), ("1y", "1y"), ("'1w'", "1w"), ("'{$HISTORY}'", "{$HISTORY}"), ("'{#LIFETIME}'", "{#LIFETIME}"),
                ("(New-TimeSpan -Days 90)", ZabbixDuration.FromTimeSpan(TimeSpan.FromDays(90)).ToString()),
                ("([Community.Zabbix.ZabbixDuration]::Parse('1h'))", "1h"), ("60", "60"), ("''", string.Empty), ("'90 days'", "90 days"),
            ],
            [typeof(ZabbixInterval)] =
            [
                ("'1m;10s/1-5,09:00-18:00'", "1m;10s/1-5,09:00-18:00"), ("5m", "5m"), ("'{$DELAY}'", "{$DELAY}"), ("'{#DELAY}'", "{#DELAY}"),
                ("([timespan]::FromMinutes(5))", ZabbixInterval.FromTimeSpan(TimeSpan.FromMinutes(5)).ToString()),
                ("([Community.Zabbix.ZabbixInterval]::Parse('1m;wd1-5h9'))", "1m;wd1-5h9"), ("60", "60"), ("''", string.Empty), ("'5 minutes'", "5 minutes"),
            ],
            [typeof(ZabbixPort)] =
            [
                ("161", "161"), ("'10050'", "10050"), ("'{$AGENT_PORT}'", "{$AGENT_PORT}"), ("'{#PORT}'", "{#PORT}"),
                ("([Community.Zabbix.ZabbixPort]::Parse('80'))", "80"), ("'http'", "http"), ("70000", "70000"), ("''", string.Empty),
            ],
            [typeof(ZabbixPeer)] =
            [
                ("'10.0.0.0/8, ::1,{HOST.CONN}'", "10.0.0.0/8, ::1,{HOST.CONN}"), ("'10.0.0.0/8','::1'", "10.0.0.0/8,::1"),
                ("([ipaddress]'192.0.2.1'), ([System.Net.IPNetwork]::Parse('10.0.0.0/8')), 'monitor.example'", "192.0.2.1,10.0.0.0/8,monitor.example"),
                ("'{$TRAPPER_HOSTS}'", "{$TRAPPER_HOSTS}"), ("''", string.Empty), ("'10.0.0.0/33'", "10.0.0.0/33"),
            ],
            [typeof(ZabbixItemKey)] =
            [
                ("'system.cpu.load[all,avg1]'", "system.cpu.load[all,avg1]"), ("agent.ping", "agent.ping"),
                ("'vfs.fs.size[{#FSNAME},{$MODE}]'", "vfs.fs.size[{#FSNAME},{$MODE}]"), ("'trap.key['", "trap.key["), ("''", string.Empty),
            ],
            [typeof(ZabbixColor)] =
            [
                ("'1A7C11'", "1A7C11"), ("'aabbcc'", "aabbcc"), ("([Community.Zabbix.ZabbixColor]::FromRgb(1, 2, 3))", "010203"),
                ("'GG0000'", "GG0000"), ("'FFF'", "FFF"), ("''", string.Empty),
            ],
            [typeof(ZabbixTimePeriod)] =
            [
                ("'1-5,09:00-18:00'", "1-5,09:00-18:00"), ("'1-5,09:00-18:00;6,9:30-12:00'", "1-5,09:00-18:00;6,9:30-12:00"), ("'{$WORKING_HOURS}'", "{$WORKING_HOURS}"),
                ("([Community.Zabbix.ZabbixTimePeriod]::Parse('7,00:00-24:00'))", "7,00:00-24:00"), ("'1-5,18:00-09:00'", "1-5,18:00-09:00"), ("''", string.Empty),
            ],
            [typeof(ZabbixMacroName)] =
            [
                ("SNMP_COMMUNITY", "SNMP_COMMUNITY"), ("'{$SNMP_COMMUNITY}'", "{$SNMP_COMMUNITY}"), ("'snmp.community'", "snmp.community"),
                ("'LOW_SPACE_LIMIT:/tmp'", "LOW_SPACE_LIMIT:/tmp"), ("([Community.Zabbix.ZabbixMacroName]::Parse('PASS').WithRegexContext('^db'))", "{$PASS:regex:\"^db\"}"),
                ("'SNMP COMMUNITY'", "SNMP COMMUNITY"), ("''", string.Empty),
            ],
            [typeof(ZabbixLldMacroName)] =
            [
                ("FSNAME", "FSNAME"), ("'{#FSNAME}'", "{#FSNAME}"), ("'#ifname'", "#ifname"), ("'{$FSNAME}'", "{$FSNAME}"), ("''", string.Empty),
            ],
        };

        // The text a row carries in each grammar's column.
        private static readonly Dictionary<Type, string> s_rows = new()
        {
            [typeof(ZabbixDuration)] = "2w",
            [typeof(ZabbixInterval)] = "30s;wd1-5h9",
            [typeof(ZabbixPort)] = "162",
            [typeof(ZabbixPeer)] = "192.0.2.0/24, {$TRAPPER_HOSTS}",
            [typeof(ZabbixItemKey)] = "net.if.in[eth0]",
            [typeof(ZabbixColor)] = "00CC00",
            [typeof(ZabbixTimePeriod)] = "1-7,00:00-24:00",
            [typeof(ZabbixMacroName)] = "BACKUP_DIR",
            [typeof(ZabbixLldMacroName)] = "IFNAME",
        };

        /// <summary>What the wire carries for <paramref name="text"/>: the type's reading of it as Zabbix writes it; null when the type refuses it.</summary>
        public static string? Expected(Type grammar, string text)
        {
            try
            {
                if (grammar == typeof(ZabbixPeer)) return string.Join(',', ZabbixPeer.ParseList(text));
                return grammar.GetMethod("Parse", [typeof(string)])!.Invoke(null, [text])!.ToString();
            }
            catch (TargetInvocationException failure) when (failure.InnerException is FormatException or ArgumentException or OverflowException)
            {
                return null;
            }
            catch (Exception failure) when (failure is FormatException or ArgumentException or OverflowException)
            {
                return null;
            }
        }

        private static IReadOnlyList<Case> Build()
        {
            var cases = new List<Case>();
            foreach (Type type in ModuleUnderTest.AllCmdlets.OrderBy(t => t.Name, StringComparer.Ordinal))
            {
                if (ParameterShapeTests.RequestOf(type) is not { } record) continue;
                CmdletAttribute cmdlet = type.GetCustomAttribute<CmdletAttribute>()!;
                string command = cmdlet.VerbName + "-" + cmdlet.NounName;
                foreach (PropertyInfo member in record.GetProperties())
                {
                    if (ParameterShapeTests.GrammarOf(member.PropertyType) is not { } grammar) continue;
                    if (type.GetProperty(member.Name) is not { } parameter || !parameter.GetCustomAttributes<ParameterAttribute>(true).Any()) continue;
                    string wire = member.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? member.Name;
                    cases.Add(Special(command, member.Name, grammar, wire) ?? Generic(type, cmdlet, command, parameter, grammar, wire));
                }
            }
            Type host = typeof(Commands.NewZbxHostCommand);
            cases.Add(Generic(host, host.GetCustomAttribute<CmdletAttribute>()!, "New-ZbxHost", host.GetProperty("InterfacePort")!, typeof(ZabbixPort), "port"));
            cases.Add(new Case("Send-ZbxData", "Key", typeof(ZabbixItemKey), "Send-ZbxData web-01 {0} 1 -Server 127.0.0.1:{trapper} -Confirm:$false",
                "[pscustomobject]@{ Host = 'web-01'; Key = {0}; Value = '1' } | Send-ZbxData -Server 127.0.0.1:{trapper} -Confirm:$false", Read: Trapper("sender data", "key")));
            cases.Add(new Case("Send-ZbxHistory", "Key", typeof(ZabbixItemKey), "Send-ZbxHistory web-01 {0} 1 -Clock 1700000000 -Confirm:$false",
                "[pscustomobject]@{ Host = 'web-01'; Key = {0}; Value = '1'; Clock = '1700000000' } | Send-ZbxHistory -Confirm:$false", Read: Api("key", m => m == "history.push")));
            cases.Add(new Case("Start-ZbxWatch", "Key", typeof(ZabbixItemKey), "Start-ZbxWatch probe -Host 10084 -Key {0} -Force", null,
                Read: Api("key_", m => m == "item.get", wait: true), Setup: EchoItems, Cleanup: "Get-Job | Remove-Job -Force"));
            cases.Add(new Case("Copy-ZbxItem", "Key", typeof(ZabbixItemKey), "Copy-ZbxItem 10084 10085 -Key {0} -Confirm:$false", null,
                Read: Api("key_", m => m == "item.get"), Setup: EchoItems));
            // Two commands whose key took any text before: the forms the grammar takes reach the wire as they did.
            cases.Add(new Case("Get-ZbxAgentItem", "Key", typeof(ZabbixItemKey), "Get-ZbxAgentItem 127.0.0.1:{trapper} -Key {0}", null,
                Read: AgentKey, ValidOnly: true));
            cases.Add(new Case("Initialize-ZbxAgentHost", "Key", typeof(ZabbixItemKey), "Initialize-ZbxAgentHost -Key {0} -HostName web-01 -Confirm:$false", null,
                Read: Api("key_", m => m == "item.create"), Setup: Provisioning, ValidOnly: true));
            return cases;
        }

        // The hand-written commands whose request a grammar parameter fills, with what each needs besides it.
        private static Case? Special(string command, string parameter, Type grammar, string wire) => command switch
        {
            "New-ZbxHttpTest" => new Case(command, parameter, grammar, "New-ZbxHttpTest -Name t -Host 10084 -Step @{ name = 'Home'; url = 'http://localhost/' } -" + parameter + " {0} -Force", null, Read: Api(wire)),
            "Set-ZbxHttpTest" => new Case(command, parameter, grammar, "Set-ZbxHttpTest -Id 5 -" + parameter + " {0} -Force", null, Read: Api(wire)),
            _ => null,
        };

        // A generated command, or a hand-written one built as the generated are: a nested-record builder writes the wire
        // table, a New- creates through its AdditionalProperty set (the server's required fields in the hashtable), a Set-
        // changes the object whose id is piped, a singleton Set- changes the one object.
        private static Case Generic(Type type, CmdletAttribute cmdlet, string command, PropertyInfo parameter, Type grammar, string wire)
        {
            bool server = typeof(ZabbixServerCmdlet).IsAssignableFrom(type);
            Type? changed = PipelineMatrixTests.Matrix.TargetOf(type);
            string set = ParameterAttribute.AllParameterSets;
            if (cmdlet.VerbName == VerbsCommon.New && type.GetProperty("AdditionalProperty")?.GetCustomAttributes<ParameterAttribute>(true).Any(u => u.ParameterSetName == ZabbixParameterSets.AdditionalProperty) == true)
                set = ZabbixParameterSets.AdditionalProperty;
            var arguments = new List<string> { command };
            foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.Name == parameter.Name || property.Name == "AdditionalProperty") continue;
                ParameterAttribute[] uses = [.. property.GetCustomAttributes<ParameterAttribute>(true)];
                if (!uses.Any(u => u.Mandatory && (u.ParameterSetName == set || u.ParameterSetName == ParameterAttribute.AllParameterSets))) continue;
                arguments.Add("-" + property.Name + " " + ValueOf(property.PropertyType));
            }
            if (cmdlet.SupportsShouldProcess) arguments.Add("-Confirm:$false");
            if (type.GetProperty("Force") is not null) arguments.Add("-Force");
            if (set == ZabbixParameterSets.AdditionalProperty) arguments.Add("-AdditionalProperty @{ " + string.Join("; ", RequiredFields(type, wire)) + " }");
            string call = string.Join(' ', arguments);
            bool byName = parameter.GetCustomAttributes<ParameterAttribute>(true).Any(u => u.ValueFromPipelineByPropertyName);
            string? idMember = changed is not null ? PipelineMatrixTests.Matrix.Shape(changed)?.IdMember : null;
            string template = (changed is not null ? "'" + PipedId + "' | " : string.Empty) + call + " -" + parameter.Name + " {0}";
            string? row = !byName ? null
                : "[pscustomobject]@{ " + (idMember is not null ? idMember + " = '" + PipedId + "'; " : string.Empty) + parameter.Name + " = {0} } | " + call;
            return new Case(command, parameter.Name, grammar, template, row, Read: server ? Api(wire) : Built(wire));
        }

        // A New-'s required fields but this one, through -AdditionalProperty, as the pipeline matrix gives them.
        private static string[] RequiredFields(Type type, string wire)
        {
            ApiDescription description = ApiDescription.Read(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "schema", "zabbix-api.json")));
            string noun = type.Name["New".Length..^"Command".Length];
            TypeDescription? request = description.Types.FirstOrDefault(t => t.Role == "request" && t.Method?.EndsWith(".create", StringComparison.Ordinal) == true && t.Name == noun.Replace("Zbx", string.Empty, StringComparison.Ordinal) + "CreateRequest");
            return request is null ? [] : [.. request.Fields.Where(f => f.Required && f.Wire != wire).Select(f => f.Wire + " = " + Dummy(f.Kind))];
        }

        private static string Dummy(string kind) => kind switch
        {
            "string" => "'zbx-x'",
            "itemkey" => "'zbx.x'",
            "port" => "'10050'",
            "interval" or "duration" => "'1m'",
            "int" or "long" or "double" or "bool" => "0",
            "id" => "'1'",
            _ when kind.StartsWith("enum:", StringComparison.Ordinal) => "0",
            _ when kind.StartsWith("list:", StringComparison.Ordinal) => "@()",
            _ => "@{}",
        };

        private static string ValueOf(Type type)
        {
            Type t = Nullable.GetUnderlyingType(type) ?? type;
            if (t.IsArray) t = t.GetElementType()!;
            if (t == typeof(string)) return "'zbx-x'";
            if (t == typeof(System.Security.SecureString)) return "(ConvertTo-SecureString 'x' -AsPlainText -Force)";
            if (t.IsEnum) return "'" + Enum.GetNames(t)[0] + "'";
            if (t == typeof(ulong) || t.IsGenericType || typeof(IZabbixId).IsAssignableFrom(t)) return "'1'";   // a typed id binds from its number
            if (t == typeof(int) || t == typeof(long)) return "1";
            if (t == typeof(Hashtable)) return "@{}";
            return "$null";
        }

        // An item.get answers the keys its filter names, each an item of host 10084.
        private static void EchoItems(FakeZabbix server) => server.On("item.get", parameters =>
        {
            string[] keys = parameters.TryGetProperty("filter", out JsonElement filter) && filter.TryGetProperty("key_", out JsonElement key)
                ? key.ValueKind == JsonValueKind.Array ? [.. key.EnumerateArray().Select(k => k.GetString()!)] : [key.GetString()!]
                : [];
            return JsonSerializer.Serialize(keys.Select((k, i) => new Dictionary<string, string> { ["itemid"] = (i + 1).ToString(CultureInfo.InvariantCulture), ["hostid"] = "10084", ["key_"] = k, ["name"] = k }));
        });

        // A host Initialize-ZbxAgentHost creates, with no items yet.
        private static void Provisioning(FakeZabbix server) => server
            .On("host.get", "[]").On("hostgroup.get", "[]")
            .On("hostgroup.create", """{"groupids":["7"]}""").On("host.create", """{"hostids":["100"]}""")
            .On("hostinterface.get", """[{"interfaceid":"10","hostid":"100","type":1}]""").On("item.get", "[]")
            .On("item.create", parameters => JsonSerializer.Serialize(new { itemids = (parameters.ValueKind == JsonValueKind.Array ? parameters.EnumerateArray() : Enumerable.Repeat(parameters, 1)).Select((_, i) => (i + 1).ToString(CultureInfo.InvariantCulture)).ToArray() }));

        // The value of the wire field in the first API call that carries it (a write's, unless a get is named), its
        // elements joined by commas.
        private static Reader Api(string wire, Func<string, bool>? method = null, bool wait = false) => async (run, server, calls, trapper, frames) =>
        {
            method ??= m => !m.EndsWith(".get", StringComparison.Ordinal) && m != "apiinfo.version";
            // A watch reads in its job, after the command returned: each call that arrives is looked at, for a while.
            DateTimeOffset deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(wait && run.Errors.Count == 0 ? 10 : 0);
            while (true)
            {
                TaskCompletionSource<string> next = server.ExpectArrival();
                foreach ((string name, JsonElement parameters, _) in server.Calls.Skip(calls))
                    if (method(name) && Find(parameters, wire) is { } found) return Text(found);
                TimeSpan left = deadline - DateTimeOffset.UtcNow;
                if (left <= TimeSpan.Zero) return null;
                try
                {
                    await next.Task.WaitAsync(left);
                }
                catch (TimeoutException)
                {
                    return null;
                }
            }
        };

        // The field of the record a nested-record builder writes, as the record goes on the wire.
        private static Reader Built(string wire) => (run, _, _, _, _) =>
            Task.FromResult(run.Output.Select(o => Find(ZabbixJsonShape.FromShell(new Hashtable { ["built"] = o }), wire)).FirstOrDefault(v => v is not null) is { } found ? Text(found) : null);

        // The field of the first trapper frame of a request.
        private static Reader Trapper(string request, string wire) => (_, _, _, trapper, frames) =>
            Task.FromResult(trapper.Frames.Skip(frames).Where(f => f.Request == request).Select(f => Find(JsonElement.Parse(f.Text), wire)).FirstOrDefault(v => v is not null) is { } found
                ? Text(found) : null);

        // The key an agent was asked for: a passive check's JSON names it, the plain protocol is the key itself.
        private static Task<string?> AgentKey(Run run, FakeZabbix server, int calls, FakeTrapper trapper, int frames)
        {
            (string Request, string Text)? frame = trapper.Frames.Skip(frames).Cast<(string, string)?>().FirstOrDefault();
            if (frame is not { } sent) return Task.FromResult<string?>(null);
            try
            {
                return Task.FromResult(Find(JsonElement.Parse(sent.Text), "key") is { } found ? Text(found) : null);
            }
            catch (JsonException)
            {
                return Task.FromResult<string?>(sent.Text.TrimEnd('\n'));
            }
        }

        private static JsonElement? Find(JsonElement element, string wire)
        {
            if (element.ValueKind == JsonValueKind.Object)
            {
                if (element.TryGetProperty(wire, out JsonElement value)) return value;
                foreach (JsonProperty property in element.EnumerateObject())
                    if (Find(property.Value, wire) is { } nested) return nested;
            }
            else if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in element.EnumerateArray())
                    if (Find(item, wire) is { } nested) return nested;
            }
            return null;
        }

        private static string Text(JsonElement value) => value.ValueKind switch
        {
            JsonValueKind.String => value.GetString()!,
            JsonValueKind.Array => string.Join(',', value.EnumerateArray().Select(Text)),
            _ => value.GetRawText(),
        };

        public delegate Task<string?> Reader(Run run, FakeZabbix server, int calls, FakeTrapper trapper, int frames);

        public sealed record Form(string Name, string Script, string Text);

        /// <summary>One command's grammar parameter: the script with <c>{0}</c> for the value, and the row it takes it by, if any.</summary>
        public sealed record Case(string Command, string Parameter, Type Type, string Template, string? Row, Reader Read,
            Action<FakeZabbix>? Setup = null, string? Cleanup = null, bool ValidOnly = false)
        {
            public string Key => Command + " -" + Parameter;

            public Task<string?> ReadAsync(Run run, FakeZabbix server, int calls, FakeTrapper trapper, int frames) => Read(run, server, calls, trapper, frames);

            public IEnumerable<Form> Forms()
            {
                foreach ((string script, string text) in s_forms[Type])
                {
                    if (ValidOnly && (Expected(Type, text) is null || text.Length == 0)) continue;
                    yield return new Form(script, Template.Replace("{0}", script, StringComparison.Ordinal), text);
                }
                if (Row is not null)
                {
                    string text = s_rows[Type];
                    yield return new Form("a row's '" + text + "'", Row.Replace("{0}", "'" + text.Replace("'", "''", StringComparison.Ordinal) + "'", StringComparison.Ordinal), text);
                    yield return new Form("a row's 'not ( a value'", Row.Replace("{0}", "'not ( a value'", StringComparison.Ordinal), "not ( a value");
                }
            }
        }
    }
}

/// <summary>The first quarter of the grammar parameters.</summary>
public sealed class GrammarParameterWire0Tests
{
    public static TheoryData<string> Cases => GrammarParameterWireTests.CasesOf(0);

    [Theory, MemberData(nameof(Cases))]
    public Task A_grammar_parameter_sends_each_form_as_Zabbix_writes_it(string key) => GrammarParameterWireTests.RunAsync(key);
}

/// <summary>The second quarter of the grammar parameters.</summary>
public sealed class GrammarParameterWire1Tests
{
    public static TheoryData<string> Cases => GrammarParameterWireTests.CasesOf(1);

    [Theory, MemberData(nameof(Cases))]
    public Task A_grammar_parameter_sends_each_form_as_Zabbix_writes_it(string key) => GrammarParameterWireTests.RunAsync(key);
}

/// <summary>The third quarter of the grammar parameters.</summary>
public sealed class GrammarParameterWire2Tests
{
    public static TheoryData<string> Cases => GrammarParameterWireTests.CasesOf(2);

    [Theory, MemberData(nameof(Cases))]
    public Task A_grammar_parameter_sends_each_form_as_Zabbix_writes_it(string key) => GrammarParameterWireTests.RunAsync(key);
}

/// <summary>The last quarter of the grammar parameters.</summary>
public sealed class GrammarParameterWire3Tests
{
    public static TheoryData<string> Cases => GrammarParameterWireTests.CasesOf(3);

    [Theory, MemberData(nameof(Cases))]
    public Task A_grammar_parameter_sends_each_form_as_Zabbix_writes_it(string key) => GrammarParameterWireTests.RunAsync(key);
}
