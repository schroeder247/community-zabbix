// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix;
using CopyHosts;

// Copies the hosts of the LabSetup sample: reads them page by page, exports them as one document,
// writes that document without its secrets to a file, imports it under other names, compares the
// two sets in one request, and stores values for a copy. With --cleanup it deletes the copies.
// args: [--cleanup]
const string Group = "SDK samples";
const string Measured = "sample-web-01";

string? endpoint = Environment.GetEnvironmentVariable("ZABBIX_URL");
string? token = Environment.GetEnvironmentVariable("ZABBIX_API_TOKEN");
bool cleanup = args is ["--cleanup"];
if (endpoint is null || token is null || (args.Length > 0 && !cleanup))
{
    await Console.Error.WriteLineAsync("""
        Usage: dotnet run --project samples/CopyHosts [-- --cleanup]

        Set ZABBIX_URL to the frontend's address (http://localhost:8080/ on the lab) and ZABBIX_API_TOKEN to an API token.
        The hosts are the LabSetup sample's. With --cleanup the program deletes the copies it made of them.
        """);
    return 2;
}

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, press) =>
{
    press.Cancel = true;
    stop.Cancel();
};

try
{
    await using var zabbix = new ZabbixClient(endpoint, token);
    var copy = new GroupCopy(zabbix, TimeProvider.System);

    List<ZabbixHost> hosts = await copy.FindAsync(Group, copies: cleanup, stop.Token);
    if (cleanup)
    {
        if (hosts.Count > 0)
            await zabbix.Hosts.DeleteAsync(hosts.Select(host => host.HostId!.Value), stop.Token);
        Console.WriteLine($"deleted:  {hosts.Count} copies");
        return 0;
    }

    if (hosts.Count == 0)
    {
        await Console.Error.WriteLineAsync(
            $"failed: no hosts in the group {Group}. Create them with: dotnet run --project samples/LabSetup");
        return 1;
    }

    ZabbixConfigurationDocument export = await copy.ExportAsync(hosts, stop.Token);
    Console.WriteLine($"exported: {hosts.Count} hosts, with {export.SecretCount} secrets");

    // A document to share or keep in version control goes without its secrets. The import below
    // takes the one that has them.
    string file = Path.Combine(AppContext.BaseDirectory, "hosts.redacted.json");
    await File.WriteAllTextAsync(file, export.Redact().ToString(), stop.Token);
    Console.WriteLine($"written:  {file}");

    await copy.ImportAsync(export, hosts, stop.Token);
    foreach (ItemCount count in await copy.CountItemsAsync(hosts, stop.Token))
    {
        Console.WriteLine(
            $"copied:   {count.Host} ({count.Source} items) to {count.Host}{GroupCopy.Suffix} ({count.Copy} items)");
    }

    if (hosts.Any(host => host.HostName == Measured))
    {
        // Values with clocks of their own, as an import of old measurements has.
        DateTimeOffset now = TimeProvider.System.GetUtcNow();
        ZabbixValue[] values =
        [
            new(Measured + GroupCopy.Suffix, "app.requests", 12, now.AddMinutes(-5)),
            new(Measured + GroupCopy.Suffix, "app.requests", 7, now),
        ];
        Console.WriteLine("storing:  values for the copy, once the server has loaded it");
        List<ZabbixValue> refused = await copy.PushAsync(
            values,
            attempts: 12,
            TimeSpan.FromSeconds(5),
            stop.Token);
        Console.WriteLine(
            $"stored:   {values.Length - refused.Count} of {values.Length} values of app.requests");
        if (refused.Count > 0)
            return 1;
    }

    return 0;
}
catch (OperationCanceledException) when (stop.IsCancellationRequested)
{
    await Console.Error.WriteLineAsync(
        "stopped: run it again to finish, or with --cleanup to delete the copies");
    return 1;
}
catch (Exception failure) when (failure is ZabbixApiException or HttpRequestException)
{
    // The API refused the request, as it does a token it doesn't know, or the frontend can't be
    // reached.
    await Console.Error.WriteLineAsync($"failed: {failure.Message}");
    return 1;
}
