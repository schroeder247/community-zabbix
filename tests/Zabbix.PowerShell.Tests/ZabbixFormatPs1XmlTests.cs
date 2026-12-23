// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
extern alias ZabbixGenerator;

using System.Text.RegularExpressions;
using System.Xml.Linq;
using ZabbixGenerator::Community.Zabbix.Generator;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// The modules' views: the generated <c>Community.Zabbix.format.ps1xml</c>, a table, list and wide view per read record
/// derived from the description by <see cref="ZabbixTypesEmitter.GenerateFormat"/>, and the hand-written views of the
/// modules' own types, loaded by the manifests' <c>FormatsToProcess</c>, so a <c>Get-</c> prints a table of what a person
/// reads instead of a 56-line property dump. No view shows an id, a hash or a secret; the object keeps them.
/// </summary>
public sealed class ZabbixFormatPs1XmlTests
{
    private static readonly string SchemaPath = Path.Combine(AppContext.BaseDirectory, "schema", "zabbix-api.json");
    private static readonly string GeneratedFormatPath = Path.Combine(AppContext.BaseDirectory, "Community.Zabbix.format.ps1xml");

    private static readonly HashSet<string> Sent = ZabbixNames.Sent(ApiDescription.Read(File.ReadAllText(SchemaPath)));

    // A described type's full name: its Zabbix prefix, and the namespace the generator writes it into by its role.
    internal static string FullName(string name)
    {
        string prefixed = name.StartsWith("Zabbix", StringComparison.Ordinal) ? name : "Zabbix" + name;
        return ZabbixNames.NamespaceOf(prefixed, Sent) + "." + prefixed;
    }

    [Fact]
    public void The_built_format_ps1xml_matches_a_fresh_regeneration_from_the_current_schema()
    {
        ApiDescription description = ApiDescription.Read(File.ReadAllText(SchemaPath));
        string expected = ZabbixTypesEmitter.GenerateFormat(description);
        string actual = File.ReadAllText(GeneratedFormatPath).Replace("\r\n", "\n", StringComparison.Ordinal);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Every_read_entity_with_an_id_has_a_table_view_that_leads_with_its_name_and_shows_no_id()
    {
        ApiDescription description = ApiDescription.Read(File.ReadAllText(SchemaPath));
        XDocument format = XDocument.Load(GeneratedFormatPath);
        Dictionary<string, XElement> tables = format.Descendants("View")
            .Where(v => v.Element("TableControl") is not null)
            .ToDictionary(v => v.Element("ViewSelectedBy")!.Element("TypeName")!.Value, StringComparer.Ordinal);
        Dictionary<string, ServiceDescription> services = description.Services.GroupBy(s => s.Object).ToDictionary(g => g.Key, g => g.First());

        var missing = new List<string>();
        foreach (TypeDescription read in description.Types.Where(t => t.Role == "read" && t.Object is not null && services.ContainsKey(t.Object)))
        {
            FieldDescription? id = ZabbixCmdletEmitter.EntityIdField(services[read.Object!], read);
            if (id is null) continue;
            string typeName = FullName(read.Name);
            FieldDescription? name = ZabbixCmdletEmitter.EntityNameField(read.Object!, read);
            if (!tables.TryGetValue(typeName, out XElement? view))
            {
                // A singleton document (settings, authentication, the server's info) is one record: a list, no table.
                bool singleton = name is null && !read.Fields.Any(f => f.Kind == "id" && f.Wire == read.Object + "id");
                if (!singleton) missing.Add(typeName);
                continue;
            }
            string[] columns = [.. view.Descendants("PropertyName").Select(p => p.Value)];
            Assert.DoesNotContain(id.Name, columns);
            if (name is { Kind: not ("json" or "output") } && !name.Kind.StartsWith("list:", StringComparison.Ordinal))
                Assert.Equal(name.Name, columns[0]);
            Assert.InRange(view.Descendants("TableColumnItem").Count(), 1, ZabbixTypesEmitter.MaxColumns);
        }

        Assert.Empty(missing);
    }

    [Fact]
    public void No_generated_view_shows_machine_data()
    {
        // An id, a list of ids, a uuid, a hash, a secret or raw JSON (ZabbixTypesEmitter.IsMachineData) is in no table, list
        // or wide view, as a property or inside a script block; the record keeps it for Select-Object and Format-List *.
        ApiDescription description = ApiDescription.Read(File.ReadAllText(SchemaPath));
        XDocument format = XDocument.Load(GeneratedFormatPath);
        ILookup<string, XElement> views = format.Descendants("View").ToLookup(v => v.Element("ViewSelectedBy")!.Element("TypeName")!.Value, StringComparer.Ordinal);

        var violations = new List<string>();
        foreach (TypeDescription type in description.Types.Where(t => t.Role is "read" or "nested-read"))
        {
            Dictionary<string, FieldDescription> fields = type.Fields.GroupBy(f => f.Name).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            foreach (XElement view in views[FullName(type.Name)])
            {
                IEnumerable<string> shown = view.Descendants("PropertyName").Select(p => p.Value)
                    .Concat(view.Descendants("ScriptBlock").SelectMany(s => Regex.Matches(s.Value, @"\$_\.(\w+)").Select(m => m.Groups[1].Value)));
                foreach (string member in shown.Distinct())
                {
                    if (fields.TryGetValue(member, out FieldDescription? field) && ZabbixTypesEmitter.IsMachineData(field))
                        violations.Add($"{view.Element("Name")!.Value}: {member} ({field.Wire}, {field.Kind})");
                }
            }
        }

        Assert.True(violations.Count == 0, string.Join('\n', violations));
    }

    [Fact]
    public void A_singleton_document_is_a_list_and_a_record_with_no_name_still_tells_its_rows_apart()
    {
        XDocument format = XDocument.Load(GeneratedFormatPath);
        string[] Views(string type) => [.. format.Descendants("View").Where(v => v.Element("ViewSelectedBy")!.Element("TypeName")!.Value == "Community.Zabbix." + type).Select(v => v.Element("Name")!.Value)];
        string[] Columns(string type) => [.. format.Descendants("View").Single(v => v.Element("Name")!.Value == type + ".Table")
            .Descendants("TableColumnItem").Select(c => c.Element("PropertyName")?.Value ?? "(" + c.Element("ScriptBlock")!.Value + ")")];

        Assert.Equal(["ZabbixSettings.List"], Views("ZabbixSettings"));
        Assert.Equal(["ZabbixAuthenticationSettings.List"], Views("ZabbixAuthenticationSettings"));
        Assert.Equal(["ZabbixHousekeepingSettings.List"], Views("ZabbixHousekeepingSettings"));
        Assert.Equal(["IP", "Dns", "Port", "Type", "Availability"], Columns("ZabbixHostInterface").Take(5));
        Assert.True(Columns("ZabbixGraphItem").Length > 1);
    }

    [Fact]
    public void Every_clock_a_read_record_carries_shows_as_a_date_in_every_view_of_it()
    {
        // A clock field the description types "clock" (problem Clock, maintenance ActiveSince/ActiveTill, token
        // CreatedAt/ExpiresAt, a nested record's DeleteTime) is a ScriptBlock in every view, never its clock.ns text, and a
        // record that carries one has a view even where PowerShell would table it by itself.
        ApiDescription description = ApiDescription.Read(File.ReadAllText(SchemaPath));
        XDocument format = XDocument.Load(GeneratedFormatPath);
        ILookup<string, XElement> views = format.Descendants("View").ToLookup(v => v.Element("ViewSelectedBy")!.Element("TypeName")!.Value, StringComparer.Ordinal);

        var violations = new List<string>();
        foreach (TypeDescription type in description.Types.Where(t => t.Role is "read" or "nested-read"))
        {
            string[] clocks = [.. type.Fields.Where(f => f.Kind == "clock").Select(f => f.Name)];
            if (clocks.Length == 0) continue;
            string typeName = FullName(type.Name);
            if (!views[typeName].Any()) violations.Add(typeName + ": no view");
            foreach (XElement view in views[typeName])
            {
                foreach (string raw in view.Descendants("PropertyName").Select(p => p.Value).Intersect(clocks))
                    violations.Add($"{typeName} {view.Element("Name")!.Value}: {raw} shows as its clock.ns text");
            }
        }

        Assert.True(violations.Count == 0, string.Join('\n', violations));
    }

    [Fact]
    public async Task A_problem_s_a_maintenance_s_and_a_token_s_times_print_as_local_dates()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("problem.get", """[{"eventid":"7","name":"CPU","severity":"3","clock":"1793290980","ns":"0","r_clock":"0"}]""");
        server.On("maintenance.get", """[{"maintenanceid":"7","name":"m","active_since":"1793290980","active_till":"1793290980"}]""");
        server.On("token.get", """[{"tokenid":"7","name":"t","created_at":"1793290980","expires_at":"1793290980","lastaccess":"0"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("""
            [DateTimeOffset]::FromUnixTimeSeconds(1793290980).LocalDateTime.ToString()
            Get-ZbxProblem | Out-String -Width 200
            Get-ZbxMaintenance | Format-List | Out-String -Width 200
            Get-ZbxToken | Format-List | Out-String -Width 200
            (Get-ZbxProblem).Clock | Out-String -Width 200
            """);

        Assert.Empty(run.Errors);
        string local = run.Output[0].ToString()!;
        foreach (string text in run.Output.Skip(1).Take(3).Select(o => o.ToString()!))
        {
            Assert.Contains(local, text, StringComparison.Ordinal);
            Assert.DoesNotContain("1793290980", text, StringComparison.Ordinal);
        }
        // A clock on its own: a date.
        Assert.Contains(local, run.Output[4].ToString()!, StringComparison.Ordinal);
    }

    [Fact]
    public void Import_Module_loads_the_format_data()
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("(Get-FormatData -TypeName 'Community.Zabbix.ZabbixHost').FormatViewDefinition.Name");

        Assert.Empty(run.Errors);
        Assert.Equal(["ZabbixHost.Table", "ZabbixHost.List", "ZabbixHost.Wide"], run.Output.Select(o => o.BaseObject.ToString()));
    }

    [Fact]
    public async Task A_host_prints_as_a_table_of_its_summary_columns()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", """[{"hostid":"10084","host":"web-01","name":"Web One","status":"0","ipmi_authtype":"-1","description":"Storefront"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHost -Id 10084 | Out-String -Width 200");

        Assert.Empty(run.Errors);
        string[] lines = [.. Assert.Single(run.Output).ToString()!.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
        Assert.Matches(@"^HostName\s+VisibleName\s+Status\s+ActiveAvailability\s+MaintenanceStatus\s+Description$", lines[0]);
        Assert.Matches(@"^web-01\s+Web One\s+Enabled\s+.*Storefront$", lines[2]);
        Assert.DoesNotContain(lines, line => line.Contains("10084", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.Contains("IpmiAuthenticationType", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_item_table_shows_its_key_and_last_value_but_no_id_and_history_shows_no_log_only_column()
    {
        // An item reads as its name, key and last value; its id and its host's stay on the record. A numeric value's
        // history shows no empty log-only Severity and Source columns.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("item.get", """[{"itemid":"23","hostid":"10084","name":"CPU","key_":"system.cpu.load","status":"0","lastvalue":"0.42"}]""");
        server.On("history.get", """[{"itemid":"23","clock":"1790000000","ns":"5","value":"0.42"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run item = shell.Invoke("Get-ZbxItem -Id 23 | Out-String -Width 200");
        Run history = shell.Invoke("Get-ZbxHistory -Item 23 | Out-String -Width 200");

        Assert.Empty(item.Errors);
        Assert.Matches(@"^Name\s+Hosts\s+Key\s+LastValue\s+LastClock\s+Status$", Assert.Single(item.Output).ToString()!.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)[0]);
        string header = Assert.Single(history.Output).ToString()!.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)[0];
        Assert.DoesNotContain("Severity", header, StringComparison.Ordinal);
        Assert.DoesNotContain("Source", header, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_records_Unix_time_is_also_a_date_to_compare()
    {
        // Get-ZbxHistory | Where-Object Time -gt (Get-Date).AddHours(-1): Clock is the wire's number, Time the date.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("history.get", """[{"itemid":"23","clock":"1790000000","ns":"500","value":"1"}]""");
        server.On("item.get", """[{"itemid":"23","hostid":"10084","lastclock":"0"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("$h = Get-ZbxHistory -Item 23; $h.Time.ToUniversalTime().ToString('o'); ($h | Where-Object Time -gt ([datetime]'2026-01-01')).Count; $null -eq (Get-ZbxItem -Id 23).LastTime");

        Assert.Empty(run.Errors);
        Assert.Equal(["2026-09-21T14:13:20.0000005Z", "1", "True"], run.Output.Select(o => o.ToString()));
    }

    [Fact]
    public async Task Format_List_shows_the_summary_first_and_every_field_a_person_reads_but_no_id_and_not_the_AdditionalFields_bag()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", """[{"hostid":"10084","host":"web-01","name":"Web One","status":"0","unmodelled":"x","interfaces":[{"interfaceid":"5","ip":"192.0.2.10","dns":"","port":"10050"}]}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHost -Id 10084 | Format-List | Out-String -Width 200");

        Assert.Empty(run.Errors);
        string[] names = [.. Assert.Single(run.Output).ToString()!.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split(':')[0].Trim())];
        Assert.Equal(["HostName", "VisibleName", "Status"], names.Take(3));
        Assert.Contains("IpmiAuthenticationType", names);
        Assert.Contains("HostGroups", names);
        Assert.DoesNotContain("HostId", names);
        Assert.DoesNotContain("Uuid", names);
        Assert.DoesNotContain("AdditionalFields", names);
        // A nested record with no name reads as what its table shows, not its id.
        string text = Assert.Single(run.Output).ToString()!;
        Assert.Contains("{192.0.2.10 10050}", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Format_Wide_shows_the_name()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("hostgroup.get", """[{"groupid":"2","name":"Linux servers"},{"groupid":"4","name":"Zabbix servers"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHostGroup | Format-Wide | Out-String -Width 200");

        Assert.Empty(run.Errors);
        string text = Assert.Single(run.Output).ToString()!;
        Assert.Contains("Linux servers", text, StringComparison.Ordinal);
        Assert.Contains("Zabbix servers", text, StringComparison.Ordinal);
        Assert.DoesNotContain("GroupId", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_output_type_has_a_view_and_so_has_every_record_in_one_that_holds_an_id_or_a_secret()
    {
        // Every type a command declares it writes has a view of its own (an abstract one, each concrete type), so none falls
        // back to PowerShell's table or list of every property. A type reached through their properties needs one where
        // that fallback would show an id, a hash or a secret beside what a person reads; a record of ids alone has nothing
        // for a person, and shows its ids when asked for it.
        using Shell shell = Shell.Open();

        Run run = shell.Invoke(EveryOutputType + $"$machine = '{MachineNames}'; $human = '{string.Join("', '", HumanNamesLikeIds)}'\n" + """
            foreach ($t in $reached) {
                if ($t.IsAbstract -or (Get-FormatData -TypeName $t.FullName)) { continue }
                $names = @($t.GetProperties([Reflection.BindingFlags]'Public,Instance') | Where-Object { $_.GetIndexParameters().Count -eq 0 } | ForEach-Object Name)
                $ids = @($names | Where-Object { $_ -cmatch $machine -and $_ -notin $human })
                if ($direct.Contains($t)) { "$($t.FullName): written by a command" }
                elseif ($ids.Count -gt 0 -and $ids.Count -lt $names.Count) { "$($t.FullName): shows $($ids -join ', ')" }
            }
            """);

        Assert.Empty(run.Errors);
        Assert.True(run.Output.Count == 0, string.Join('\n', run.Output));
    }

    [Fact]
    public void Every_hand_written_view_column_names_a_member_its_type_has()
    {
        // A column naming a member the type lacks prints empty, with no error: the value table's Host, renamed HostName.
        string folder = AppContext.BaseDirectory;
        string[] files = ["Zabbix.PowerShell.format.ps1xml", "Community.Zabbix.Agent.format.ps1xml", "Community.Zabbix.Proxy.format.ps1xml"];
        ILookup<string, string> typed = XDocument.Load(Path.Combine(folder, "Community.Zabbix.types.ps1xml")).Descendants("Type")
            .SelectMany(type => type.Element("Members")?.Elements().Select(member => (Type: type.Element("Name")!.Value, Member: member.Element("Name")?.Value ?? string.Empty)) ?? [])
            .ToLookup(entry => entry.Type, entry => entry.Member);
        Type[] types = [.. Directory.EnumerateFiles(folder, "Community.Zabbix*.dll").SelectMany(ExportedTypes)];
        // The note properties a command adds to the records it writes: a proxy's name beside its id (Get-ZbxServerStatus,
        // Get-ZbxQueue), a queued item's host and item names (Get-ZbxQueue -Details).
        HashSet<string> noted = ["ZabbixProxyLoad Proxy", "ZabbixQueueDelays Proxy", "ZabbixQueuedItem Host", "ZabbixQueuedItem Item"];
        var missing = new List<string>();
        foreach (string file in files)
        {
            foreach (XElement view in XDocument.Load(Path.Combine(folder, file)).Descendants("View"))
            {
                string typeName = view.Element("ViewSelectedBy")?.Element("TypeName")?.Value ?? string.Empty;
                if (Array.Find(types, type => type.FullName == typeName) is not { } type) continue;
                foreach (string member in view.Descendants("PropertyName").Select(p => p.Value).Distinct())
                {
                    if (type.GetProperty(member) is null && !typed[typeName].Contains(member) && !noted.Contains(type.Name + " " + member))
                        missing.Add($"{file} {view.Element("Name")!.Value}: {member}");
                }
            }
        }

        Assert.True(missing.Count == 0, string.Join('\n', missing));

        static IEnumerable<Type> ExportedTypes(string path)
        {
            try
            {
                return System.Reflection.Assembly.Load(System.Reflection.AssemblyName.GetAssemblyName(path)).GetExportedTypes();
            }
            catch (Exception failure) when (failure is BadImageFormatException or FileLoadException or FileNotFoundException or System.Reflection.ReflectionTypeLoadException)
            {
                return [];                                                                  // not a library the views name
            }
        }
    }

    [Fact]
    public void No_hand_written_view_shows_an_id_a_hash_or_a_secret()
    {
        // The modules' own views, as the generated ones: the one number is a watch job's Id, PowerShell's handle for
        // Receive-Job, as Get-Job shows it; the by-proxy queue view reads ProxyId only to name proxy 0 the server; and a
        // log value's EventId is the Windows event's (4625), which a person looks up.
        string[] files =
        [
            Path.Combine(AppContext.BaseDirectory, "Zabbix.PowerShell.format.ps1xml"),
            Path.Combine(AppContext.BaseDirectory, "Community.Zabbix.Agent.format.ps1xml"),
            Path.Combine(AppContext.BaseDirectory, "Community.Zabbix.Proxy.format.ps1xml"),
        ];
        HashSet<string> allowed = ["ZabbixWatchJob.Table Id", "ZabbixQueueDelays.ByProxy.Table ProxyId", "ZabbixLogDetails.List EventId", .. HumanNamesLikeIds.Select(n => "* " + n)];
        var violations = new List<string>();
        foreach (string file in files)
        {
            foreach (XElement view in XDocument.Load(file).Descendants("View"))
            {
                string name = view.Element("Name")!.Value;
                IEnumerable<string> shown = view.Descendants("PropertyName").Select(p => p.Value)
                    .Concat(view.Descendants("ScriptBlock").SelectMany(s => Regex.Matches(s.Value, @"\$_\.(\w+)").Select(m => m.Groups[1].Value)));
                foreach (string member in shown.Distinct())
                {
                    if (Regex.IsMatch(member, MachineNames) && !allowed.Contains(name + " " + member) && !allowed.Contains("* " + member))
                        violations.Add($"{Path.GetFileName(file)} {name}: {member}");
                }
            }
        }

        Assert.True(violations.Count == 0, string.Join('\n', violations));
    }

    [Fact]
    public void Every_hand_written_view_reads_properties_its_type_has()
    {
        // A column whose PropertyName the object lacks prints empty, with no error. The note properties a command adds to
        // a .NET type it writes are listed: a queued item's host and item names, and the name of a proxy in a load.
        string[] files =
        [
            Path.Combine(AppContext.BaseDirectory, "Zabbix.PowerShell.format.ps1xml"),
            Path.Combine(AppContext.BaseDirectory, "Community.Zabbix.Agent.format.ps1xml"),
            Path.Combine(AppContext.BaseDirectory, "Community.Zabbix.Proxy.format.ps1xml"),
        ];
        HashSet<string> notes = ["Community.Zabbix.ZabbixQueuedItem Host", "Community.Zabbix.ZabbixQueuedItem Item", "Community.Zabbix.ZabbixProxyLoad Proxy"];
        var read = new List<string>();
        foreach (string file in files)
        {
            foreach (XElement view in XDocument.Load(file).Descendants("View"))
            {
                foreach (string type in view.Element("ViewSelectedBy")!.Elements("TypeName").Select(t => t.Value))
                {
                    foreach (string member in view.Descendants("PropertyName").Select(p => p.Value).Distinct())
                    {
                        if (!notes.Contains(type + " " + member) && !notes.Contains(view.Element("Name")!.Value + " " + member))
                            read.Add(type + " " + member);
                    }
                }
            }
        }

        using Shell shell = Shell.Open();
        Run run = shell.Invoke("$read = @('" + string.Join("', '", read) + "')\n" + """
            foreach ($entry in $read) {
                $type, $member = $entry -split ' '
                $t = ($type -replace '#.*$') -as [type]
                if (-not $t) { continue }    # a type name a command gives an object of note properties, such as Get-ZbxServerInfo's
                if (-not ($t.GetProperties([Reflection.BindingFlags]'Public,Instance,FlattenHierarchy') | Where-Object Name -EQ $member)) { "$($entry): no such property" }
            }
            """);

        Assert.Empty(run.Errors);
        Assert.True(run.Output.Count == 0, string.Join('\n', run.Output));
    }

    // A member name that reads as machine data: an id, a list of ids, a uuid, a hash, a token, a secret, a password, a key.
    private const string MachineNames = "(Id|Ids|Uuid|Hash|Token|Secret|Password|Psk)$";

    // Names that end like an id and are for a person (ZabbixTypesEmitter.IsMachineData keeps them in views too): a
    // calculated formula's label (A, B), a Windows event's id (4625), the SAML entity ids and an OAuth client id a person
    // configures, and whether a SAML name id is encrypted.
    private static readonly string[] HumanNamesLikeIds = ["FormulaId", "LogEventId", "IdpEntityId", "SPEntityId", "ClientId", "EncryptNameId"];

    // $direct: the types the three modules' commands declare they write; $reached: those and every type in the modules'
    // assemblies their public properties hold, through lists, an abstract type's concrete ones included. A connection's
    // client and a command's request types are plumbing, not output.
    private const string EveryOutputType = """
        $direct = [Collections.Generic.HashSet[type]]::new()
        $reached = [Collections.Generic.HashSet[type]]::new()
        $all = @([AppDomain]::CurrentDomain.GetAssemblies() | Where-Object { $_.GetName().Name -like 'Community.Zabbix*' } | ForEach-Object { $_.GetExportedTypes() })
        function Ours([type]$t) { $t -and -not ($t.IsPrimitive -or $t.IsEnum -or $t.IsValueType -or $t.IsInterface -or $t.Namespace -notlike 'Community.Zabbix*' -or $t.Namespace -like '*.Requests' -or $t.Name -like 'Zabbix*Client') }
        $queue = [Collections.Generic.Queue[type]]::new()
        Get-Command -Module Community.Zabbix, Community.Zabbix.Agent, Community.Zabbix.Proxy | ForEach-Object OutputType | ForEach-Object Type |
            Where-Object { Ours $_ } | ForEach-Object { [void]$direct.Add($_); $queue.Enqueue($_) }
        foreach ($t in @($direct)) { if ($t.IsAbstract) { $all | Where-Object { $_.IsSubclassOf($t) -and -not $_.IsAbstract } | ForEach-Object { [void]$direct.Add($_); $queue.Enqueue($_) } } }
        while ($queue.Count) {
            $t = $queue.Dequeue()
            if (-not $reached.Add($t)) { continue }
            foreach ($p in $t.GetProperties([Reflection.BindingFlags]'Public,Instance')) {
                $types = @($p.PropertyType) + @($p.PropertyType.GetGenericArguments()) + @($p.PropertyType.GetElementType())
                foreach ($e in $types) { if (Ours $e) { $queue.Enqueue($e) } }
            }
        }

        """;
}
