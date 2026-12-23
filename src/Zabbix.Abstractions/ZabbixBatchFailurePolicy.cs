// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>
/// What a run of batches does after the server refuses a batch (<see cref="ZabbixBatchOptions.FailurePolicy"/>). A Zabbix
/// call is one transaction, so a refused batch changed nothing, and the server seldom says which object it refused: only
/// its input validator names one, by position (<c>Invalid parameter "/3/name": …</c>, the first it found).
/// </summary>
/// <remarks>
/// <para><see cref="Stop"/>, the default, is the shape of EF Core's <c>SaveChanges</c> and of Elasticsearch's
/// <c>BulkAll</c> without <c>ContinueAfterDroppedDocuments</c>. <see cref="Bisect"/> is AWS Lambda's
/// <c>BisectBatchOnFunctionError</c>.</para>
/// <para><see cref="Bisect"/> and <see cref="RetryIndividually"/> send a batch again only when the server refused it for
/// what it carried: an object it doesn't know or the caller may not change, a validation or database refusal. A refusal of
/// the caller (the token, the role, a missing method) fails every call the same way, and a call the transport lost may
/// have been carried out, so neither is sent again. Where the validator names the object, only that one fails and the
/// rest go again together.</para>
/// </remarks>
public enum ZabbixBatchFailurePolicy
{
    /// <summary>The refused batch fails whole, and no batch starts after it; those in flight finish. The default.</summary>
    Stop,

    /// <summary>The refused batch fails whole, and the batches after it still run.</summary>
    Continue,

    /// <summary>
    /// The refused batch is halved, and each half sent again, down to the objects the server refuses: k bad objects among
    /// n cost about 2k·log2(n) calls. The batches after it still run.
    /// </summary>
    Bisect,

    /// <summary>
    /// Each object of the refused batch is sent again in a call of its own, so the objects the server refuses fail and the
    /// rest go: n calls for a batch of n. The batches after it still run.
    /// </summary>
    RetryIndividually,
}
