// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Proxy;

/// <summary>
/// The ids one session's history goes to the server with. The server keeps, per session, the id of the last row of the
/// last <c>history data</c> it processed and drops every later row whose id is not above it, answering <c>success</c>
/// all the same (<c>process_history_data_by_itemids</c>, <c>src/libs/zbxdbwrap/proxy.c</c> 7.0:1247, 1269 and 1280-1293;
/// 8.0:1304, 1326 and 1337-1350). So a row whose id does not rise above every id the session has sent is lost without a
/// word: a provider's row numbered from the clock followed by the store's own small sequences, or two providers' rows with
/// one id.
/// </summary>
/// <remarks>
/// <para>A row keeps a rising id in the lower half of the positive range. The upper half is reserved for generated
/// ids so even a provider supplying <see cref="long.MaxValue"/> leaves room for subsequent values.</para>
/// <para>A page sent again before the server took a page keeps the ids it went with, so the server still drops what it
/// already processed: a page whose exchange failed after the server stored it, or the history of a refused page sent again
/// alone. The rows of the last page that carried history are remembered by value, with their ids, until the server answers
/// one with <c>success</c>. The rows at the head of a page that equal remembered ones go with the remembered ids, the
/// leased page the proxy sends again; every row after the first new value takes a new id, as a provider's page is asked for
/// anew each time. So the ids of a page's values always rise, and its last row's id, the one the server keeps, is below none
/// of them.</para>
/// <para>A row without a value, an agent's log position, goes at the head of a page and can join a page sent again, or have
/// moved on since. It takes a new id and the values behind it keep theirs: the server would store a value under a new id
/// twice, and takes a position as often as it comes.</para>
/// </remarks>
internal sealed class ZabbixProxyHistoryIds
{
    private const long MaxPreferredId = long.MaxValue / 2;
    private readonly Lock _gate = new();
    private long _last;                                                            // the highest id the session has sent
    private Dictionary<ZabbixProxyHistoryItem, long> _unsettled = [];              // the last page's rows and their ids, until one is taken

    /// <summary>
    /// The rows of a page as they go on the wire: the head the page shares with the one not yet taken with the ids it went
    /// with, then each row with its rising id up to <see cref="MaxPreferredId"/>, or else the next
    /// id. Remembers them until <see cref="Taken"/>.
    /// </summary>
    /// <param name="rows">The page's history, in the order it is sent.</param>
    /// <returns>The rows with their wire ids; <paramref name="rows"/> itself when every row keeps its own.</returns>
    public IReadOnlyList<ZabbixProxyHistoryItem> Assign(IReadOnlyList<ZabbixProxyHistoryItem> rows)
    {
        lock (_gate)
        {
            var sent = new Dictionary<ZabbixProxyHistoryItem, long>(rows.Count);
            ZabbixProxyHistoryItem[]? renumbered = null;
            bool resending = true;                                                 // still in the head the last page shares
            for (int i = 0; i < rows.Count; i++)
            {
                ZabbixProxyHistoryItem row = rows[i];
                if (!sent.TryGetValue(row, out long id) && !(resending && _unsettled.TryGetValue(row, out id)))
                {
                    if (row.Value is not null) resending = false;                  // a position is no value: those behind it are still the page's
                    id = row.Sequence > _last && row.Sequence <= MaxPreferredId ? row.Sequence : checked(_last + 1);
                    _last = id;
                }
                sent[row] = id;
                if (id == row.Sequence) continue;
                renumbered ??= [.. rows];
                renumbered[i] = row with { Sequence = id };
            }
            _unsettled = sent;
            return renumbered ?? rows;
        }
    }

    /// <summary>The server took a page that carried history: nothing sent before it is sent again with the ids it went with.</summary>
    public void Taken()
    {
        lock (_gate) _unsettled = [];
    }
}
