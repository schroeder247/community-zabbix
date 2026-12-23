// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Frozen;
using System.Management.Automation;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// Says an SDK options-validation failure in the command's own words. A command builds the SDK's options from its
/// parameters, and when those options don't validate the SDK's message names option members (<c>Tls.PskIdentity</c>,
/// <c>ServerActive</c>), which a person at the shell never typed.
/// </summary>
/// <remarks>
/// <para>
/// The mapping is from members to parameters, never over the sentence's words. A failure says which members it is about:
/// the validators write <c>Member, Member: sentence</c>, the member names of their <c>ValidationResult</c>. Those members,
/// and the members of a nested options object among them (<c>Tls</c> brings <c>Tls.CertificateFile</c>), are the only
/// names the sentence is searched for, and each is written as the parameter that sets it: the one of its own name, the
/// family's shared renames here, or a command's own (<c>OptionParameters</c>). A member no parameter of the command sets
/// keeps the SDK's name, and a failure that names no member is the SDK's sentence as it is.
/// </para>
/// <para>
/// A rename says the same thing under another name. An option a parameter negates (<c>IncludeBundledItems</c> and
/// <c>-NoBundledItems</c>) is not one: a sentence about the option would say the opposite of the switch.
/// </para>
/// </remarks>
internal static partial class ZabbixOptionFailures
{
    /// <summary>The error id of an options failure written in parameter names.</summary>
    public const string ErrorId = "ZabbixParameterInvalid";

    /// <summary>No renames of a command's own.</summary>
    public static IReadOnlyDictionary<string, string> NoParameters { get; } = FrozenDictionary<string, string>.Empty;

    // An option member, by its name or its dotted path, and the parameter that sets it on every command that has that
    // parameter. The TLS words are Zabbix's configuration names on the options and PowerShell's nouns on the commands.
    private static readonly FrozenDictionary<string, string> s_shared = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Tls.Mode"] = "Tls",
        ["CertificateFile"] = "Certificate",
        ["KeyFile"] = "CertificateKey",
        ["CaFile"] = "CertificateAuthority",
        ["CrlFile"] = "CertificateRevocationList",
        ["PeerCertificateIssuer"] = "ServerIssuer",
        ["PeerCertificateSubject"] = "ServerSubject",
        ["AllowedPeers"] = "AllowedPeer",
        ["AllowedPsks"] = "AllowedPsk",
        ["KeyRules"] = "KeyRule",
        ["ServerActive"] = "Server",
        ["ConfigurationInterval"] = "RefreshInterval",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>
    /// <paramref name="failure"/> itself, unless it is, or was caused by, an <see cref="OptionsValidationException"/>: then a
    /// <see cref="ZabbixParameterException"/> whose message is the validation's failures with each member they are about
    /// written as <paramref name="command"/>'s parameter, and <paramref name="failure"/> inside.
    /// </summary>
    /// <param name="failure">What the operation threw.</param>
    /// <param name="command">The running command, whose parameters the message may name.</param>
    /// <param name="renames">The command's own renames, option member to parameter.</param>
    public static Exception InParameterNames(Exception failure, CommandInfo command, IReadOnlyDictionary<string, string> renames)
    {
        ArgumentNullException.ThrowIfNull(failure);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(renames);
        OptionsValidationException? validation = null;
        for (Exception? cause = failure; cause is not null && validation is null; cause = cause.InnerException) validation = cause as OptionsValidationException;
        if (validation is null) return failure;
        string text = string.Join(" ", validation.Failures.Select(one => Translate(one, validation.OptionsType, command, renames)));
        return new ZabbixParameterException(ErrorId, text, failure);
    }

    /// <summary>
    /// Writes the members one validation failure is about as the parameters of <paramref name="command"/> that set them.
    /// </summary>
    /// <param name="failure">One failure, as a validator wrote it: <c>Member, Member: sentence</c>, or a sentence alone.</param>
    /// <param name="optionsType">The options that failed, whose members the failure names.</param>
    /// <param name="command">The running command.</param>
    /// <param name="renames">The command's own renames, option member to parameter.</param>
    /// <returns>The failure in parameter names; <paramref name="failure"/> itself when it names no member.</returns>
    internal static string Translate(string failure, Type optionsType, CommandInfo command, IReadOnlyDictionary<string, string> renames)
    {
        if (!TrySplit(failure, out string[] members, out string sentence)) return failure;
        Dictionary<string, ParameterMetadata> parameters = command.Parameters;
        // Every name the sentence may use for what the failure is about, and the parameter each is.
        var named = new Dictionary<string, string>(StringComparer.Ordinal);
        var heading = new List<string>();
        foreach (string member in members)
        {
            (string path, Type? type) = Resolve(optionsType, member);
            string? parameter = ParameterOf(path, parameters, renames);
            if (parameter is not null) named[path] = parameter;
            string written = parameter is null ? member : "-" + parameter;
            if (!heading.Contains(written)) heading.Add(written);
            // A nested options object stands for its members, which the sentence names with or without its name before them.
            foreach (PropertyInfo nested in NestedMembers(type))
            {
                if (ParameterOf(path + "." + nested.Name, parameters, renames) is not { } inner) continue;
                named[path + "." + nested.Name] = inner;
                named.TryAdd(nested.Name, inner);
            }
        }
        string rewritten = MemberPath().Replace(sentence, match => named.TryGetValue(match.Value, out string? parameter) ? "-" + parameter : match.Value);
        return string.Join(", ", heading) + ": " + rewritten;
    }

    // The validators' form: the member names of a ValidationResult, joined, then the sentence. A nested object's validator
    // writes "Property <options name>.<member>" (ValidateOptionsResultBuilder).
    private static bool TrySplit(string failure, out string[] members, out string sentence)
    {
        members = [];
        sentence = failure;
        int colon = failure.IndexOf(": ", StringComparison.Ordinal);
        if (colon <= 0) return false;
        string head = failure[..colon];
        string[] names = (head.StartsWith(NestedHeading, StringComparison.Ordinal) ? head[NestedHeading.Length..] : head).Split(", ");
        if (!Array.TrueForAll(names, static name => MemberPath().Match(name) is { Success: true } whole && whole.Length == name.Length)) return false;
        members = names;
        sentence = failure[(colon + 2)..];
        return true;
    }

    private const string NestedHeading = "Property ";

    // The member's path and its type, found on the options that failed or on an options object they hold: a listener's
    // "Tls" fails a proxy's options, and a nested validator writes the options' own name first ("probe.Trapper" is
    // Trapper). A name that is no such property stands as it is, with no members of its own.
    private static (string Path, Type? Type) Resolve(Type optionsType, string member)
    {
        string[] segments = member.Split('.');
        for (int skipped = 0; skipped < segments.Length; skipped++)
        {
            if (TypeAt(optionsType, segments.AsSpan(skipped), depth: 0) is { } type) return (string.Join('.', segments[skipped..]), type);
        }
        return (member, null);
    }

    // The type the path of properties leads to from the holder, or from one of the options objects it holds.
    private static Type? TypeAt(Type holder, ReadOnlySpan<string> path, int depth)
    {
        Type? type = holder;
        int at = 0;
        for (; at < path.Length && type?.GetProperty(path[at], BindingFlags.Public | BindingFlags.Instance) is { } property; at++) type = property.PropertyType;
        if (at == path.Length) return type;
        if (depth == MostNesting) return null;
        foreach (PropertyInfo nested in NestedMembers(holder))
        {
            if (NestedMembers(nested.PropertyType).Length > 0 && TypeAt(nested.PropertyType, path, depth + 1) is { } found) return found;
        }
        return null;
    }

    // Options hold options (a proxy's trapper, a listener's TLS), two deep at most.
    private const int MostNesting = 2;

    // The members of an options object of the SDK's own; a string, a list or a framework type has none a sentence names.
    private static PropertyInfo[] NestedMembers(Type? type)
        => type is { IsClass: true, Namespace: { } space } && space.StartsWith("Community.Zabbix", StringComparison.Ordinal) && !typeof(System.Collections.IEnumerable).IsAssignableFrom(type)
            ? type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            : [];

    // The parameter of the command that sets the member, or null: the command's own rename, the family's, or the
    // parameter named as the member, by the member's path first and then its own name.
    private static string? ParameterOf(string path, Dictionary<string, ParameterMetadata> parameters, IReadOnlyDictionary<string, string> renames)
    {
        string name = path[(path.LastIndexOf('.') + 1)..];
        string parameter =
            renames.TryGetValue(path, out string? own) || renames.TryGetValue(name, out own) ? own
            : s_shared.TryGetValue(path, out string? shared) || s_shared.TryGetValue(name, out shared) ? shared
            : name;
        return parameters.ContainsKey(parameter) ? parameter : null;
    }

    // A member name or a dotted path of them (Tls.PskIdentity, Trapper.AllowedPeers) as a whole word: not part of a longer
    // word, a parameter already written with its dash, or a method (WithPsk(...)). It finds the words; which of them are
    // members is the failure's to say.
    [GeneratedRegex(@"(?<![\w.\-])(?:[A-Za-z_][A-Za-z0-9_]*\.)*[A-Za-z_][A-Za-z0-9_]*(?![\w(])")]
    private static partial Regex MemberPath();
}
