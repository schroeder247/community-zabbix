// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix;
using Microsoft.Extensions.Options;
using WindowsHostDiscovery;

// Keeps Zabbix's hosts in step with Active Directory's computers. Installed as a Windows service it
// runs unattended; started in a console it does the same and logs there. `dotnet run` starts it in
// the Development environment, where the computers come from computers.json and the server is the
// lab's, so it runs without a domain and on any system. args: --set-token, which reads an API token
// and keeps it for the service | --cleanup, which deletes the hosts it made.
if (args is ["--set-token"])
{
    if (!OperatingSystem.IsWindows())
    {
        await Console.Error.WriteLineAsync(
            "--set-token keeps the token with Windows' data protection. Here, set Zabbix__Client__ApiToken.");
        return 2;
    }

    return ApiTokenFile.Write(await Console.In.ReadLineAsync());
}

bool cleanup = args is ["--cleanup"];
HostApplicationBuilder builder = Host.CreateApplicationBuilder(cleanup ? [] : args);
if (OperatingSystem.IsWindows()
    && string.IsNullOrEmpty(builder.Configuration["Zabbix:Client:ApiToken"])
    && ApiTokenFile.Read() is { } token)
{
    builder.Configuration["Zabbix:Client:ApiToken"] = token;
}
if (string.IsNullOrEmpty(builder.Configuration["Zabbix:Client:ApiToken"]))
{
    await Console.Error.WriteLineAsync("""
        There is no API token. For the service, run this program with --set-token. For one run, set it in the environment:

          export Zabbix__Client__ApiToken="$ZABBIX_API_TOKEN"        (bash, zsh)
          $env:Zabbix__Client__ApiToken = $env:ZABBIX_API_TOKEN      (PowerShell)
        """);
    return 2;
}

// only when Windows started it as one
builder.Services.AddWindowsService(o => o.ServiceName = "WindowsHostDiscovery");
builder.AddZabbixClient(); // Zabbix:Client
builder.Services.AddOptions<DiscoveryOptions>().BindConfiguration("Discovery").ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<DiscoveryOptions>, DiscoveryOptionsValidator>();
builder.Services.AddSingleton<IComputerDirectory>(services =>
{
    string? file = services.GetRequiredService<IOptions<DiscoveryOptions>>().Value.ComputersFile;
    return string.IsNullOrEmpty(file)
        ? ActivatorUtilities.CreateInstance<ActiveDirectory>(services)
        : new ComputersFile(Path.Combine(builder.Environment.ContentRootPath, file));
});
builder.Services.AddSingleton<HostSync>();
if (!cleanup)
    builder.Services.AddHostedService<DiscoveryService>();

using IHost host = builder.Build();
if (cleanup)
{
    await host.Services.GetRequiredService<HostSync>().DeleteAllAsync(CancellationToken.None);
    return 0;
}

await host.RunAsync();
return 0;
