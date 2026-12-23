// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
extern alias ZabbixGenerator;

using ZabbixGenerator::Community.Zabbix.Generator;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// The generated <c>Community.Zabbix.types.ps1xml</c> (same status as <c>Community.Zabbix.psd1</c>/MAML help): every
/// <c>role: request/nested-request/get</c> type gets a <c>&lt;TypeConverter&gt;</c> entry (<see cref="ZabbixRecordConverter"/>),
/// every <c>role: read</c> type gets a <c>&lt;TypeAdapter&gt;</c> entry (<see cref="ZabbixAdditionalFieldsAdapter"/>)
/// — coverage checked by regenerating the file from the SAME description (<see cref="ZabbixTypesEmitter.Generate"/>,
/// the pure function the build-time writer calls) and diffing against the copy this project's own build
/// output carries beside <c>Community.Zabbix.psd1</c>, plus a live check that a fresh <c>Import-Module</c> actually loaded it
/// (<c>Get-TypeData</c>).
/// </summary>
public sealed class ZabbixTypesPs1XmlTests
{
    private static readonly string SchemaPath = Path.Combine(AppContext.BaseDirectory, "schema", "zabbix-api.json");
    private static readonly string GeneratedTypesPath = Path.Combine(AppContext.BaseDirectory, "Community.Zabbix.types.ps1xml");

    [Fact]
    public void The_built_types_ps1xml_matches_a_fresh_regeneration_from_the_current_schema()
    {
        ApiDescription description = ApiDescription.Read(File.ReadAllText(SchemaPath));
        string expected = ZabbixTypesEmitter.Generate(description);
        string actual = File.ReadAllText(GeneratedTypesPath).Replace("\r\n", "\n", StringComparison.Ordinal);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Every_request_parameters_or_nested_record_type_has_a_TypeConverter_entry()
    {
        ApiDescription description = ApiDescription.Read(File.ReadAllText(SchemaPath));
        string[] expectedNames = [.. description.Types
            .Where(t => t.Role is "request" or "nested-request" or "get")
            .Select(t => ZabbixFormatPs1XmlTests.FullName(t.Name))
            .Distinct()
            .Order(StringComparer.Ordinal)];
        Assert.NotEmpty(expectedNames);

        string text = File.ReadAllText(GeneratedTypesPath);
        foreach (string name in expectedNames)
            Assert.Contains($"<Name>{name}</Name>\n    <TypeConverter>", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_read_type_has_a_TypeAdapter_entry()
    {
        ApiDescription description = ApiDescription.Read(File.ReadAllText(SchemaPath));
        string[] expectedNames = [.. description.Types
            .Where(t => t.Role == "read" && t.ExtensionData)
            .Select(t => ZabbixFormatPs1XmlTests.FullName(t.Name))
            .Distinct()
            .Order(StringComparer.Ordinal)];
        Assert.NotEmpty(expectedNames);

        string text = File.ReadAllText(GeneratedTypesPath);
        foreach (string name in expectedNames)
            Assert.Contains($"<Name>{name}</Name>\n    <TypeAdapter>", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_read_records_key_property_set_names_a_property_of_the_record()
    {
        // about_Types.ps1xml, PSStandardMembers: Sort-Object, Group-Object and Compare-Object with no property use the
        // type's DefaultKeyPropertySet; without one a bare Sort-Object compares the records' text.
        ApiDescription description = ApiDescription.Read(File.ReadAllText(SchemaPath));
        var types = System.Xml.Linq.XDocument.Load(GeneratedTypesPath).Root!.Elements("Type").ToArray();
        Dictionary<string, string[]> keys = types
            .Select(type => (Name: (string)type.Element("Name")!, Key: type.Element("Members")?.Elements("MemberSet")
                .Where(set => (string?)set.Element("Name") == "PSStandardMembers")
                .SelectMany(set => set.Element("Members")!.Elements("PropertySet"))
                .FirstOrDefault(set => (string?)set.Element("Name") == "DefaultKeyPropertySet")))
            .Where(type => type.Key is not null)
            .ToDictionary(type => type.Name, type => type.Key!.Element("ReferencedProperties")!.Elements("Name").Select(name => name.Value).ToArray());
        string[] reads = [.. description.Types
            .Where(t => t.Role == "read" && t.Fields.Any(f => f.Kind == "id"))
            .Select(t => ZabbixFormatPs1XmlTests.FullName(t.Name))
            .Distinct()];

        string[] offenders = [.. keys
            .Where(key => key.Value.Length != 1 || typeof(ZabbixHost).Assembly.GetType(key.Key)?.GetProperty(key.Value[0]) is null)
            .Select(key => key.Key + ": " + string.Join(", ", key.Value))
            .Concat(reads.Where(read => !keys.ContainsKey(read)).Select(read => read + ": no key"))];

        Assert.Empty(offenders);
        Assert.Equal(["HostName"], keys["Community.Zabbix.ZabbixHost"]);
        Assert.Equal(["Name"], keys["Community.Zabbix.ZabbixItem"]);
    }

    [Fact]
    public async Task A_bare_Sort_Object_orders_hosts_by_their_name()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", FakeZabbix.Hosts(("1", "web-03"), ("3", "web-01"), ("2", "web-02")));
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Get-ZbxHost | Sort-Object | ForEach-Object HostId");

        Assert.Empty(run.Errors);
        Assert.Equal(["3", "2", "1"], run.Output.Select(o => o.ToString()));
    }

    [Fact]
    public void Import_Module_loads_Zabbix_types_ps1xml_Get_TypeData_shows_the_converter_and_the_adapter()
    {
        using Shell shell = Shell.Open();

        Run converter = shell.Invoke("(Get-TypeData -TypeName 'Community.Zabbix.Requests.ZabbixHostCreateRequest').TypeConverter.FullName");
        Run adapter = shell.Invoke("(Get-TypeData -TypeName 'Community.Zabbix.ZabbixHost').TypeAdapter.FullName");

        Assert.Empty(converter.Errors);
        Assert.Equal("Community.Zabbix.PowerShell.ZabbixRecordConverter", Assert.Single(converter.Output).BaseObject);
        Assert.Empty(adapter.Errors);
        Assert.Equal("Community.Zabbix.PowerShell.ZabbixAdditionalFieldsAdapter", Assert.Single(adapter.Output).BaseObject);
    }

    [Fact]
    public async Task A_read_records_tags_answer_to_Name_and_a_host_to_DisplayName()
    {
        // Scripts read $h.Tags[0].Name and $h.DisplayName; the records say Tag and VisibleName.
        // ETS aliases, not model changes.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", """[{"hostid":"10084","host":"web-01","name":"Web One","tags":[{"tag":"env","value":"prod"}]}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("$h = Get-ZbxHost -Id 10084; $h.Tags[0].Name; $h.DisplayName");

        Assert.Empty(run.Errors);
        Assert.Equal("env", run.Output[0].BaseObject);
        Assert.Equal("Web One", run.Output[1].BaseObject);
    }

    [Theory]
    [InlineData("New-ZbxHost -Name web-09 -Group 2 -Confirm:$false", "host", """{"hostids":["10600"]}""", """[{"hostid":"10600","host":"web-09","name":"Web Nine"}]""", "web-09")]
    [InlineData("New-ZbxTemplate -Name 'Cache checks' -Group 2 -Confirm:$false", "template", """{"templateids":["10700"]}""", """[{"templateid":"10700","host":"Cache checks","name":"Cache checks (shown)"}]""", "Cache checks")]
    [InlineData("New-ZbxUser -UserName ops -Password (ConvertTo-SecureString 'x' -AsPlainText -Force) -UserGroup 7 -Role 1 -Confirm:$false", "user", """{"userids":["9"]}""", """[{"userid":"9","username":"ops","name":"Olga"}]""", "ops")]
    public async Task What_a_New_command_writes_answers_to_Name_with_the_name_the_command_took(string command, string stem, string created, string read, string name)
    {
        // -Name is the name every command selects by; a host's is its HostName and a user's its UserName, and the records
        // had no Name member at all, so (New-ZbxHost -Name web-09).Name was empty and Select-Object Name a blank column.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On(stem + ".create", created);
        server.On(stem + ".get", read);
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("$made = " + command + "; $made.Name; ($made | Select-Object Name).Name; ($made | Get-Member Name).MemberType");

        Assert.Empty(run.Errors);
        Assert.Equal([name, name, "AliasProperty"], run.Output.Select(o => o.ToString()));
    }

    [Fact]
    public void Every_record_a_command_selects_by_Name_has_a_Name_member()
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("""
            Get-Command -Module Community.Zabbix -Verb Get | Where-Object { $_.Parameters.ContainsKey('Name') } | ForEach-Object {
                foreach ($type in $_.OutputType.Type) {
                    $members = @($type.GetProperties().Name) + @((Get-TypeData -TypeName $type.FullName).Members.Keys)
                    # A session's log line is selected by the session's name, which its Session note holds.
                    if ($members -notcontains 'Name' -and $type.Name -ne 'ZabbixSessionLogEntry') { $_.Name + ': ' + $type.Name }
                }
            }
            """);

        Assert.Empty(run.Errors);
        Assert.Empty(run.Output.Select(o => o.ToString()));
    }

    [Fact]
    public async Task A_user_macro_answers_to_Name_with_its_bare_name()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("usermacro.get", """[{"hostmacroid":"6","hostid":"10084","macro":"{$NP8MAC}","value":"v"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("(Get-ZbxUserMacro -Id 6).Name");

        Assert.Empty(run.Errors);
        Assert.Equal("NP8MAC", Assert.Single(run.Output).BaseObject);
    }

    [Fact]
    public async Task A_template_record_has_no_HostId_so_its_TemplateId_is_what_binds()
    {
        // template.get answers templateid and takes hostid out of every template (CTemplate.php 8.0:252), so the record
        // carries no HostId that could bind a null ahead of New-ZbxItem -HostId's TemplateId alias.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("template.get", """[{"templateid":"10001","host":"next-t","name":"next-t"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("$t = Get-ZbxTemplate -Id 10001; $t.PSObject.Properties.Name -contains 'HostId'; $t.TemplateId");

        Assert.Empty(run.Errors);
        Assert.Equal(false, run.Output[0].BaseObject);
        Assert.Equal("10001", run.Output[1].ToString());
    }
}
