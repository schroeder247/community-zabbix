// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using BlazorConsole.Components;
using BlazorConsole.Management;

// A console for the SDK's own agents and proxies, which run in this process: set them up, start and
// stop them, change them while they run, and see what each reads, holds and has delivered. `dotnet
// run` starts the application in the Development environment (Properties/launchSettings.json),
// where appsettings.Development.json has an agent and a proxy for the lab's server.
//
// The page has no sign-in, so it listens on this machine alone (Urls in appsettings.json), and
// AllowedHosts refuses a request that names another host.
WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<SettingsFile>();
builder.Services.AddSingleton<ComponentFactory>();
builder.Services.AddSingleton<ComponentManager>();
builder.Services.AddHostedService(services => services.GetRequiredService<ComponentManager>());
builder.Services.AddRazorComponents().AddInteractiveServerComponents();

WebApplication app = builder.Build();
app.UseAntiforgery();
app.MapStaticAssets();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

await app.RunAsync();
