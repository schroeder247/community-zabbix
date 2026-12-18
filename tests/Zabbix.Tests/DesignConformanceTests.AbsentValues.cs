// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// A log event's text reads well when a value it may lack is absent: the formatter writes a null as "(null)", which tells an
/// operator nothing, so an event whose detail can be missing omits it instead.
/// </summary>
public sealed partial class DesignConformanceTests
{
    [Fact]
    public void A_log_event_with_its_optional_values_absent_never_writes_null_in_its_text()
    {
        // Composed as an application on the SDK's redactors composes it, so a classified value renders as it would there.
        var services = new ServiceCollection();
        services.AddLogging(logging =>
        {
            logging.AddFakeLogging();
            logging.SetMinimumLevel(LogLevel.Trace);
            logging.EnableRedaction();
            logging.Services.AddRedaction(redaction => redaction.SetZabbixRedactors());
        });
        using ServiceProvider provider = services.BuildValidated();
        ILogger logger = provider.GetRequiredService<ILoggerFactory>().CreateLogger("events");
        FakeLogCollector collector = provider.GetFakeLogCollector();

        List<string> offenders = [];
        foreach ((MethodInfo method, LoggerMessageAttribute attribute) in LoggerMessages())
        {
            collector.Clear();
            List<bool> optional = OptionalParameters(method);
            object?[] arguments = [.. method.GetParameters().Select((parameter, index) => ArgumentFor(parameter.ParameterType, optional[index], logger))];
            method.Invoke(null, arguments);
            string where = $"{attribute.EventId} {method.DeclaringType!.Name}.{method.Name}";
            if (collector.Count == 0) offenders.Add($"{where}: wrote nothing");
            else if (collector.LatestRecord.Message.Contains("(null)", StringComparison.Ordinal)) offenders.Add($"{where}: {collector.LatestRecord.Message}");
        }

        AssertNone(offenders);
    }

    // Which of the event's parameters its source declares nullable. The compiled metadata can't say: the libraries keep
    // nullable annotations for their public surface only, and the log classes are internal.
    private static List<bool> OptionalParameters(MethodInfo method)
    {
        string declaration = $"static partial class {method.DeclaringType!.Name}";
        string source = Directory.EnumerateFiles(Path.Combine(Repository.Root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(File.ReadAllText)
            .Single(text => text.Contains(declaration, StringComparison.Ordinal));
        Match signature = Regex.Match(source, $@"partial void {Regex.Escape(method.Name)}\((?<parameters>[^;]*)\);", RegexOptions.Singleline);
        Assert.True(signature.Success, $"{method.DeclaringType.Name}.{method.Name}: no partial declaration in the source");
        List<bool> optional = [.. signature.Groups["parameters"].Value.Split(',')
            .Select(parameter => Regex.Replace(parameter, @"\[[^\]]*\]", "").Trim())
            .Select(parameter => parameter[..parameter.LastIndexOf(' ')].TrimEnd().EndsWith('?'))];
        Assert.Equal(method.GetParameters().Length, optional.Count);
        return optional;
    }

    // Every value the event may lack is absent; every other is a plain one of its type.
    private static object? ArgumentFor(Type type, bool optional, ILogger logger)
    {
        if (typeof(ILogger).IsAssignableFrom(type)) return logger;
        if (optional) return null;
        if (type == typeof(string)) return "text";
        if (type == typeof(IPAddress)) return IPAddress.Loopback;
        if (type == typeof(Uri)) return new Uri("http://zabbix.example/");
        if (type == typeof(Version)) return new Version(7, 0);
        if (typeof(Exception).IsAssignableFrom(type)) return new InvalidOperationException("failure");
        if (type.IsPrimitive || type.IsEnum || type.Namespace == "System") return Activator.CreateInstance(type);
        if (type.GetMethod("Parse", [typeof(string), typeof(IFormatProvider)]) is { IsStatic: true } parse) return parse.Invoke(null, ["agent.ping", null]);
        if (type.IsValueType) return Activator.CreateInstance(type);
        return type.GetConstructor(Type.EmptyTypes) is not null
            ? Activator.CreateInstance(type)
            : System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type);      // a value the event's text doesn't depend on
    }
}
