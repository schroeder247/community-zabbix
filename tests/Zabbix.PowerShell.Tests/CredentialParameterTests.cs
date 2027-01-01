// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Reflection;
using System.Text.Json;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// A user name and a password a request carries as two fields are also one credential (Learn, "Advisory Development
/// Guidelines", AD03: a <c>PSCredential</c> parameter with <c>[Credential]</c>): <c>-Credential</c>,
/// <c>-IpmiCredential</c>, <c>-BindCredential</c> and <c>-HttpCredential</c> set both fields, and the pair stays for a
/// change of one of the two. Given with either half of its pair, a credential is refused before anything is sent.
/// </summary>
public sealed class CredentialParameterTests
{
    private const string Credential = "([pscredential]::new('svc', (ConvertTo-SecureString 's3cret' -AsPlainText -Force)))";

    [Fact]
    public void Every_change_command_with_a_user_name_and_a_password_takes_them_as_one_credential()
    {
        // The overlay's cmdlets.objects.<object>.credentials, as the commands carry them, and the web scenario's by hand.
        string[] expected =
        [
            "New-ZbxConnector -Credential", "New-ZbxDiscoveryRule -Credential", "New-ZbxDiscoveryRulePrototype -Credential",
            "New-ZbxHost -IpmiCredential", "New-ZbxHttpTest -HttpCredential", "New-ZbxItem -Credential", "New-ZbxItemPrototype -Credential",
            "New-ZbxMediaType -Credential", "New-ZbxScript -Credential", "New-ZbxUserDirectory -BindCredential",
            "Set-ZbxConnector -Credential", "Set-ZbxDiscoveryRule -Credential", "Set-ZbxDiscoveryRulePrototype -Credential",
            "Set-ZbxHost -IpmiCredential", "Set-ZbxHttpTest -HttpCredential", "Set-ZbxItem -Credential", "Set-ZbxItemPrototype -Credential",
            "Set-ZbxMediaType -Credential", "Set-ZbxScript -Credential", "Set-ZbxSetting -ApmDatabaseCredential", "Set-ZbxUserDirectory -BindCredential",
        ];
        var found = new List<string>();
        foreach (Type type in ModuleUnderTest.AllCmdlets)
        {
            CmdletAttribute cmdlet = type.GetCustomAttribute<CmdletAttribute>()!;
            foreach (PropertyInfo property in type.GetProperties().Where(property => property.PropertyType == typeof(PSCredential)))
            {
                ParameterAttribute[] uses = [.. property.GetCustomAttributes<ParameterAttribute>(true)];
                if (uses.Length == 0) continue;
                // Every credential prompts for what is missing and takes Get-Credential's object, and none is read off a
                // piped record: a secret is never bound by property name.
                Assert.True(property.GetCustomAttribute<CredentialAttribute>() is not null, $"{cmdlet.VerbName}-{cmdlet.NounName} -{property.Name} has no [Credential]");
                Assert.DoesNotContain(uses, use => use.ValueFromPipeline || use.ValueFromPipelineByPropertyName);
                if (cmdlet.VerbName is VerbsCommon.New or VerbsCommon.Set) found.Add($"{cmdlet.VerbName}-{cmdlet.NounName} -{property.Name}");
            }
        }

        Assert.Equal(expected, found.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_credential_sends_its_user_name_and_password_as_the_pairs_fields()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("item.create", """{"itemids":["5"]}""").On("item.get", """[{"itemid":"5","name":"n"}]""");
        server.On("host.update", """{"hostids":["10084"]}""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run created = shell.Invoke($"New-ZbxItem -HostId 10084 -Name n -Key 'ssh.run[uptime]' -Type Ssh -ValueType Text -Credential {Credential} -Confirm:$false");
        Run changed = shell.Invoke($"Set-ZbxHost -Id 10084 -IpmiCredential {Credential} -Confirm:$false");

        Assert.Empty(created.Errors);
        Assert.Empty(changed.Errors);
        JsonElement item = Assert.Single(server.ParamsOf("item.create"));
        Assert.Equal("svc", item.GetProperty("username").GetString());
        Assert.Equal("s3cret", item.GetProperty("password").GetString());
        JsonElement host = Assert.Single(Assert.Single(server.ParamsOf("host.update")).EnumerateArray());
        Assert.Equal("svc", host.GetProperty("ipmi_username").GetString());
        Assert.Equal("s3cret", host.GetProperty("ipmi_password").GetString());
    }

    [Theory]
    [InlineData("New-ZbxMediaType -Name m -Type Email -UserName other", "mediatype.create")]
    [InlineData("Set-ZbxUserDirectory -Id 3 -BindPassword (ConvertTo-SecureString 'other' -AsPlainText -Force)", "userdirectory.update")]
    [InlineData("New-ZbxHttpTest -Name t -Host 10084 -Step @{ name = 'Home'; url = 'http://localhost/' } -HttpUser other", "httptest.create")]
    public async Task A_credential_beside_either_half_of_its_pair_is_refused_and_nothing_is_sent(string command, string method)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.OnAny((name, _) => name.EndsWith(".get", StringComparison.Ordinal) ? "[]" : "{}");
        using Shell shell = Shell.Open();
        shell.Connect(server);
        string credential = command.StartsWith("Set-ZbxUserDirectory", StringComparison.Ordinal) ? "-BindCredential" : command.StartsWith("New-ZbxHttpTest", StringComparison.Ordinal) ? "-HttpCredential" : "-Credential";

        Run run = shell.Invoke($"{command} {credential} {Credential} -Confirm:$false");

        ErrorRecord error = Assert.Single(run.Errors);
        Assert.StartsWith("ZabbixCredentialConflict,", error.FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Contains(credential, error.Exception.Message, StringComparison.Ordinal);
        Assert.Empty(server.ParamsOf(method));
    }
}
