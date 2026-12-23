// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Reflection;
using Community.Zabbix.Tests.Conformance;
using Microsoft.Extensions.Compliance.Classification;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// A classified log parameter (<c>[ZabbixSecret]</c>, <c>[ZabbixPersonal]</c>, <c>[ZabbixItemKeyData]</c>) is honoured
/// only when its assembly is compiled by the extended <c>[LoggerMessage]</c> generator of
/// <c>Microsoft.Extensions.Telemetry.Abstractions</c>. The standard generator in the shared framework compiles the same
/// declaration without a diagnostic and ignores the attribute, so a library that does not reference the package logs the
/// value in clear text. These rules hold every library to the behaviour, not the reference: each classified event is
/// invoked through an unredacted logger and must keep the value out of the message and the state.
/// </summary>
public sealed partial class DesignConformanceTests
{
    private const string ClassifiedSentinel = "classified-c1a55e7";

    /// <summary>The package whose generator honours a data classification on a log parameter.</summary>
    private const string ExtendedLoggingGenerator = "Microsoft.Extensions.Telemetry.Abstractions";

    [Fact]
    public void Every_classified_log_parameter_stays_out_of_an_unredacted_log()
    {
        List<MethodInfo> classified = [.. LoggerMessages().Select(entry => entry.Method).Where(HasClassifiedParameter)];

        Assert.NotEmpty(classified);
        AssertNone(ClassifiedLeaks(classified));
    }

    /// <summary>
    /// A redactor erases a classified value, so a template that ends at a classified placeholder ends mid-sentence
    /// ("could not be asked for "). Each one either names what the value is and holds its place (quoted), or ends the
    /// sentence before it and appends the value as a detail after a colon, so the message stays a sentence when the
    /// value is gone.
    /// </summary>
    [Fact]
    public void No_log_template_ends_at_a_classified_placeholder()
    {
        static bool EndsAt(string message, string placeholder)
        {
            string trimmed = message.TrimEnd('.', ' ');
            return trimmed.EndsWith(placeholder, StringComparison.OrdinalIgnoreCase)
                && !trimmed[..^placeholder.Length].Contains(": ", StringComparison.Ordinal);
        }

        List<string> offenders = [.. LoggerMessages()
            .Where(entry => entry.Method.GetParameters().Any(parameter => parameter.GetCustomAttributes().OfType<DataClassificationAttribute>().Any()
                && EndsAt(entry.Attribute.Message, "{" + parameter.Name + "}")))
            .Select(entry => $"{entry.Attribute.EventId} {entry.Method.Name}: \"{entry.Attribute.Message}\"")];

        AssertNone(offenders);
    }

    [Fact]
    public void Every_library_with_a_classified_log_parameter_is_built_by_the_extended_generator()
    {
        List<string> offenders = [.. LoggerMessages().Select(entry => entry.Method).Where(HasClassifiedParameter)
            .Select(method => method.DeclaringType!.Assembly).Distinct()
            .Where(assembly => !assembly.GetReferencedAssemblies().Any(reference => reference.Name == ExtendedLoggingGenerator))
            .Select(assembly => $"{assembly.GetName().Name} declares a classified log parameter and does not reference {ExtendedLoggingGenerator}")];

        Assert.Contains(typeof(ZabbixGetter).Assembly, Libraries.All);
        AssertNone(offenders);
    }

    [Fact]
    public void The_leak_rule_finds_a_classified_value_in_a_log()
        => Assert.Equal(
            [$"{typeof(ClassifiedLeakProbe).FullName}.{nameof(ClassifiedLeakProbe.Leak)}: key"],
            ClassifiedLeaks([typeof(ClassifiedLeakProbe).GetMethod(nameof(ClassifiedLeakProbe.Leak))!]));

    private const string PeerWords = "peer-words-d4e7";

    /// <summary>
    /// A refusal's message carries the peer's words, which its caller needs (decisions.md, "Refusals and failures are two
    /// families"), so the SDK's own log sites that a failure reaches write a classified detail in place of the exception
    /// object: through an unredacted logger, a refusal's words, bare or inside another failure, reach neither the message,
    /// the state nor the exception. 4003 is a call's failure, 4007 a logout's and 5003 a watcher's tick; in the push plane,
    /// 3100, 3103 and 3108 a delivery's (a caller's own delegate may throw a trapper's or a server's refusal, which the send
    /// loop keeps the batch for, or an API's, which it doesn't) and 7031 a passive proxy's conversation. A caller's own code
    /// may throw one anywhere it is called back: a source (3002, 3107), a poll's cycle (3005), an observable instrument
    /// (3019), an item handler (3211), a listener's handler (6005, 6007), and a proxy's data provider, task handler, stats
    /// provider and configuration handler (7017, 7018, 7033, 7034). The server's words that reach an event as text, its
    /// <c>info</c>, are a classified parameter: 3201, 3203, 7012 and 7031.
    /// </summary>
    [Fact]
    public void A_refusal_reaches_the_sdk_s_logs_only_as_a_classified_detail()
    {
        List<MethodInfo> sites = [.. new[] { typeof(ZabbixClient).Assembly, typeof(Hosting.ZabbixSendLoop).Assembly, typeof(ZabbixPassiveProxy).Assembly }.SelectMany(FailureLogSites)];

        Assert.Equal(["AgentSourceFailed", "DeliveryDefect", "DeliveryFaulted", "DeliveryGivenUp", "Failed", "HandlerFaulted", "HandlerFaultedLate", "ItemHandlerFaulted", "LogoutFailed",
            "MeterObserveFaulted", "PollCycleFailed", "ProxyConfigHandlerFailed", "ProxyConversationFailed", "ProxyProviderFailed", "ProxyStatsProviderFailed", "ProxyTaskHandlerFailed",
            "SourceReleaseFaulted", "WatcherTickFailed"],
            sites.Select(site => site.Name).Order(StringComparer.Ordinal));
        AssertNone(RefusalLeaks(sites));
        AssertNone(UnclassifiedPeerWords(PeerWordsParameters));
    }

    /// <summary>
    /// A refusal's reason is the server's own text, so a logger with no redaction drops it and the line ends in
    /// <c>(null)</c>. The two refusals whose reason the component's status keeps (3201, an active agent's; 7002, a
    /// proxy's) say so in the message: the line names <c>Status.LastRefusal</c> and the redaction that shows the reason,
    /// and still leaves the server's words out.
    /// </summary>
    [Fact]
    public void A_refusal_logged_without_redaction_says_where_its_reason_is()
    {
        var collector = new FakeLogCollector();
        var logger = new FakeLogger(collector);

        Hosting.AgentLog.ActiveChecksRefused(logger, "web-01", "host [web-01] not found");
        Proxy.ProxyLog.ProxyConfigRefused(logger, "edge-01", "7.0.0", "7.4.0", "proxy \"edge-01\" not found");

        Assert.Equal([3201, 7002], collector.GetSnapshot().Select(record => record.Id.Id));
        Assert.All(collector.GetSnapshot(), record =>
        {
            Assert.Contains("Status.LastRefusal", record.Message, StringComparison.Ordinal);
            Assert.Contains("SetZabbixRedactors", record.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("not found", record.Message, StringComparison.Ordinal);
        });
    }

    /// <summary>
    /// The same for a page of history the server refused (7011) and a value the proxy's intake refused (7020): neither
    /// reason is kept in the status, so the line says what it left out and which redaction shows it, rather than ending
    /// in a bare <c>(null)</c>, and what the proxy itself knows (the host, the peer, its own reason) stays in the line.
    /// </summary>
    [Fact]
    public void A_proxy_s_refused_page_and_refused_value_say_what_the_line_leaves_out()
    {
        var collector = new FakeLogCollector();
        var logger = new FakeLogger(collector);

        Proxy.ProxyLog.ProxyUploadRefused(logger, "edge-01", 3, "proxy \"edge-01\" not found");
        Proxy.ProxyLog.ProxyValueRefused(logger, "edge-01", "web-01", "vfs.file.contents[/etc/secret]", "10.0.0.5", "the host is not monitored by this proxy");

        Assert.Equal([7011, 7020], collector.GetSnapshot().Select(record => record.Id.Id));
        Assert.All(collector.GetSnapshot(), record =>
        {
            Assert.Contains("SetZabbixRedactors", record.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("not found", record.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("/etc/secret", record.Message, StringComparison.Ordinal);
        });
        Assert.Contains("the server's reason", collector.GetSnapshot()[0].Message, StringComparison.Ordinal);
        Assert.Contains("on host \"web-01\" from 10.0.0.5: the host is not monitored by this proxy. The log writes the item's key", collector.GetSnapshot()[1].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_peer_words_rule_finds_an_event_that_takes_them_unclassified()
        => Assert.Equal(["1003 destination: the server's words, not [ZabbixPeerText]"], UnclassifiedPeerWords(new Dictionary<int, string> { [1003] = "destination" }));

    /// <summary>The events the server's words reach as text (its <c>info</c>), and the parameter that takes them.</summary>
    private static readonly Dictionary<int, string> PeerWordsParameters = new() { [3201] = "reason", [3203] = "reason", [7012] = "info", [7031] = "detail" };

    /// <summary>Returns <c>id parameter</c> for each event whose parameter that takes the server's words is missing or not <see cref="ZabbixPeerTextAttribute"/>.</summary>
    private static List<string> UnclassifiedPeerWords(IReadOnlyDictionary<int, string> parameters)
    {
        List<(MethodInfo Method, LoggerMessageAttribute Attribute)> events = [.. LoggerMessages()];
        return [.. parameters
            .Where(pair => events.Where(entry => entry.Attribute.EventId == pair.Key)
                .Select(entry => entry.Method.GetParameters().SingleOrDefault(parameter => parameter.Name == pair.Value))
                .SingleOrDefault()?.GetCustomAttribute<ZabbixPeerTextAttribute>() is null)
            .Select(pair => $"{pair.Key} {pair.Value}: the server's words, not [ZabbixPeerText]")];
    }

    [Fact]
    public void The_refusal_rule_finds_a_refusal_logged_as_the_exception_it_is()
        => Assert.Equal(
            [$"{typeof(RefusalLeakProbe).FullName}.{nameof(RefusalLeakProbe.Leak)}"],
            RefusalLeaks([typeof(RefusalLeakProbe).GetMethod(nameof(RefusalLeakProbe.Leak))!]));

    /// <summary>
    /// The rule's other half: an SDK event that takes an exception is private and carries a classified detail, so a failure
    /// reaches it only through its log class's own entry point, which keeps a refusal out of the exception.
    /// </summary>
    [Fact]
    public void An_sdk_event_that_takes_an_exception_is_reached_only_through_its_entry_point()
    {
        List<string> offenders = [.. LoggerMessages()
            .Where(entry => entry.Method.DeclaringType!.Assembly == typeof(ZabbixClient).Assembly
                && entry.Method.GetParameters().Any(parameter => typeof(Exception).IsAssignableFrom(parameter.ParameterType)))
            .Where(entry => !entry.Method.IsPrivate || !entry.Method.GetParameters().Any(parameter => parameter.GetCustomAttribute<ZabbixPeerTextAttribute>() is not null))
            .Select(entry => $"{entry.Attribute.EventId} {entry.Method.Name}: takes an exception, so it is private beside a [ZabbixPeerText] detail")];

        AssertNone(offenders);
    }

    /// <summary>A log class's entry points that a failure reaches: its static methods that take a logger and an exception and are not themselves events.</summary>
    private static IEnumerable<MethodInfo> FailureLogSites(Assembly library)
        => library.GetTypes()
            .Where(type => type.Name.EndsWith("Log", StringComparison.Ordinal))
            .SelectMany(type => type.GetMethods(Declared))
            .Where(method => method.IsStatic && method.GetCustomAttribute<LoggerMessageAttribute>() is null
                && method.GetParameters().Any(parameter => parameter.ParameterType == typeof(ILogger))
                && method.GetParameters().Any(parameter => parameter.ParameterType == typeof(Exception)));

    /// <summary>
    /// Invokes each method with an API refusal whose <c>data</c> holds <see cref="PeerWords"/>, bare, inside another
    /// failure, and second among an aggregate's failures (an observable instrument's callbacks fail together), and a
    /// trapper's refusal whose <c>info</c> holds them, and returns <c>Type.Method</c> for each whose record carried them in
    /// its message, state or exception.
    /// </summary>
    internal static IEnumerable<string> RefusalLeaks(IEnumerable<MethodInfo> methods)
    {
        var refusal = new ZabbixApiException(-32602, "Invalid params.", $"Invalid parameter \"/1/name\": {PeerWords}.", "item.get");
        var trapper = ZabbixTrapperRefusedException.ForResponse("failed", PeerWords);
        var mixed = new AggregateException(new InvalidOperationException("The sample failure."), refusal);
        foreach (MethodInfo method in methods)
        {
            foreach (Exception failure in new Exception[] { refusal, new AggregateException(refusal), mixed, trapper })
            {
                var collector = new FakeLogCollector();
                var logger = new FakeLogger(collector);
                method.Invoke(null, [.. method.GetParameters().Select(parameter => parameter.ParameterType switch
                {
                    Type type when type == typeof(ILogger) => logger,
                    Type type when type == typeof(Exception) => failure,
                    Type type when type == typeof(string) => "value",
                    Type type when type.IsValueType => Activator.CreateInstance(type),
                    _ => null,
                })]);
                // StructuredState casts, and a hand-written call's state may be text: read the pairs only where there are some.
                if (collector.GetSnapshot().Any(record => ((record.State as IEnumerable<KeyValuePair<string, string?>>)?.Select(pair => pair.Value) ?? [])
                    .Append(record.Message).Append(record.Exception?.ToString())
                    .Any(text => text?.Contains(PeerWords, StringComparison.Ordinal) == true)))
                {
                    yield return $"{method.DeclaringType!.FullName}.{method.Name}";
                    break;
                }
            }
        }
    }

    private static bool HasClassifiedParameter(MethodInfo method)
        => method.GetParameters().Any(parameter => parameter.GetCustomAttributes<DataClassificationAttribute>().Any());

    /// <summary>
    /// Invokes each method with a sentinel in every classified parameter and returns <c>Type.Method: parameter</c> for each
    /// sentinel that reached the message or the state of the record an unredacted <see cref="FakeLogger"/> collected.
    /// </summary>
    internal static IEnumerable<string> ClassifiedLeaks(IEnumerable<MethodInfo> methods)
    {
        foreach (MethodInfo method in methods)
        {
            var collector = new FakeLogCollector();
            ParameterInfo[] parameters = method.GetParameters();
            object?[] arguments = [.. parameters.Select(parameter => SampleArgument(parameter, new FakeLogger(collector)))];
            method.Invoke(null, arguments);
            FakeLogRecord record = collector.LatestRecord;
            IEnumerable<string?> rendered = (record.StructuredState?.Select(pair => pair.Value) ?? []).Append(record.Message);
            foreach (ParameterInfo parameter in parameters.Where(parameter => parameter.GetCustomAttributes<DataClassificationAttribute>().Any()))
            {
                string sentinel = Sentinel(parameter);
                if (rendered.Any(text => text?.Contains(sentinel, StringComparison.Ordinal) == true))
                    yield return $"{method.DeclaringType!.FullName}.{method.Name}: {parameter.Name}";
            }
        }
    }

    private static string Sentinel(ParameterInfo parameter) => $"{ClassifiedSentinel}-{parameter.Position}";

    /// <summary>A value of the parameter's type: a sentinel where it is classified, an ordinary value otherwise.</summary>
    private static object? SampleArgument(ParameterInfo parameter, ILogger logger)
    {
        Type type = Nullable.GetUnderlyingType(parameter.ParameterType) ?? parameter.ParameterType;
        bool classified = parameter.GetCustomAttributes<DataClassificationAttribute>().Any();
        string text = classified ? Sentinel(parameter) : "value";
        return type switch
        {
            _ when type == typeof(ILogger) => logger,
            _ when type == typeof(string) => text,
            _ when type == typeof(ZabbixItemKey) => ZabbixItemKey.Parse($"web.page.get[{text}]"),
            _ when type == typeof(IPAddress) => IPAddress.Loopback,
            _ when type == typeof(ZabbixServerNode) => ZabbixServerNode.Parse("127.0.0.1:10051", null),
            _ when typeof(Exception).IsAssignableFrom(type) => new InvalidOperationException("The sample failure."),
            _ when classified => throw new InvalidOperationException($"{parameter.Member.Name}.{parameter.Name} is classified and of type {type.Name}, which the leak rule cannot fill with a sentinel."),
            _ when type.IsValueType => Activator.CreateInstance(type),
            _ => null,
        };
    }
}

/// <summary>A hand-written log site that writes a refusal as the exception it is: the refusal rule must find it.</summary>
internal static class RefusalLeakProbe
{
    public static void Leak(ILogger logger, Exception failure)
        => logger.Log(LogLevel.Error, new EventId(2), "The tick failed.", failure, static (state, _) => state);
}

/// <summary>A hand-written log call that renders a classified value: the leak rule must find it.</summary>
internal static class ClassifiedLeakProbe
{
    public static void Leak(ILogger logger, [ZabbixItemKeyData] string key)
        => logger.Log(LogLevel.Warning, new EventId(1), new List<KeyValuePair<string, object?>> { new("Key", key) }, null, static (state, _) => $"Key {state[0].Value}");
}
