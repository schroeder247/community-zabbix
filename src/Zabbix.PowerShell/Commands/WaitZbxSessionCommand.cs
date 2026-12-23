// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using Community.Zabbix.PowerShell.Diagnostics;
using Community.Zabbix.PowerShell.Sessions;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Runs sessions in the foreground: waits until they have stopped, and stops them when the command is stopped or the process is asked to end.</para>
/// <para type="description">
/// A session (an agent, a proxy, a watch) lives in its PowerShell session and ends with it, so a script that only
/// starts one ends at once and takes the session with it. <c>Wait-ZbxSession</c> is the command such a script ends on:
/// it blocks while the sessions run and writes what they log at Warning or above as it happens. Without arguments it
/// waits for every session of the PowerShell session, of every kind and whichever module started it; <c>-Name</c> selects
/// by name, and sessions piped from a <c>Get-</c> command are waited for themselves.
/// </para>
/// <para type="description">
/// Ctrl+C (the host stops the pipeline) stops the sessions, each delivering what it still holds, before the command
/// passes the stop on. The signal a service manager or a container runtime sends to end the process (<c>SIGTERM</c>,
/// and <c>SIGHUP</c> and <c>SIGQUIT</c>) does the same and the command returns, so the script goes on to its end; from
/// then on every <c>Wait-ZbxSession</c> in the PowerShell session stops its sessions and returns at once. With
/// <c>-Timeout</c> the command returns when the time has passed and leaves the sessions running, as
/// <c>Wait-Job -Timeout</c> leaves its jobs.
/// </para>
/// </summary>
[Cmdlet(VerbsLifecycle.Wait, "ZbxSession", DefaultParameterSetName = ZabbixParameterSets.ByName)]
public sealed class WaitZbxSessionCommand : ZabbixCmdlet
{
    /// <summary>
    /// The sessions' names (the <c>-Name</c> each was started with), with wildcards, given or piped as text: every
    /// session that has the name, of whichever kind. Every session of the PowerShell session when omitted. A name
    /// without wildcards that no session has is an <c>ObjectNotFound</c> error; a pattern that matches none waits for
    /// nothing.
    /// </summary>
    [Parameter(Position = 0, ValueFromPipeline = true, ParameterSetName = ZabbixParameterSets.ByName)]
    [SupportsWildcards]
    [ValidateNotNullOrEmpty]
    [ZabbixAnySessionCompleter]
    public string[]? Name { get; set; }

    /// <summary>
    /// The sessions themselves, given or piped from <c>Get-ZbxActiveAgent</c>, <c>Get-ZbxPassiveAgent</c>,
    /// <c>Get-ZbxActiveProxy</c>, <c>Get-ZbxPassiveProxy</c> or <c>Start-ZbxWatch</c>, of any kinds together.
    /// </summary>
    [Parameter(Mandatory = true, ValueFromPipeline = true, ParameterSetName = ZabbixParameterSets.Pipeline)]
    [ValidateNotNullOrEmpty]
    public IZabbixSession[]? InputObject { get; set; }

    /// <summary>
    /// How long to wait at most: Zabbix's time suffix (<c>'5m'</c>), seconds or a time span; without it, until every
    /// session has stopped or the command is stopped. When it passes the command returns and the sessions keep running.
    /// </summary>
    [Parameter]
    [ZabbixDuration(MinimumSeconds = 1)]
    public TimeSpan? Timeout { get; set; }

    private readonly List<IZabbixSession> _sessions = [];
    private readonly Lock _stopGate = new();
    private Task? _stopping;

    /// <summary>How often the wait looks at its sessions and writes what they logged.</summary>
    internal static TimeSpan PollInterval { get; } = TimeSpan.FromMilliseconds(200);

    /// <summary>How long a stopped command waits for its sessions to stop: an agent or a proxy delivers what it holds within its own drain timeout, 30 seconds by default.</summary>
    internal static TimeSpan StopDeadline { get; } = TimeSpan.FromSeconds(45);

    /// <inheritdoc/>
    /// <remarks>Gathers: piped sessions are waited for together, at the end.</remarks>
    protected override void ProcessRecord()
    {
        foreach (IZabbixSession session in Selected())
            if (!_sessions.Contains(session)) _sessions.Add(session);
    }

    // The sessions this record selects: the piped ones that still run, or the running ones the names select.
    private IReadOnlyList<IZabbixSession> Selected()
    {
        IReadOnlyCollection<IZabbixSession> running = ZabbixContext.Sessions.All;
        if (InputObject is { } given) return [.. given.Where(session => running.Any(held => ReferenceEquals(held, session)))];
        IReadOnlyList<IZabbixSession> selected = ZabbixSessionNames.Select(running, Name, out IReadOnlyList<string> missing);
        foreach (string name in missing)
            WriteError(new ErrorRecord(new ItemNotFoundException($"no session is named '{name}'"), "ZabbixSessionNotFound", ErrorCategory.ObjectNotFound, name));
        return selected;
    }

    /// <inheritdoc/>
    protected override void EndProcessing()
    {
        if (_sessions.Count > 0) WaitFor([.. _sessions]);
    }

    // The wait itself. A stop of the pipeline is passed on as it came, once the sessions have stopped: it is the engine's
    // own word and no failure of this command.
    private void WaitFor(IZabbixSession[] sessions)
    {
        ZabbixSessions running = ZabbixContext.Sessions;
        ZabbixEndRequest end = ZabbixContext.EndRequest;
        TimeProvider time = ZabbixContext.Time;
        TimeSpan? timeout = Timeout;
        try
        {
            TryRun(async cancellationToken =>
            {
                using (ZabbixEndRequest.Listener listener = end.Listen())
                using (var wake = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                {
                    long started = time.GetTimestamp();
                    while (!end.IsRequested && sessions.Any(session => IsRunning(running, session)))
                    {
                        if (timeout is { } limit && time.GetElapsedTime(started) >= limit) break;
                        // What the sessions logged since the last look, on this command's streams, as it happens.
                        foreach (IZabbixLoggedSession logged in sessions.OfType<IZabbixLoggedSession>())
                            foreach (LogWrite pending in logged.Logs.TakePending()) ZabbixPipeline.Current?.Post(pending);
                        Task delay = Task.Delay(PollInterval, time, wake.Token);
                        if (await Task.WhenAny(delay, listener.Requested).ConfigureAwait(false) == delay) await delay.ConfigureAwait(false);
                    }
                    await wake.CancelAsync().ConfigureAwait(false);
                }
                // Read once the listener is gone: a signal is either taken, and seen here, or was never this wait's. The
                // process was asked to end, now or before this wait began: the sessions stop here, on the bridge.
                if (end.IsRequested) await StopOnceAsync(running, sessions).ConfigureAwait(false);
            }, sessions.Length == 1 ? sessions[0].Name : null);
        }
        catch (PipelineStoppedException)
        {
            // Stopped: the sessions end with the wait, and the engine gets its stop once they have.
            RunAfterStop(() => StopOnceAsync(running, sessions), StopDeadline);
            throw;
        }
        if (end.IsRequested) WriteVerbose($"The process was asked to end: stopped {sessions.Length} session(s).");
    }

    private static bool IsRunning(ZabbixSessions running, IZabbixSession session) => running.All.Any(held => ReferenceEquals(held, session));

    // One stop, whoever asks first: a signal and a stopped pipeline can meet, and each waits for the same stop.
    private Task StopOnceAsync(ZabbixSessions running, IZabbixSession[] sessions)
    {
        lock (_stopGate) return _stopping ??= StopAsync(running, sessions);
    }

    // Every session at once, each to its end: one that fails to stop does not keep the others running.
    private static async Task StopAsync(ZabbixSessions running, IZabbixSession[] sessions)
    {
        await Task.Yield();
        Task[] stops = [.. sessions.Where(running.Forget).Select(async session => await session.DisposeAsync().ConfigureAwait(false))];
        await Task.WhenAll(stops).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }
}
