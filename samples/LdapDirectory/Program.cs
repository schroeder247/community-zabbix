// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using Community.Zabbix;
using LdapDirectory;

// A passive agent that answers a directory's named searches, from searches.json: ldap.count[<search>] and
// ldap.discovery[<search>] on Windows, Linux (with OpenLDAP's libldap) and macOS, and ad.replication.failures[<dc>] on a
// Windows member of the domain. A simple bind (userName, and ZABBIX_LDAP_PASSWORD) needs LDAPS or StartTLS; with no
// userName the agent binds as its own account. lockoutTime stays set until an account next signs in, so lockedAccounts
// also counts accounts whose lockout has run out.
LdapSettings settings = LdapSettings.Load(Path.Combine(AppContext.BaseDirectory, "searches.json"));
if (settings.Problem() is { } problem)
{
    await Console.Error.WriteLineAsync($"searches.json: {problem}");
    return 1;
}

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, press) =>
{
    press.Cancel = true;
    stop.Cancel();
};

// The one peer that may poll this agent: the Zabbix server or proxy.
await using ZabbixPassiveAgent agent = ZabbixPassiveAgent.CreateBuilder(Environment.MachineName)
    .AllowPeer(Environment.GetEnvironmentVariable("ZABBIX_SERVER") ?? "127.0.0.1")
    .AddItems(new DirectoryItems(settings, LdapSearcher.For(settings)))
    .Build();

await agent.RunAsync(stop.Token);
return 0;
