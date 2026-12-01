// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Runtime.InteropServices;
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

    private DotNetTarget(Process process, DirectoryInfo folder, string name)
    {
        _process = process;
        _folder = folder;
        Name = name;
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
        await target.DisposeAsync();
        throw new InvalidOperationException($"The target said '{ready}' rather than ready.");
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
        await target.DisposeAsync();
        throw new InvalidOperationException($"The target said '{ready}' rather than ready and its address.");
    }

    // Compiles source against every managed assembly of the references' folders, names the framework of the folder it runs on
    // in its runtimeconfig, starts it beside the running runtime, and returns it with the first line it says.
    private static async Task<(DotNetTarget Target, string Ready)> StartAsync(string name, string source, string framework, string[] references, string frameworkName)
    {
        DirectoryInfo folder = Directory.CreateTempSubdirectory("zbx-target-");
        string version = Path.GetFileName(Path.TrimEndingDirectorySeparator(framework));
        string assembly = Path.Combine(folder.FullName, "Target.dll");
        CSharpCompilation compilation = CSharpCompilation.Create("Target", [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp12))],
            references.SelectMany(directory => Directory.EnumerateFiles(directory, "*.dll")).Where(IsManaged).Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.ConsoleApplication, nullableContextOptions: NullableContextOptions.Enable));
        EmitResult emitted = compilation.Emit(assembly);
        Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        string config = """{"runtimeOptions":{"tfm":"netMAJOR.0","framework":{"name":"NAME","version":"VERSION"},"configProperties":{"System.GC.Server":false,"System.GC.Concurrent":true}}}""";
        await File.WriteAllTextAsync(Path.Combine(folder.FullName, "Target.runtimeconfig.json"),
            config.Replace("MAJOR", version.Split('.')[0], StringComparison.Ordinal).Replace("NAME", frameworkName, StringComparison.Ordinal).Replace("VERSION", version, StringComparison.Ordinal),
            TestContext.Current.CancellationToken);

        string root = Path.GetFullPath(Path.Combine(framework, "..", "..", ".."));
        var start = new ProcessStartInfo(Path.Combine(root, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet"))
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add("exec");
        start.ArgumentList.Add(assembly);
        start.Environment["OTEL_SERVICE_NAME"] = name;
        Process process = Process.Start(start) ?? throw new InvalidOperationException("The target didn't start.");
        var target = new DotNetTarget(process, folder, name);
        try
        {
            string? ready = await process.StandardOutput.ReadLineAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(DotNetTesting.Guard, TestContext.Current.CancellationToken);
            return (target, ready ?? string.Empty);
        }
        catch
        {
            await target.DisposeAsync();
            throw;
        }
    }

    /// <summary>Closes its standard input, so it exits, and waits for it to.</summary>
    public async Task ExitAsync()
    {
        _process.StandardInput.Close();
        await _process.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(DotNetTesting.Guard, TestContext.Current.CancellationToken);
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
