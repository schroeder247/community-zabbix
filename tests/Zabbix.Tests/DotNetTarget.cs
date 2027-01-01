// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;

namespace Community.Zabbix.Tests;

/// <summary>
/// A .NET application for the attach tests: a child program compiled here with Roslyn into a temporary folder (as
/// <c>PluginLoaderTests</c> compiles its plugins), against a shared framework's own assemblies, with a
/// <c>runtimeconfig.json</c> naming that framework, and run by the muxer beside the running runtime. It records a counter, an
/// up-down counter, a gauge and a histogram of its meter, <c>Zabbix.Target</c>, every 100 ms, says <c>ready</c> on its
/// standard output, and exits when its standard input closes. Its configuration sets the workstation, concurrent GC, which
/// its runtime logs as switches. Its ASP.NET Core variant (<see cref="StartAspNetCoreAsync"/>) serves <c>/orders/{id}</c> and
/// <c>/fail</c> through Kestrel instead, and says <c>ready</c> with its address.
/// </summary>
internal sealed class DotNetTarget : IAsyncDisposable
{
    /// <summary>The child's meter.</summary>
    public const string MeterName = "Zabbix.Target";

    private const string Source = """
        using System;
        using System.Collections.Generic;
        using System.Diagnostics.Metrics;
        using System.Threading;

        public static class Program
        {
            public static int Main()
            {
                using var meter = new Meter("Zabbix.Target");
                Counter<long> requests = meter.CreateCounter<long>("target.requests", "{request}");
                UpDownCounter<long> active = meter.CreateUpDownCounter<long>("target.active", "{request}");
                Histogram<double> latency = meter.CreateHistogram<double>("target.latency", "s");
                meter.CreateObservableGauge("target.temperature", () => 21.5, "Cel");
                using var timer = new Timer(_ =>
                {
                    requests.Add(1, new KeyValuePair<string, object?>("route", "orders"));
                    active.Add(1);
                    latency.Record(0.25);
                }, null, 0, 100);
                Console.Out.WriteLine("ready");
                Console.Out.Flush();
                Console.In.ReadToEnd();
                return 0;
            }
        }
        """;

    private const string WebSource = """
        using System;
        using System.Linq;
        using Microsoft.AspNetCore.Builder;
        using Microsoft.AspNetCore.Hosting;
        using Microsoft.AspNetCore.Hosting.Server;
        using Microsoft.AspNetCore.Hosting.Server.Features;
        using Microsoft.AspNetCore.Http;
        using Microsoft.Extensions.DependencyInjection;
        using Microsoft.Extensions.Hosting;
        using Microsoft.Extensions.Logging;

        public static class Program
        {
            public static int Main()
            {
                WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
                builder.WebHost.UseUrls("http://127.0.0.1:0");
                builder.Logging.ClearProviders();
                WebApplication app = builder.Build();
                app.MapGet("/orders/{id}", (string id) => "order " + id);
                app.MapGet("/fail", () => Results.StatusCode(500));
                app.Start();
                string address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
                Console.Out.WriteLine("ready " + address);
                Console.Out.Flush();
                Console.In.ReadToEnd();
                app.StopAsync().GetAwaiter().GetResult();
                return 0;
            }
        }
        """;

    private readonly Process _process;
    private readonly DirectoryInfo _folder;
    private readonly StringBuilder _errors = new();

    private DotNetTarget(Process process, DirectoryInfo folder, string name)
    {
        _process = process;
        _folder = folder;
        Name = name;
    }

    /// <summary>What it wrote to its standard error so far: the host's or the runtime's own words when it can't start.</summary>
    public string Errors
    {
        get
        {
            lock (_errors) return _errors.ToString().Trim();
        }
    }

    /// <summary>The address the ASP.NET Core variant serves at; <see langword="null"/> for the other.</summary>
    public Uri? Address { get; private set; }

    /// <summary>The folder of the ASP.NET Core shared framework the test process runs on.</summary>
    public static string AspNetCoreFramework => Path.GetDirectoryName(typeof(Microsoft.AspNetCore.Builder.WebApplication).Assembly.Location)!;

    /// <summary>The <c>OTEL_SERVICE_NAME</c> it runs with.</summary>
    public string Name { get; }

    /// <summary>Its process id.</summary>
    public int ProcessId => _process.Id;

    /// <summary>The folder of the shared framework the test process runs on.</summary>
    public static string CurrentFramework => RuntimeEnvironment.GetRuntimeDirectory();

    /// <summary>The folder of an installed .NET 8 shared framework beside the running one; <see langword="null"/> when none is installed.</summary>
    public static string? Net8Framework
        => Directory.EnumerateDirectories(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(CurrentFramework))!, "8.*")
            .OrderByDescending(folder => Version.TryParse(Path.GetFileName(folder).Split('-')[0], out Version? version) ? version : new Version(0, 0))
            .FirstOrDefault();

    /// <summary>
    /// Compiles the program against <paramref name="framework"/>'s assemblies and starts it under <paramref name="name"/>,
    /// returning once it says it's ready.
    /// </summary>
    public static async Task<DotNetTarget> StartAsync(string name, string? framework = null)
    {
        framework ??= CurrentFramework;
        (DotNetTarget target, string ready) = await StartAsync(name, Source, framework, [framework], "Microsoft.NETCore.App");
        if (ready == "ready") return target;
        throw new InvalidOperationException($"The target said '{ready}' rather than ready. {await target.AbandonAsync()}");
    }

    /// <summary>
    /// Compiles the ASP.NET Core variant against the shared frameworks the test process runs on and starts it under
    /// <paramref name="name"/>, returning once it serves at its <see cref="Address"/>.
    /// </summary>
    public static async Task<DotNetTarget> StartAspNetCoreAsync(string name)
    {
        (DotNetTarget target, string ready) = await StartAsync(name, WebSource, AspNetCoreFramework, [CurrentFramework, AspNetCoreFramework], "Microsoft.AspNetCore.App");
        if (ready.StartsWith("ready ", StringComparison.Ordinal) && Uri.TryCreate(ready["ready ".Length..], UriKind.Absolute, out Uri? address))
        {
            target.Address = address;
            return target;
        }
        throw new InvalidOperationException($"The target said '{ready}' rather than ready and its address. {await target.AbandonAsync()}");
    }

    // Compiles source against every managed assembly of the references' folders, names the framework of the folder it runs on
    // in its runtimeconfig, starts it beside the running runtime, and returns it with the first line it says. A child that
    // ends its output without a line, or says nothing within the start guard, fails with how long each stage took, whether
    // its assembly is still on disk, its exit code if it exited, and what it wrote to its standard error, so a slow start,
    // a stall and a broken child read differently.
    private static async Task<(DotNetTarget Target, string Ready)> StartAsync(string name, string source, string framework, string[] references, string frameworkName)
    {
        var stage = Stopwatch.StartNew();
        DirectoryInfo folder = Directory.CreateTempSubdirectory("zbx-target-");
        string version = Path.GetFileName(Path.TrimEndingDirectorySeparator(framework));
        string assembly = Path.Combine(folder.FullName, "Target.dll");
        CSharpCompilation compilation = CSharpCompilation.Create("Target", [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp12))],
            references.SelectMany(directory => Directory.EnumerateFiles(directory, "*.dll")).Where(IsManaged).Select(MetadataReferences.Shared),
            new CSharpCompilationOptions(OutputKind.ConsoleApplication, nullableContextOptions: NullableContextOptions.Enable));
        EmitResult emitted = compilation.Emit(assembly);
        Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        TimeSpan compiled = stage.Elapsed;
        stage.Restart();
        string config = """{"runtimeOptions":{"tfm":"netMAJOR.0","framework":{"name":"NAME","version":"VERSION"},"configProperties":{"System.GC.Server":false,"System.GC.Concurrent":true}}}""";
        await File.WriteAllTextAsync(Path.Combine(folder.FullName, "Target.runtimeconfig.json"),
            config.Replace("MAJOR", version.Split('.')[0], StringComparison.Ordinal).Replace("NAME", frameworkName, StringComparison.Ordinal).Replace("VERSION", version, StringComparison.Ordinal),
            TestContext.Current.CancellationToken);
        TimeSpan written = stage.Elapsed;

        string root = Path.GetFullPath(Path.Combine(framework, "..", "..", ".."));
        var start = new ProcessStartInfo(Path.Combine(root, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet"))
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add("exec");
        start.ArgumentList.Add(assembly);
        start.Environment["OTEL_SERVICE_NAME"] = name;
        var process = new Process { StartInfo = start };
        var target = new DotNetTarget(process, folder, name);
        process.ErrorDataReceived += (_, line) =>
        {
            if (line.Data is null) return;
            lock (target._errors) target._errors.AppendLine(line.Data);
        };
        stage.Restart();
        if (!process.Start()) throw new InvalidOperationException("The target didn't start.");
        process.BeginErrorReadLine();
        TimeSpan started = stage.Elapsed;
        stage.Restart();
        string Stages() => $"Compiling took {compiled.TotalSeconds:0.0} s, writing its configuration {written.TotalSeconds:0.0} s, starting its process "
            + $"{started.TotalSeconds:0.0} s, and the wait for its first line {stage.Elapsed.TotalSeconds:0.0} s; its assembly is "
            + (File.Exists(assembly) ? "on disk." : "gone from disk.");
        string? ready;
        try
        {
            ready = await process.StandardOutput.ReadLineAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(DotNetTesting.StartGuard, TestContext.Current.CancellationToken);
        }
        catch (TimeoutException timeout)
        {
            string stages = Stages();
            throw new TimeoutException($"The target said nothing within {DotNetTesting.StartGuard.TotalSeconds:0} s of its start. {stages} {await target.AbandonAsync()}", timeout);
        }
        catch
        {
            await target.AbandonAsync();
            throw;
        }
        if (ready is null)
        {
            string stages = Stages();
            throw new InvalidOperationException($"The target ended its output without saying ready. {stages} {await target.AbandonAsync()}");
        }
        // every start says where its time went, so a slow first start on a CI runner is read from the run's results
        TestContext.Current.TestOutputHelper?.WriteLine($"{name} started. {Stages()}");
        return (target, ready);
    }

    /// <summary>Closes its standard input, so it exits, and waits for it to.</summary>
    public async Task ExitAsync()
    {
        _process.StandardInput.Close();
        await _process.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(DotNetTesting.StartGuard, TestContext.Current.CancellationToken);
    }

    // A child that failed to start is given up at once, without the wait for an exit its closed input would ask for; its
    // exit is still awaited, so its standard error is read to the end and its folder's files are free to delete. Returns
    // how it ended and what it wrote to its standard error.
    private async Task<string> AbandonAsync()
    {
        string state = _process.HasExited ? $"It exited with code {_process.ExitCode}" : "It was still running, and was killed";
        if (!_process.HasExited) _process.Kill(entireProcessTree: true);
        await _process.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(DotNetTesting.StartGuard, TestContext.Current.CancellationToken);
        string errors = Errors;
        await DisposeAsync();
        return errors.Length == 0 ? $"{state}; it wrote nothing to its standard error." : $"{state}; its standard error:{Environment.NewLine}{errors}";
    }

    public async ValueTask DisposeAsync()
    {
        if (!_process.HasExited)
        {
            try
            {
                await ExitAsync();
            }
            catch (TimeoutException)
            {
                _process.Kill(entireProcessTree: true);
            }
        }
        _process.Dispose();
        try { _folder.Delete(recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    // A framework folder holds native libraries beside its assemblies: only the managed ones are references.
    private static bool IsManaged(string path)
    {
        try
        {
            System.Reflection.AssemblyName.GetAssemblyName(path);
            return true;
        }
        catch (BadImageFormatException)
        {
            return false;
        }
    }
}
