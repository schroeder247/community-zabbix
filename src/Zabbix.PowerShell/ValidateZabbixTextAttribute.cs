// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Collections;
using System.Globalization;
using System.Management.Automation;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// Checks a parameter's text against the Zabbix grammar <typeparamref name="T"/> reads, at binding: text outside it is the
/// engine's <c>ParameterArgumentValidationError</c>, which names the parameter and carries the SDK's own message, before
/// the command runs or calls the server. The allowed hosts, the one grammar Zabbix writes as a list, are read as the
/// comma-separated entries <see cref="ZabbixPeer.ParseList(string)"/> takes.
/// </summary>
/// <remarks>
/// It checks the text the parameter binds, after <see cref="ZabbixTextAttribute{T}"/> and the conversion to
/// <see cref="string"/>, so an unquoted <c>90d</c> is checked as the <c>90d</c> it was typed as; on a list parameter
/// (<c>Copy-ZbxItem -Key</c>), each element. An argument left out or given as <see langword="null"/> is not checked: the
/// field isn't sent.
/// </remarks>
/// <typeparam name="T">The SDK's type for the grammar.</typeparam>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
internal sealed class ValidateZabbixTextAttribute<T> : ValidateArgumentsAttribute
    where T : ISpanParsable<T>
{
    /// <inheritdoc/>
    protected override void Validate(object arguments, EngineIntrinsics engineIntrinsics)
    {
        switch (arguments is PSObject wrapped ? wrapped.BaseObject : arguments)
        {
            case string text:
                Check(text);
                break;
            case IEnumerable many:
                foreach (object? item in many)
                {
                    if ((item is PSObject element ? element.BaseObject : item) is string one) Check(one);
                }
                break;
        }
    }

    private static void Check(string text)
    {
        try
        {
            if (typeof(T) == typeof(ZabbixPeer)) _ = ZabbixPeer.ParseList(text);
            else if (!T.TryParse(text, CultureInfo.InvariantCulture, out _)) _ = T.Parse(text, CultureInfo.InvariantCulture);
        }
        catch (Exception failure) when (failure is FormatException or ArgumentException or OverflowException)
        {
            // A parser's own refusal, whichever it throws, is the parameter's validation error, never an unexpected one.
            throw new ValidationMetadataException(failure.Message, failure);
        }
    }
}
