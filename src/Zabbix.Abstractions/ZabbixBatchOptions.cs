// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.ComponentModel.DataAnnotations;

namespace Community.Zabbix;

/// <summary>
/// How a call over several objects is split: <c>CreateAsync</c>, <c>UpdateAsync</c> and <c>DeleteAsync</c> of a list,
/// the other calls that take a list of ids, and every action of a typed query (<c>DeleteAsync</c>, <c>UpdateAsync</c>,
/// <c>MassAddAsync</c>, <c>MassRemoveAsync</c>, <c>AcknowledgeAsync</c> and the user actions).
/// </summary>
/// <remarks>
/// <para>Unless <see cref="BatchSize"/> is set, a call sends every object at once, and Zabbix applies it to all of them
/// or, when it refuses one, to none. With a batch size, the objects go in calls of at most that many, one after another
/// in the order given; a batch Zabbix refuses is refused whole, and the batches answered before it stay done.
/// <c>BatchSize = 1</c> sends one object a call.</para>
/// <para>A run of batches that fails throws <see cref="ZabbixBatchException"/>, which names what succeeded, what failed
/// and what wasn't sent. Set the client's default in <see cref="ZabbixClientOptions.Batch"/> (or the builder's
/// <c>WithBatchSize</c>), a query's with <c>WithBatchSize</c> or <c>WithBatchOptions</c>, and one call's with the
/// overload that takes these options or a lambda over them.</para>
/// </remarks>
public sealed class ZabbixBatchOptions
{
    /// <summary>Initializes the options without progress tracking.</summary>
    public ZabbixBatchOptions()
    {
    }

    /// <summary>Initializes the options for a list operation with optional progress tracking.</summary>
    /// <param name="progress">The counters to update as parts settle. Use a fresh instance per operation.</param>
    public ZabbixBatchOptions(ZabbixBatchProgress? progress) => Progress = progress;

    /// <summary>
    /// The most objects one call sends; <see langword="null"/>, the default, sends them all in one call. 1 sends one object
    /// a call, each after the last one answered.
    /// </summary>
    [Range(1, int.MaxValue)]
    public int? BatchSize { get; set; }

    /// <summary>
    /// The most batches in flight at once; 1, the default, sends each after the last one answered, as
    /// <see cref="System.Threading.Tasks.ParallelOptions.MaxDegreeOfParallelism"/> bounds a parallel loop. Only a
    /// <see cref="BatchSize"/> splits a call into batches, so without one this changes nothing. Batches in flight together reach the
    /// server in no set order: use it where the objects don't depend on each other.
    /// </summary>
    [Range(1, int.MaxValue)]
    public int MaxDegreeOfParallelism { get; set; } = 1;

    /// <summary>
    /// What the run does after the server refuses a batch: <see cref="ZabbixBatchFailurePolicy.Stop"/>, the default, fails
    /// the batch whole and starts no batch after it (those already in flight finish, so what they did is known);
    /// <see cref="ZabbixBatchFailurePolicy.Continue"/> goes on; <see cref="ZabbixBatchFailurePolicy.Bisect"/> and
    /// <see cref="ZabbixBatchFailurePolicy.RetryIndividually"/> send the batch again in parts, so only the objects the server
    /// refuses fail. Any failure throws <see cref="ZabbixBatchException"/> at the run's end.
    /// </summary>
    [EnumDataType(typeof(ZabbixBatchFailurePolicy))]
    public ZabbixBatchFailurePolicy FailurePolicy { get; set; }

    internal ZabbixBatchProgress? Progress { get; }

    /// <summary>A copy, for a caller's lambda to change without touching the options it started from.</summary>
    /// <returns>The copy.</returns>
    internal ZabbixBatchOptions Clone() => new(Progress) { BatchSize = BatchSize, MaxDegreeOfParallelism = MaxDegreeOfParallelism, FailurePolicy = FailurePolicy };

    /// <summary>The options <paramref name="configure"/> makes of a copy of <paramref name="defaults"/>.</summary>
    /// <param name="defaults">The options to start from; <see langword="null"/> for one call and stop at the first failure.</param>
    /// <param name="configure">Changes the copy.</param>
    /// <returns>The changed copy.</returns>
    internal static ZabbixBatchOptions From(ZabbixBatchOptions? defaults, Action<ZabbixBatchOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        ZabbixBatchOptions options = defaults?.Clone() ?? new();
        configure(options);
        return options;
    }
}

/// <summary>Validates <see cref="ZabbixBatchOptions"/> inside the client's options (<see cref="ZabbixClientOptions.Batch"/>).</summary>
[Microsoft.Extensions.Options.OptionsValidator]
internal sealed partial class ZabbixBatchOptionsValidator : Microsoft.Extensions.Options.IValidateOptions<ZabbixBatchOptions>;
