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
/// its runtime logs as switches.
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

    private readonly Process _process;
    private readonly DirectoryInfo _folder;

    private DotNetTarget(Process process, DirectoryInfo folder, string name)
    {
        _process = process;
        _folder = folder;
        Name = name;
    }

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
        DirectoryInfo folder = Directory.CreateTempSubdirectory("zbx-target-");
        string version = Path.GetFileName(Path.TrimEndingDirectorySeparator(framework));
        string assembly = Path.Combine(folder.FullName, "Target.dll");
        CSharpCompilation compilation = CSharpCompilation.Create("Target", [CSharpSyntaxTree.ParseText(Source, new CSharpParseOptions(LanguageVersion.CSharp12))],
            Directory.EnumerateFiles(framework, "*.dll").Where(IsManaged).Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.ConsoleApplication, nullableContextOptions: NullableContextOptions.Enable));
        EmitResult emitted = compilation.Emit(assembly);
        Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        string config = """{"runtimeOptions":{"tfm":"netMAJOR.0","framework":{"name":"Microsoft.NETCore.App","version":"VERSION"},"configProperties":{"System.GC.Server":false,"System.GC.Concurrent":true}}}""";
        await File.WriteAllTextAsync(Path.Combine(folder.FullName, "Target.runtimeconfig.json"),
            config.Replace("MAJOR", version.Split('.')[0], StringComparison.Ordinal).Replace("VERSION", version, StringComparison.Ordinal), TestContext.Current.CancellationToken);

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
            Assert.Equal("ready", ready);
            return target;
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
