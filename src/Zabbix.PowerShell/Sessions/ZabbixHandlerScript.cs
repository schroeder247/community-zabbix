// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Management.Automation.Language;
using System.Text;

namespace Community.Zabbix.PowerShell.Sessions;

/// <summary>
/// A handler's scriptblock as a session's own runspace (<see cref="ZabbixScriptRunspace"/>) runs it: its text, the
/// values of its <c>$using:</c> expressions and the language mode of the session that gave it, all taken when the command
/// that received the scriptblock ran, on that command's pipeline thread.
/// </summary>
/// <remarks>
/// <para>
/// <c>$using:</c> works as it does in <c>ForEach-Object -Parallel</c> and <c>Start-ThreadJob</c>, the two other ways
/// PowerShell runs a scriptblock in a runspace of its own: each expression is read once, in the caller's scope, and the
/// handler sees that value on every call. The values travel as PowerShell's own <c>$using:</c> map, the
/// <c>--%</c> parameter keyed by the base64 of the expression's text (lower case for a plain variable), which is what
/// <c>ForEach-Object -Parallel</c> hands its runspaces (PowerShell's <c>PSTask</c>, <c>PsUtils.GetUsingExpressionKey</c>).
/// An expression inside a scriptblock nested in the handler belongs to that scriptblock (an <c>Invoke-Command</c> inside
/// the handler) and is left to it. A plain variable that isn't set is an error at registration, as
/// <c>ForEach-Object -Parallel</c> makes it, rather than a <see langword="null"/> the handler would answer with.
/// </para>
/// <para>
/// The handler runs in the language mode of the session that registered it: a scriptblock given in a
/// <c>ConstrainedLanguage</c> session (a JEA endpoint, an application-control policy) runs constrained, not in the
/// <c>FullLanguage</c> a new runspace starts in, so registering a handler is no way out of the mode.
/// </para>
/// </remarks>
internal sealed class ZabbixHandlerScript
{
    private ZabbixHandlerScript(string text, IReadOnlyDictionary<string, object?> usingValues, PSLanguageMode? languageMode)
    {
        Text = text;
        UsingValues = usingValues;
        LanguageMode = languageMode;
    }

    /// <summary>The scriptblock's text.</summary>
    public string Text { get; }

    /// <summary>The values of the scriptblock's own <c>$using:</c> expressions, keyed as PowerShell keys them.</summary>
    public IReadOnlyDictionary<string, object?> UsingValues { get; }

    /// <summary>The language mode the handler runs in; <see langword="null"/>, the runspace's own, for a script no session gave.</summary>
    public PSLanguageMode? LanguageMode { get; }

    /// <summary>The parameter name PowerShell reads a script's <c>$using:</c> values from.</summary>
    internal const string UsingParameter = "--%";

    /// <summary>
    /// Takes <paramref name="scriptBlock"/> as the session <paramref name="caller"/> gave it: its text, the values of its
    /// <c>$using:</c> expressions read in <paramref name="caller"/>'s scope, and <paramref name="caller"/>'s language mode.
    /// Call it on the caller's pipeline thread, from the command that received the scriptblock.
    /// </summary>
    /// <param name="scriptBlock">The handler's scriptblock.</param>
    /// <param name="caller">The session state of the command that received it (<see cref="PSCmdlet.SessionState"/>).</param>
    /// <returns>The script.</returns>
    /// <exception cref="ArgumentException">A <c>$using:</c> variable is not set in the caller's session.</exception>
    public static ZabbixHandlerScript Capture(ScriptBlock scriptBlock, SessionState caller)
    {
        ArgumentNullException.ThrowIfNull(scriptBlock);
        ArgumentNullException.ThrowIfNull(caller);
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (UsingExpressionAst usingAst in OwnUsingExpressions(scriptBlock.Ast))
        {
            string key = Key(usingAst);
            if (!values.ContainsKey(key)) values[key] = Read(usingAst, caller);
        }
        return new ZabbixHandlerScript(scriptBlock.ToString(), values, caller.LanguageMode);
    }

    /// <summary>A script from text alone: no <c>$using:</c> values, the runspace's own language mode.</summary>
    /// <param name="text">The script's text.</param>
    /// <returns>The script.</returns>
    public static ZabbixHandlerScript FromText(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        return new ZabbixHandlerScript(text, new Dictionary<string, object?>(), languageMode: null);
    }

    // The $using: expressions that belong to the scriptblock itself, not to a scriptblock nested in it.
    private static IEnumerable<UsingExpressionAst> OwnUsingExpressions(Ast root)
    {
        foreach (Ast found in root.FindAll(static ast => ast is UsingExpressionAst, searchNestedScriptBlocks: true))
        {
            bool own = true;
            for (Ast? parent = found.Parent; parent is not null && parent != root; parent = parent.Parent)
            {
                if (parent is ScriptBlockAst)
                {
                    own = false;
                    break;
                }
            }
            if (own) yield return (UsingExpressionAst)found;
        }
    }

    // PowerShell's key (PsUtils.GetUsingExpressionKey): the base64 of the UTF-16 text, lower case where the expression is a
    // plain variable, whose name is case-insensitive.
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase",
        Justification = "PowerShell's own key lower-cases the text; any other case would not be found.")]
    private static string Key(UsingExpressionAst usingAst)
    {
        string text = usingAst.ToString();
        if (usingAst.SubExpression is VariableExpressionAst) text = text.ToLowerInvariant();
        return Convert.ToBase64String(Encoding.Unicode.GetBytes(text));
    }

    private static object? Read(UsingExpressionAst usingAst, SessionState caller)
    {
        if (usingAst.SubExpression is VariableExpressionAst { VariablePath: { IsDriveQualified: false } path })
        {
            PSVariable? set = caller.PSVariable.Get(path.UserPath);
            return set is not null
                ? set.Value
                : throw new ArgumentException(
                    $"The value of the using variable '{usingAst}' can't be read because it is not set in the session that registers the handler.");
        }
        // A member or an index ($using:settings.Port, $using:hosts[0]), or a drive's ($using:env:PATH): read in the
        // caller's scope, and in its language mode, as the caller would read it. The unary comma keeps a collection one value.
        // The text names the variable as $using:name, which only a runspace given $using: values reads: it is read as ${name}.
        VariableExpressionAst variable = UsingExpressionAst.ExtractUsingVariable(usingAst);
        IScriptExtent whole = usingAst.SubExpression.Extent;
        int start = variable.Extent.StartOffset - whole.StartOffset;
        string text = string.Concat(whole.Text.AsSpan(0, start), "${" + variable.VariablePath.UserPath.Replace("}", "`}", StringComparison.Ordinal) + "}",
            whole.Text.AsSpan(start + variable.Extent.Text.Length));
        ScriptBlock read = ScriptBlock.Create(",(" + text + ")");
        System.Collections.ObjectModel.Collection<PSObject> result = caller.InvokeCommand.InvokeScript(caller, read);
        return result.Count == 0 ? null : result[0];
    }
}
