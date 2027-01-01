// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// One activity for the whole invocation. All counters and writes belong to the pipeline thread, except
/// for the latest snapshot a worker or a send can publish while the pipeline is waiting for it.
/// </summary>
internal sealed class ZabbixCommandProgress(TimeProvider clock, string command, Action<ProgressRecord> write, Func<bool> silent, Func<int> nextId) : IProgress<ZabbixSenderResponse>
{
    private const int Delay = 500;
    private const int Interval = 200;
    private int? _id;
    private long _last = clock.GetTimestamp();
    private bool _quiet;
    private long _inputs;
    private long _outputs;
    private long _targets;
    private long _succeeded;
    private long _failed;
    private long _notSent;
    private long _unconfirmed;
    private long _visited;
    private bool _visitingSeveral;
    private int? _total;
    private int _selected;
    private bool _waitingForWorker;
    private ZabbixBatchProgress? _pending;
    private ZabbixSenderResponse? _answered;

    internal bool EndOfInput { get; set; }
    internal bool MultipleSelections { get; set; }
    internal ZabbixBatchProgress? Pending => _pending;
    private Snapshot? _snapshot;

    private bool Multiple => _inputs > 1 || _outputs > 1 || _targets > 1 || _selected > 1 || _visitingSeveral || _visited > 1 || _total > 1 || Volatile.Read(ref _snapshot) is not null;

    internal void Input()
    {
        _inputs++;
        Tick();
    }

    internal void VisitRecord()
    {
        _visited++;
        Tick();
    }

    internal void Output()
    {
        _outputs++;
        Tick();
    }

    // A materialized selection indicates work even when resolution, filtering or ShouldProcess changes its size.
    internal void Select(int count) => _selected = Math.Max(_selected, count);

    internal IEnumerable<T> Visit<T>(IEnumerable<T> items, bool singleSelection)
    {
        if (items.TryGetNonEnumeratedCount(out int count))
        {
            Select(count);
            if (singleSelection) _total = count;
        }
        foreach (T item in items)
        {
            if (_visited == 1) _visitingSeveral = true;
            Tick();
            yield return item;
            VisitRecord();
        }
    }

    internal void BeginBatch(int count)
    {
        _targets += count;
        _pending = new ZabbixBatchProgress();
        Tick();
    }

    internal void Settle(long succeeded = 0, long failed = 0, long notSent = 0, long unconfirmed = 0)
    {
        // Replace the interim counts, never add a retry or a second count of the same part.
        long uncertain = Math.Min(_pending?.Unconfirmed ?? 0, failed);
        _pending = null;
        Volatile.Write(ref _answered, null);
        failed -= uncertain;
        unconfirmed += uncertain;
        _succeeded += succeeded;
        _failed += failed;
        _notSent += notSent;
        _unconfirmed += unconfirmed;
        Tick();
    }

    // The operation ended without an outcome for its targets: what the settled parts came to still stands, and the rest failed.
    internal void SettleFailure(int count)
    {
        long succeeded = Math.Min(Interim.Succeeded, count);
        Settle(succeeded, count - succeeded);
    }

    // The worker sees only this callback. Neither PowerShell nor a per-item queue is involved.
    internal Action<int, int> ObserveBatches()
    {
        _waitingForWorker = true;
        return (done, total) => Volatile.Write(ref _snapshot, new Snapshot(done, total));
    }

    // A send's counts so far, each report with the whole of them, from the thread that reads the answers.
    void IProgress<ZabbixSenderResponse>.Report(ZabbixSenderResponse value) => Volatile.Write(ref _answered, value);

    private (long Succeeded, long Failed) Interim => Volatile.Read(ref _answered) is { } answered
        ? (answered.Processed, answered.Failed)
        : (_pending?.Succeeded ?? 0, _pending?.Failed ?? 0);

    internal int WaitMilliseconds => !_quiet && (Multiple || _waitingForWorker)
        ? _id.HasValue || !Multiple ? Interval : (int)Math.Clamp(Delay - clock.GetElapsedTime(_last).TotalMilliseconds, 1, Interval)
        : Timeout.Infinite;

    internal void Tick()
    {
        if (_quiet || !Multiple) return;
        long now = clock.GetTimestamp();
        if (clock.GetElapsedTime(_last, now).TotalMilliseconds < (_id.HasValue ? Interval : Delay)) return;
        if (!_id.HasValue && silent())
        {
            _quiet = true;
            return;
        }
        _id ??= nextId();
        _last = now;
        Write(ProgressRecordType.Processing);
    }

    internal void Complete()
    {
        if (_id.HasValue) Write(ProgressRecordType.Completed);
    }

    private void Write(ProgressRecordType type)
    {
        List<string> status = [];
        if (_inputs > 0) status.Add($"Input records: {_inputs}");
        if (_selected > 1 && _targets == 0 && _total is null && _visited == 0) status.Add($"Selected: {_selected}");
        (long interimSucceeded, long interimFailed) = Interim;
        long succeeded = _succeeded + interimSucceeded;
        long failed = _failed + interimFailed;
        long unconfirmed = _unconfirmed + (_pending?.Unconfirmed ?? 0);
        if (_targets > 0)
        {
            status.Add($"Targets: {_targets}");
            status.Add($"Succeeded: {succeeded}");
            status.Add($"Failed: {failed}");
            status.Add($"Not sent: {_notSent}");
            if (unconfirmed > 0) status.Add($"Unconfirmed: {unconfirmed}");
        }
        Snapshot? snapshot = Volatile.Read(ref _snapshot);
        if (snapshot is not null) status.Add($"Batches: {snapshot.Done} of {snapshot.Total}");
        else if (_total.HasValue) status.Add($"Visited: {_visited} of {_total}");
        else if (_visited > 0) status.Add($"Visited: {_visited}");
        if (_outputs > 0) status.Add($"Output objects: {_outputs}");

        long done = snapshot?.Done ?? _visited;
        long? total = snapshot?.Total ?? _total;
        if (_targets > 0 && (_inputs == 0 || EndOfInput) && !MultipleSelections)
        {
            done = succeeded + failed + unconfirmed + _notSent;
            total = _targets;
        }
        write(new ProgressRecord(_id!.Value, command, string.Join(", ", status))
        {
            PercentComplete = total is > 0 ? (int)Math.Clamp(100d * done / total.Value, 0, type == ProgressRecordType.Completed ? 100 : 99) : -1,
            SecondsRemaining = -1,
            RecordType = type,
        });
    }

    private sealed record Snapshot(int Done, int Total);
}
