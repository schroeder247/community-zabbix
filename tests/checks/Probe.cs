// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Buffers;
using System.Buffers.Binary;
using System.Management.Automation;
using System.Management.Automation.Runspaces;
using System.Reflection;
using System.Text.Json;
using Community.Zabbix;
using Community.Zabbix.Requests;
using Community.Zabbix.Testing;

// Characterize the reviewed build. These observations are not proposed compatibility guarantees.
static string Outcome(Action action)
{
    try { action(); return "accepted"; }
    catch (TargetInvocationException e) when (e.InnerException != null) { return e.InnerException.GetType().Name; }
    catch (Exception e) { return e.GetType().Name; }
}

Console.WriteLine($"Runtime {Environment.Version}, SMA {PSVersionInfo.PSVersion}, array ceiling {Array.MaxLength}");
foreach (string s in new[] { "", " ", "bad", "host.get" })
{
    Console.WriteLine($"Method '{s}' string={Outcome(() => ZabbixApiMethod.Parse(s))} " +
        $"chars={Outcome(() => ZabbixApiMethod.Parse(s.AsSpan()))} " +
        $"utf8={Outcome(() => ZabbixApiMethod.Parse(System.Text.Encoding.UTF8.GetBytes(s)))}");
}
Console.WriteLine($"Port {Outcome(() => { ZabbixPort p = 65536; })}, " +
    $"duration {Outcome(() => { ZabbixDuration d = TimeSpan.FromTicks(1); })}, " +
    $"interval {Outcome(() => { ZabbixInterval i = TimeSpan.FromSeconds(-1); })}");
var ids = typeof(ZabbixHostId).Assembly.GetExportedTypes()
    .Where(t => t.IsValueType && typeof(IZabbixId).IsAssignableFrom(t)).ToArray();
Console.WriteLine($"IDs {ids.Length}, UTF-8 parsers " +
    ids.Count(t => t.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IUtf8SpanParsable<>))));
foreach (var v in new ZabbixOptional<int>[] { ZabbixOptional<int>.Absent, ZabbixOptional<int>.FromNullable(null), ZabbixOptional<int>.Null, 0, 1024 })
    Console.WriteLine(JsonSerializer.Serialize(new ZabbixHistoryGetParameters { MaxValueSize = v }, ZabbixJson.Options));

ZabbixApiException borrowed;
using (var doc = JsonDocument.Parse("""{"code":-32602}"""))
    borrowed = new(-32602, "test", null, "host.get", doc.RootElement, null);
if (borrowed.Error!.Value.GetProperty("code").GetInt32() != -32602)
    throw new InvalidOperationException("Error did not survive document disposal");
var fake = new FakeZabbixApi().ReplyError(ZabbixApiMethod.HostGet, -32602, "test");
await using (var client = ZabbixClient.CreateBuilder().UseFakeApi(fake).Build())
{
    try { await client.Hosts.ListAsync(); throw new InvalidOperationException("No error"); }
    catch (ZabbixApiException e) { Console.WriteLine($"Transport error {e.Error!.Value.GetProperty("code")}"); }
}

// Supply just the header to exercise the length checks without allocating a multi-GiB buffer.
var header = typeof(ZabbixWireClient).Assembly.GetType("Community.Zabbix.Protocol.ZabbixHeader", true)!;
var read = header.GetMethod("TryRead", BindingFlags.Static | BindingFlags.Public)!;
foreach (long size in new[] { Array.MaxLength, Array.MaxLength + 1L, 16L << 30 })
{
    var data = new byte[21];
    "ZBXD"u8.CopyTo(data);
    data[4] = 5;
    BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(5), size);
    bool complete = false;
    string result = Outcome(() => complete = (bool)read.Invoke(null, [new ReadOnlySequence<byte>(data), null, null, true])!);
    if (complete || result != (size == Array.MaxLength ? "accepted" : nameof(InvalidDataException)))
        throw new InvalidOperationException($"Unexpected header result at {size}: {result}");
    Console.WriteLine($"Header length {size} {result}, complete {complete}");
}

static long Bytes<T>(T value) where T : struct, ISpanFormattable
{
    Span<char> buffer = stackalloc char[64];
    for (int i = 0; i < 1000; i++) value.TryFormat(buffer, out _, default, null);
    long before = GC.GetAllocatedBytesForCurrentThread();
    for (int i = 0; i < 10000; i++)
        if (!value.TryFormat(buffer, out _, default, null)) throw new FormatException();
    return GC.GetAllocatedBytesForCurrentThread() - before;
}
Console.WriteLine($"TryFormat bytes / 10k, int {Bytes(10051)}, port {Bytes<ZabbixPort>(10051)}, " +
    $"duration {Bytes<ZabbixDuration>(TimeSpan.FromHours(1))}, interval {Bytes<ZabbixInterval>(TimeSpan.FromHours(1))}");

BclCases.Run();
Model.Verify(args[1]);

// Use a real engine. Only the caller owns the runspace. Each invocation has its own streams.
var state = InitialSessionState.CreateDefault2();
state.ImportPSModule([Path.GetFullPath(args[0])]);
using var space = RunspaceFactory.CreateRunspace(state);
try { space.Open(); }
catch (Exception e) when (e.GetBaseException() is FileLoadException)
{
    Console.Error.WriteLine($"Import failed: {e.GetBaseException().Message}");
    Environment.ExitCode = 1;
    return;
}
PowerShell Command(string name)
{
    var command = PowerShell.Create();
    command.Runspace = space;
    return command.AddCommand(name);
}

static void Check(PowerShell command)
{
    if (command.HadErrors || command.Streams.Error.Count != 0)
        throw new InvalidOperationException(string.Join(", ", command.Streams.Error.Select(e => e.FullyQualifiedErrorId)));
}

using (var shell = Command("New-ZbxTag"))
using (var output = await shell.AddParameter("Tag", "env").AddParameter("Value", "review").InvokeAsync())
{
    Check(shell);
    if (output.Single().BaseObject is not ZabbixTagRequest tag || tag.Value != "review")
        throw new InvalidOperationException("Unexpected tag");
    Console.WriteLine($"Typed hosted output {tag.GetType().FullName}");
}

// A successfully awaited invocation can still contain a non-terminating error.
using (var missing = Command("Disconnect-ZbxServer"))
using (var output = await missing.AddParameter("Name", "absent").InvokeAsync())
{
    if (!missing.HadErrors || missing.Streams.Error.Count != 1 || output.Count != 0)
        throw new InvalidOperationException("Expected one error and no output");
    Console.WriteLine($"Non-terminating error {missing.Streams.Error[0].FullyQualifiedErrorId}");
}

// Hold an input stream open, stop the pipeline, and observe both tasks before reusing the runspace.
using (var waiting = Command("ForEach-Object"))
using (var input = new PSDataCollection<string>())
{
    var running = waiting.AddParameter("MemberName", "Length").InvokeAsync(input);
    await waiting.StopAsync(null, null).WaitAsync(TimeSpan.FromSeconds(15));
    try { using var ignored = await running; }
    catch (PipelineStoppedException) { }
    if (waiting.InvocationStateInfo.State != PSInvocationState.Stopped)
        throw new InvalidOperationException("Expected a stopped pipeline");
    Console.WriteLine("Stopped pending input");
}

// Optional real lab reads. Each invocation gets its own PowerShell object on the same runspace.
if (args.Length == 3)
{
    foreach (int port in new[] { 18070, 18074, 18080 })
    {
        using var token = new System.Security.SecureString();
        foreach (char ch in File.ReadAllText(Path.Combine(args[2], $"token-{port}")).Trim())
            token.AppendChar(ch);
        token.MakeReadOnly();
        using var connect = Command("Connect-ZbxServer");
        using var connections = await connect.AddParameter("Uri", new Uri($"http://localhost:{port}/api_jsonrpc.php"))
            .AddParameter("ApiToken", token).AddParameter("PassThru").InvokeAsync();
        Check(connect);
        var connection = connections.Single().BaseObject;
        try
        {
            using var find = Command("Get-ZbxHost");
            using var hosts = await find.AddParameter("Name", "Zabbix server").InvokeAsync();
            Check(find);
            if (hosts.Single().BaseObject is not ZabbixHost host || host.HostId is not ZabbixHostId id)
                throw new InvalidOperationException("Unexpected host");
            using var get = Command("Get-ZbxHost");
            using var idsIn = new PSDataCollection<ZabbixHostId> { id };
            idsIn.Complete();
            using var rows = new PSDataCollection<PSObject>();
            await get.InvokeAsync(idsIn, rows);
            Check(get);
            if (rows.Single().BaseObject is not ZabbixHost row || row.HostId != id)
                throw new InvalidOperationException("Pipeline did not select the expected host");
            Console.WriteLine($"Hosted read and typed ID round trip on {port}");
        }
        finally
        {
            using var close = Command("Disconnect-ZbxServer");
            using var empty = await close.AddParameter("Connection", connection).InvokeAsync();
            Check(close);
        }
    }
}
