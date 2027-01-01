// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection;

namespace Community.Zabbix.Tests;

/// <summary>
/// The wire's, the agents' and the proxies' exceptions read as the API client's do: the first <see cref="string"/> a public
/// constructor takes is its message, the standard constructors take a nullable message and inner exception, as
/// <see cref="Exception"/>'s do, and no two constructors differ only by one reference-typed parameter in the same place, so a
/// test's <c>null</c> binds one of them. Data whose first text isn't the message takes a factory.
/// </summary>
public sealed class ExceptionConstructorShapeTests
{
    private static readonly Assembly[] PushPlane = [typeof(ZabbixSender).Assembly, typeof(ZabbixActiveAgent).Assembly, typeof(ZabbixActiveProxy).Assembly];

    [Fact]
    public void Every_exception_of_the_wire_the_agents_and_the_proxies_takes_its_message_first()
    {
        string[] offenders = [.. ExceptionConstructorShape.Offenders(PushPlane.SelectMany(assembly => assembly.GetExportedTypes()))];

        Assert.True(offenders.Length == 0, string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void A_null_message_and_a_null_cause_bind_the_standard_constructors()
    {
        Exception[] built =
        [
            new ZabbixServerRefusedException("m", null), new ZabbixTrapperRefusedException("m", null), new ZabbixAgentRefusedException("m", null),
            new ZabbixItemNotSupportedException("m", null), new ZabbixSenderCanceledException("m", null), new ZabbixSenderIncompleteException("m", null),
            new ZabbixProxyRefusedException("m", null), new ZabbixServerRefusedException(null),
        ];

        Assert.All(built, exception => Assert.Null(exception.InnerException));
    }

    [Fact]
    public void The_factories_set_the_data_the_old_constructors_set()
    {
        ZabbixItemKey key = ZabbixItemKey.Parse("app.busy");
        var delivered = new ZabbixSenderResponse(2, 0, 2, TimeSpan.Zero, "processed: 2; failed: 0; total: 2");
        ZabbixValue[] unconfirmed = [new("web-01", "app.busy", "1", DateTimeOffset.UnixEpoch)];
        var cause = new OperationCanceledException();

        ZabbixServerRefusedException server = ZabbixServerRefusedException.ForRequest("active checks", "host [web-01] not found");
        ZabbixTrapperRefusedException trapper = ZabbixTrapperRefusedException.ForResponse("failed", "no permission");
        ZabbixAgentRefusedException agent = ZabbixAgentRefusedException.ForKey(key, "Unsupported item key.");
        ZabbixItemNotSupportedException item = ZabbixItemNotSupportedException.ForKey(key, null);
        ZabbixSenderCanceledException canceled = ZabbixSenderCanceledException.ForBatch("zbx:10051", delivered, unconfirmed, cause, CancellationToken.None);
        ZabbixSenderIncompleteException incomplete = ZabbixSenderIncompleteException.ForBatch("zbx:10051", delivered, unconfirmed, new IOException("cut"));
        ZabbixProxyRefusedException proxy = ZabbixProxyRefusedException.ForRequest("proxy data", "unknown proxy", new Version(7, 0, 0));

        Assert.Equal(("active checks", "host [web-01] not found"), (server.Request, server.Info));
        Assert.Equal(("failed", "no permission"), (trapper.Response, trapper.Info));
        Assert.Equal((key, "Unsupported item key."), (agent.Key, agent.Error));
        Assert.Equal((key, (string?)null), (item.Key, item.Error));
        Assert.Equal((delivered, unconfirmed.Length, cause), (canceled.Delivered, canceled.Unconfirmed.Count, canceled.InnerException));
        Assert.Equal((delivered, unconfirmed.Length), (incomplete.Delivered, incomplete.Unconfirmed.Count));
        Assert.Equal(("proxy data", "unknown proxy", new Version(7, 0, 0)), (proxy.Request, proxy.Info, proxy.ServerVersion));
        Assert.Equal("The server refused proxy data: unknown proxy.", proxy.Message);
    }
}

/// <summary>The rule of <see cref="ExceptionConstructorShapeTests"/>, over any set of types.</summary>
internal static class ExceptionConstructorShape
{
    public static IEnumerable<string> Offenders(IEnumerable<Type> types)
    {
        var nullability = new NullabilityInfoContext();
        foreach (Type type in types.Where(type => typeof(Exception).IsAssignableFrom(type) && !type.IsAbstract))
        {
            ConstructorInfo[] constructors = type.GetConstructors(BindingFlags.Public | BindingFlags.Instance);
            foreach (ConstructorInfo constructor in constructors)
            {
                ParameterInfo[] parameters = constructor.GetParameters();
                if (parameters.FirstOrDefault(parameter => parameter.ParameterType == typeof(string)) is { } text && text.Name != "message")
                    yield return $"{type.FullName}{Shape(parameters)}: its first text is {text.Name}, not the message";

                bool standard = parameters.Length is 1 or 2 && parameters[0].ParameterType == typeof(string)
                    && (parameters.Length == 1 || parameters[1].ParameterType == typeof(Exception));
                if (!standard) continue;
                foreach (ParameterInfo parameter in parameters.Where(parameter => nullability.Create(parameter).WriteState != NullabilityState.Nullable))
                    yield return $"{type.FullName}{Shape(parameters)}: {parameter.Name} is not nullable";
            }

            for (int i = 0; i < constructors.Length; i++)
            {
                for (int j = i + 1; j < constructors.Length; j++)
                {
                    ParameterInfo[] first = constructors[i].GetParameters();
                    ParameterInfo[] second = constructors[j].GetParameters();
                    if (first.Length != second.Length) continue;
                    int[] differing = [.. Enumerable.Range(0, first.Length).Where(k => first[k].ParameterType != second[k].ParameterType)];
                    if (differing is [int place] && TakesNull(first[place].ParameterType) && TakesNull(second[place].ParameterType))
                        yield return $"{type.FullName}{Shape(first)} and {Shape(second)} differ only at {first[place].Name}";
                }
            }
        }

        static bool TakesNull(Type type) => !type.IsValueType || Nullable.GetUnderlyingType(type) is not null;
        static string Shape(ParameterInfo[] parameters) => "(" + string.Join(", ", parameters.Select(parameter => $"{parameter.ParameterType.Name} {parameter.Name}")) + ")";
    }
}
