// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Tests.Conformance;

/// <summary>
/// Known violations of a rule that are not fixed yet, each with the fix it needs. A waiver is not an exemption:
/// it names one offender exactly as its rule reports it, it fails the rule the day it goes stale (the offender was
/// fixed, so the waiver must go), and each one shows as a skipped row of <c>A_waived_violation_is_still_owned</c> so a test
/// run lists what is outstanding. The goal state of this file is empty.
/// </summary>
internal static class Waivers
{
    // The owner of the exception constructors' waivers below.
    private const string Owner = "Zabbix.Wire and Zabbix.Proxy (the exception constructors' rule, as the API client's exceptions now have it)";

    public static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> ByRule { get; } = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal)
    {
        // ADR 0018 section 2 decides the default pipeline key is an invalid key, documented as such, that the registry
        // refuses: its two references are null there and nowhere else, so annotating them nullable would make every
        // reader of a real key check for a null it never holds.
        // The testing package keeps its verb and its fakes in Community.Zabbix.Testing, as Microsoft's testing packages keep
        // theirs in a .Testing namespace: a test imports it for the fakes, and the verb comes with them.
        ["Every_builder_verb_lives_in_the_root_namespace"] = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Community.Zabbix.Testing.ZabbixTestingBuilderExtensions.UseFakeApi"] = "ADR 0022 section 3 (the testing package's namespace)",
        },
        ["Every_type_a_caller_names_is_in_the_root_namespace"] = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Community.Zabbix.Testing.ZabbixTestingBuilderExtensions: declares extension members"] = "ADR 0022 section 3 (the testing package's namespace)",
        },
        // The wire's and the proxy's exceptions keep their data-first constructors until those packages take the rule: their
        // reshaping is the same as ZabbixNotFoundException's (a factory for the data, nullable standard constructors).
        ["Exception_constructors_take_the_message_first_and_never_differ_by_one_nullable_place"] = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Community.Zabbix.ZabbixProxyRefusedException(String message): message is not nullable"] = Owner,
            ["Community.Zabbix.ZabbixProxyRefusedException(String message, Exception innerException): message is not nullable"] = Owner,
            ["Community.Zabbix.ZabbixProxyRefusedException(String message, Exception innerException): innerException is not nullable"] = Owner,
            ["Community.Zabbix.ZabbixProxyRefusedException(String request, String info, Version serverVersion): its first text is request, not the message; take the message first, or make it a factory"] = Owner,
            ["Community.Zabbix.ZabbixAgentRefusedException(String message): message is not nullable"] = Owner,
            ["Community.Zabbix.ZabbixAgentRefusedException(String message, Exception innerException): message is not nullable"] = Owner,
            ["Community.Zabbix.ZabbixAgentRefusedException(String message, Exception innerException): innerException is not nullable"] = Owner,
            ["Community.Zabbix.ZabbixAgentRefusedException(ZabbixItemKey key, String error): its first text is error, not the message; take the message first, or make it a factory"] = Owner,
            ["Community.Zabbix.ZabbixItemNotSupportedException(String message): message is not nullable"] = Owner,
            ["Community.Zabbix.ZabbixItemNotSupportedException(String message, Exception innerException): message is not nullable"] = Owner,
            ["Community.Zabbix.ZabbixItemNotSupportedException(String message, Exception innerException): innerException is not nullable"] = Owner,
            ["Community.Zabbix.ZabbixItemNotSupportedException(ZabbixItemKey key, String error): its first text is error, not the message; take the message first, or make it a factory"] = Owner,
            ["Community.Zabbix.ZabbixSenderCanceledException(String message): message is not nullable"] = Owner,
            ["Community.Zabbix.ZabbixSenderCanceledException(String message, Exception innerException): message is not nullable"] = Owner,
            ["Community.Zabbix.ZabbixSenderCanceledException(String message, Exception innerException): innerException is not nullable"] = Owner,
            ["Community.Zabbix.ZabbixSenderCanceledException(String destination, ZabbixSenderResponse delivered, IReadOnlyList`1 unconfirmed, Exception innerException, CancellationToken cancellationToken): its first text is destination, not the message; take the message first, or make it a factory"] = Owner,
            ["Community.Zabbix.ZabbixSenderIncompleteException(String message): message is not nullable"] = Owner,
            ["Community.Zabbix.ZabbixSenderIncompleteException(String message, Exception innerException): message is not nullable"] = Owner,
            ["Community.Zabbix.ZabbixSenderIncompleteException(String message, Exception innerException): innerException is not nullable"] = Owner,
            ["Community.Zabbix.ZabbixSenderIncompleteException(String destination, ZabbixSenderResponse delivered, IReadOnlyList`1 unconfirmed, Exception innerException): its first text is destination, not the message; take the message first, or make it a factory"] = Owner,
            ["Community.Zabbix.ZabbixServerRefusedException(String message): message is not nullable"] = Owner,
            ["Community.Zabbix.ZabbixServerRefusedException(String message, Exception innerException): message is not nullable"] = Owner,
            ["Community.Zabbix.ZabbixServerRefusedException(String message, Exception innerException): innerException is not nullable"] = Owner,
            ["Community.Zabbix.ZabbixServerRefusedException(String request, String info): its first text is request, not the message; take the message first, or make it a factory"] = Owner,
            ["Community.Zabbix.ZabbixServerRefusedException(String message, Exception innerException) and (String request, String info) differ only at innerException, where null binds neither"] = Owner,
            ["Community.Zabbix.ZabbixTrapperRefusedException(String message): message is not nullable"] = Owner,
            ["Community.Zabbix.ZabbixTrapperRefusedException(String message, Exception innerException): message is not nullable"] = Owner,
            ["Community.Zabbix.ZabbixTrapperRefusedException(String message, Exception innerException): innerException is not nullable"] = Owner,
            ["Community.Zabbix.ZabbixTrapperRefusedException(String response, String info): its first text is response, not the message; take the message first, or make it a factory"] = Owner,
            ["Community.Zabbix.ZabbixTrapperRefusedException(String message, Exception innerException) and (String response, String info) differ only at innerException, where null binds neither"] = Owner,
        },
        ["Every_public_struct_is_safe_at_default"] = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ZabbixPipelineKey.Component: null at default, and not annotated nullable"] = "ADR 0018 section 2 (an invalid key; the registry throws ArgumentException for it)",
            ["ZabbixPipelineKey.Name: null at default, and not annotated nullable"] = "ADR 0018 section 2 (an invalid key; the registry throws ArgumentException for it)",
        },
    };

    /// <summary>The rule's offenders less its waivers, plus every waiver that no longer matches an offender (stale).</summary>
    public static IEnumerable<string> Outstanding(string rule, IEnumerable<string> offenders)
    {
        IReadOnlyDictionary<string, string> waived = ByRule.TryGetValue(rule, out IReadOnlyDictionary<string, string>? found) ? found : new Dictionary<string, string>();
        List<string> all = [.. offenders];
        return all.Where(offender => !waived.ContainsKey(offender))
            .Concat(waived.Keys.Where(offender => !all.Contains(offender)).Select(offender => $"stale waiver (fixed: delete it from Waivers): {offender}"));
    }

    /// <summary>A theory row for <paramref name="rule"/>, skipped with its owner when waived.</summary>
    public static TheoryDataRow<string> Row(string rule, string offender)
        => ByRule.TryGetValue(rule, out IReadOnlyDictionary<string, string>? waived) && waived.TryGetValue(offender, out string? owner)
            ? new TheoryDataRow<string>(offender) { Skip = $"waived to {owner}" }
            : new TheoryDataRow<string>(offender);

    public static TheoryData<string, string> Rows()
    {
        var rows = new TheoryData<string, string>();
        foreach ((string rule, IReadOnlyDictionary<string, string> waived) in ByRule)
            foreach ((string offender, string owner) in waived)
                rows.Add(new TheoryDataRow<string, string>(rule, offender) { Skip = $"waived to {owner}" });
        // The goal state of this file is empty, but a [Theory] with no data is a harness failure (MTP: "No data found"),
        // not the "nothing outstanding" this file means when it is empty: one synthetic, always-skipped row keeps the
        // theory a theory without claiming a real offender exists.
        if (rows.Count == 0) rows.Add(new TheoryDataRow<string, string>("(none)", "(none)") { Skip = "no outstanding waivers" });
        return rows;
    }
}
