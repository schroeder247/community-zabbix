// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix;

// A relay in a worker service: the senders of a site send their values to its trapper, a listener the host runs, and its push
// agent keeps them in its store and sends them on to the server, again while the server is away. The agent is registered by its
// door on the host builder, which reads its row and its connection string from appsettings.json, and the trapper is the row's
// Trapper section. `dotnet run` starts the application in the Development environment (Properties/launchSettings.json),
// where appsettings.Development.json names the lab server and a port the lab leaves free.
HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);

builder.AddZabbixPushAgent("relay")                                                  // Zabbix:PushAgents:relay, then ConnectionStrings:relay
    .WithTrapper(builder.Configuration.GetSection("Zabbix:PushAgents:relay:Trapper"));  // the row's Trapper: its port and allowed peers

builder.Services.AddHealthChecks().AddZabbixPushAgent("relay");

await builder.Build().RunAsync();
