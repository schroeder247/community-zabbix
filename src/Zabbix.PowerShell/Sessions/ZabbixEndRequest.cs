// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Runtime.InteropServices;

namespace Community.Zabbix.PowerShell.Sessions;

/// <summary>
/// Whether the process was asked to end, as a runspace's <c>Wait-ZbxSession</c> commands see it: the signal a service
/// manager or a container runtime sends (<c>SIGTERM</c>, and <c>SIGHUP</c> and <c>SIGQUIT</c>). A wait takes the signal
/// for as long as it listens, since the signal would otherwise end the process under the sessions, and the request stays:
/// every later wait in the runspace finds it, stops its sessions and returns at once, so a script with several waits
/// ends on the one signal it gets.
/// </summary>
/// <remarks>
/// A signal that arrives while no wait listens is not taken, and the process ends as it would without the module.
/// <c>SIGINT</c> is not listened for: Ctrl+C is the host's, which stops the pipeline, and a wait stops its sessions on
/// that stop as well.
/// </remarks>
internal sealed class ZabbixEndRequest
{
    private readonly Lock _gate = new();
    private readonly List<Listener> _listeners = [];
    private volatile bool _requested;

    /// <summary>Whether a wait in this runspace took a signal to end the process.</summary>
    public bool IsRequested => _requested;

    /// <summary>
    /// Listens for the signals until the answer is disposed. A signal that arrives meanwhile is taken (the process does
    /// not end on it), <see cref="IsRequested"/> is set and <see cref="Listener.Requested"/> completes.
    /// </summary>
    /// <returns>The listener; dispose it when the wait ends.</returns>
    public Listener Listen()
    {
        var listener = new Listener(this);
        lock (_gate) _listeners.Add(listener);
        listener.Register();
        return listener;
    }

    /// <summary>Delivers <paramref name="context"/> to every listener, as the runtime delivers a signal: for a test, which cannot signal its own process.</summary>
    /// <param name="context">The signal; its <see cref="PosixSignalContext.Cancel"/> says afterwards whether a listener took it.</param>
    internal void Raise(PosixSignalContext context)
    {
        Listener[] listeners;
        lock (_gate) listeners = [.. _listeners];
        foreach (Listener listener in listeners) listener.OnSignal(context);
    }

    /// <summary>One wait's ear for the signals.</summary>
    internal sealed class Listener : IDisposable
    {
        private readonly ZabbixEndRequest _owner;
        private readonly TaskCompletionSource _requested = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly List<PosixSignalRegistration> _registrations = [];

        internal Listener(ZabbixEndRequest owner) => _owner = owner;

        /// <summary>Completes when a signal was taken while this listener listened.</summary>
        public Task Requested => _requested.Task;

        internal void Register()
        {
            // What ends a process from outside: a service manager's or a container runtime's SIGTERM, a closed terminal's
            // SIGHUP, and SIGQUIT.
            foreach (PosixSignal signal in (ReadOnlySpan<PosixSignal>)[PosixSignal.SIGTERM, PosixSignal.SIGHUP, PosixSignal.SIGQUIT])
                _registrations.Add(PosixSignalRegistration.Create(signal, OnSignal));
        }

        // Taken only while the wait still listens, and decided under the gate that ends the listening: a signal is either
        // taken and seen by the wait (IsRequested, which it reads after it stopped listening), or left to end the process.
        // Never taken and then lost.
        internal void OnSignal(PosixSignalContext context)
        {
            lock (_owner._gate)
            {
                if (!_owner._listeners.Contains(this)) return;
                _owner._requested = true;
                context.Cancel = true;
            }
            _requested.TrySetResult();
        }

        /// <summary>Stops listening: a signal from now on is not this wait's.</summary>
        public void Dispose()
        {
            lock (_owner._gate) _owner._listeners.Remove(this);
            foreach (PosixSignalRegistration registration in _registrations) registration.Dispose();
            _registrations.Clear();
        }
    }
}
