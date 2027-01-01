// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Buffers;
using System.Text;
using System.Text.Unicode;

namespace Community.Zabbix;

/// <summary>The format strings the SDK's own formattable values take: the general one only, as Zabbix writes them.</summary>
internal static class ZabbixFormat
{
    /// <summary>Refuses a format other than the general one (none, <c>G</c> or <c>g</c>), as <see cref="IFormattable"/> asks.</summary>
    /// <param name="format">The format string a caller passed.</param>
    /// <param name="type">The value's type, for the message.</param>
    /// <exception cref="FormatException">The format is one the type does not know.</exception>
    public static void ThrowIfNotGeneral(ReadOnlySpan<char> format, string type)
    {
        if (format.IsEmpty || format is "G" or "g") return;
        throw new FormatException($"'{format}' is not a format a {type} knows; it takes only the general format (G).");
    }

    /// <summary>
    /// Refuses any format but the empty one, the one a value with a single spelling has: the text values' formatting
    /// interfaces take a format only because the interfaces do (ADR 0018 §1).
    /// </summary>
    /// <param name="format">The format string a caller passed.</param>
    /// <param name="type">The value's type, for the message.</param>
    /// <exception cref="FormatException">The format isn't empty.</exception>
    public static void ThrowIfNotEmpty(ReadOnlySpan<char> format, string type)
    {
        if (!format.IsEmpty) throw new FormatException($"'{format}' is not a format a {type} knows: it has one spelling, written with an empty format.");
    }

    /// <summary>Copies a value's text into a span of characters, writing nothing when it doesn't fit.</summary>
    /// <param name="text">The value's text.</param>
    /// <param name="destination">The span to write to.</param>
    /// <param name="charsWritten">The characters written: the text's length, or 0.</param>
    /// <returns>Whether the text fit.</returns>
    public static bool TryWrite(string text, Span<char> destination, out int charsWritten)
    {
        charsWritten = text.TryCopyTo(destination) ? text.Length : 0;
        return charsWritten == text.Length;
    }

    /// <summary>Writes a value's text as UTF-8, writing nothing when it doesn't fit.</summary>
    /// <param name="text">The value's text.</param>
    /// <param name="utf8Destination">The span to write to.</param>
    /// <param name="bytesWritten">The bytes written, or 0.</param>
    /// <returns>Whether the text fit.</returns>
    public static bool TryWriteUtf8(string text, Span<byte> utf8Destination, out int bytesWritten)
    {
        if (Encoding.UTF8.TryGetBytes(text, utf8Destination, out bytesWritten)) return true;
        bytesWritten = 0;
        return false;
    }

    // UTF-8 text no longer than this is decoded on the stack.
    private const int StackChars = 256;

    /// <summary>
    /// Reads UTF-8 text as the value its characters spell, through the value's own character parser: the grammar is
    /// written once, over characters, and the UTF-8 forms only decode. Text that isn't UTF-8 is no value.
    /// </summary>
    /// <typeparam name="T">The value's type.</typeparam>
    /// <param name="utf8Text">The text, as UTF-8.</param>
    /// <param name="throwOnFailure">Whether to throw the value's own <see cref="FormatException"/> rather than answer <see langword="false"/>.</param>
    /// <param name="result">The value, when the text is one.</param>
    /// <returns>Whether the text is a value.</returns>
    /// <exception cref="FormatException"><paramref name="throwOnFailure"/> is set and the text isn't a value.</exception>
    public static bool ParseUtf8<T>(ReadOnlySpan<byte> utf8Text, bool throwOnFailure, out T result)
        where T : struct, ISpanParsable<T>
    {
        // A key's parameters may carry a secret, so a rented buffer is cleared before it goes back.
        char[]? rented = null;
        Span<char> chars = utf8Text.Length <= StackChars ? stackalloc char[StackChars] : (rented = ArrayPool<char>.Shared.Rent(utf8Text.Length));
        try
        {
            if (Utf8.ToUtf16(utf8Text, chars, out _, out int written, replaceInvalidSequences: false) != OperationStatus.Done)
            {
                result = default;
                return throwOnFailure ? throw new FormatException($"The text is not UTF-8, so it is no {typeof(T).Name}.") : false;
            }
            if (!throwOnFailure) return T.TryParse(chars[..written], provider: null, out result);
            result = T.Parse(chars[..written], provider: null);
            return true;
        }
        finally
        {
            if (rented is not null) ArrayPool<char>.Shared.Return(rented, clearArray: true);
        }
    }
}
