// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix;

namespace WindowsServices;

/// <summary>
/// Zabbix's remote command <c>restart-service &lt;name&gt;</c>, held to a list of services: what
/// the agent's <c>system.run</c> answers. It runs no shell and no process. It's portable, so every
/// system tests it, and <see cref="ServiceRestarter"/> does the restart on Windows.
/// </summary>
/// <remarks>
/// <para>Two gates. The agent's key rules allow exactly <c>system.run[restart-service
/// &lt;name&gt;,*]</c> for each service on the list (<see cref="KeyRules"/>), and the default rule
/// after them denies every other command. The handler then takes only that command, with a name on
/// the list, in Zabbix's <c>wait</c> mode (a script run by hand, which shows the outcome) or
/// <c>nowait</c> mode (an action's operation, which reads no result).</para>
/// <para>Bounded. A restart runs on its own <see cref="Budget"/>, never the check's deadline, so a
/// check that times out can't leave a service stopped. A service restarts once at a time, and not
/// again within <see cref="Cooldown"/>, so an action that repeats can't keep restarting it. Every
/// command, taken or refused, is audited with its key.</para>
/// </remarks>
internal sealed class RestartPolicy
{
    /// <summary>
    /// The command's first word. Zabbix sends a script's command as
    /// <c>system.run[&lt;command&gt;,&lt;mode&gt;]</c>.
    /// </summary>
    public const string Command = "restart-service";

    private readonly string[] _services;
    private readonly IServiceRestarter _restarter;
    private readonly TimeProvider _time;
    private readonly Action<string> _audit;
    private readonly Lock _gate = new();
    private readonly HashSet<string> _restarting = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTimeOffset> _lastStarted =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Takes the services this agent may restart, and what restarts them.</summary>
    /// <param name="services">The services' names, as the service control manager knows them
    /// (<c>Spooler</c>, not "Print Spooler").</param>
    /// <param name="restarter">What restarts a service.</param>
    /// <param name="time">The clock the cooldown runs on.</param>
    /// <param name="audit">Where each command, taken or refused, and each outcome is written, one
    /// line each.</param>
    /// <exception cref="ArgumentException">
    /// No service is named, or a name holds a character that could widen a rule or change the
    /// command: a wildcard, a comma, a bracket, a quote or a space.
    /// </exception>
    public RestartPolicy(
        IEnumerable<string> services,
        IServiceRestarter restarter,
        TimeProvider time,
        Action<string> audit)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(restarter);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(audit);
        _services = [.. services.Distinct(StringComparer.OrdinalIgnoreCase)];
        if (_services.Length == 0)
        {
            throw new ArgumentException(
                "Name at least one service. With none, leave system.run out, and Zabbix's default rule denies it.",
                nameof(services));
        }
        if (Array.Find(_services, service => !IsServiceName(service)) is { } bad)
        {
            throw new ArgumentException(
                $"'{bad}' isn't a service name this agent restarts: use letters, digits, '_', '-', '.' and '$'.",
                nameof(services));
        }
        _restarter = restarter;
        _time = time;
        _audit = audit;
    }

    /// <summary>
    /// How long a restart may take, stop and start together: its own budget, never the check's
    /// deadline.
    /// </summary>
    public static TimeSpan Budget { get; } = TimeSpan.FromSeconds(60);

    /// <summary>How long after a restart of a service starts before it may restart again.</summary>
    public static TimeSpan Cooldown { get; } = TimeSpan.FromMinutes(5);

    /// <summary>The services this agent may restart.</summary>
    public IReadOnlyList<string> Services => _services;

    /// <summary>
    /// The first gate, as Zabbix's agent configuration writes it: one exact <c>AllowKey</c> line
    /// per service.
    /// </summary>
    public IReadOnlyList<string> KeyRules
        => [.. _services.Select(service => $"AllowKey=system.run[{Command} {service},*]")];

    /// <summary>
    /// Reads the services from a list such as <c>Spooler,W3SVC</c>. A list that names none gives no
    /// policy: the agent then gets no <c>system.run</c> handler and no rule, and Zabbix's default
    /// rule denies every command.
    /// </summary>
    /// <returns>The policy, or <see langword="null"/> when the list names no service.</returns>
    public static RestartPolicy? FromList(
        string? list,
        IServiceRestarter restarter,
        TimeProvider time,
        Action<string> audit)
    {
        string[] services = (list ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return services.Length == 0 ? null : new RestartPolicy(services, restarter, time, audit);
    }

    /// <summary>
    /// Answers <c>system.run[restart-service &lt;name&gt;,&lt;mode&gt;]</c>. In <c>nowait</c> mode
    /// the answer is <c>1</c> at once, and the restart goes on alone. In <c>wait</c> mode the
    /// answer is the outcome. If the check's deadline comes first, the restart still goes on, and
    /// the audit has its outcome.
    /// </summary>
    public async ValueTask<ZabbixAgentAnswer> AnswerAsync(
        ZabbixItemKey key,
        CancellationToken cancellationToken)
    {
        string? refusal = Read(key, out string service, out bool wait) ?? Reserve(service);
        if (refusal is not null)
        {
            _audit($"refused {key}: {refusal}");
            return ZabbixAgentAnswer.NotSupported(key, refusal);
        }

        _audit($"accepted {key}");
        Task<ZabbixAgentAnswer> restart = RestartAsync(key, service);
        if (!wait)
            return ZabbixAgentAnswer.Supported(key, "1");
        return await restart.WaitAsync(cancellationToken);
    }

    // The second gate, the grammar, exactly: restart-service and one name on the list, then wait,
    // nowait or nothing.
    private string? Read(ZabbixItemKey key, out string service, out bool wait)
    {
        service = string.Empty;
        wait = true;
        IReadOnlyList<string> parameters = key.Parameters;
        if (key.Name != "system.run" || parameters.Count is 0 or > 2)
            return OnlyListed();
        string mode = parameters.Count == 2 ? parameters[1] : string.Empty;
        if (mode is not ("" or "wait" or "nowait"))
            return "The mode is wait or nowait.";
        wait = mode != "nowait";
        string command = parameters[0];
        if (!command.StartsWith(Command + " ", StringComparison.Ordinal))
            return OnlyListed();
        string name = command[(Command.Length + 1)..];
        string? listed = Array.Find(
            _services,
            entry => string.Equals(entry, name, StringComparison.OrdinalIgnoreCase));
        if (listed is null)
            return OnlyListed();
        service = listed;
        return null;
    }

    // Taken under the lock, so two commands at once can't both pass: one restart of a service at a
    // time, and none within the cooldown of the last one that started.
    private string? Reserve(string service)
    {
        DateTimeOffset now = _time.GetUtcNow();
        lock (_gate)
        {
            if (_restarting.Contains(service))
                return $"{service} is restarting already.";
            if (_lastStarted.TryGetValue(service, out DateTimeOffset last) && now - last < Cooldown)
                return $"{service} last restarted at {last:u}; it may restart again from {last + Cooldown:u}.";
            _restarting.Add(service);
            _lastStarted[service] = now;
            return null;
        }
    }

    // The outcome is audited once the service is free again, so its line says another restart may
    // follow.
    private async Task<ZabbixAgentAnswer> RestartAsync(ZabbixItemKey key, string service)
    {
        ZabbixAgentAnswer answer;
        try
        {
            answer = ZabbixAgentAnswer.Supported(
                key,
                await _restarter.RestartAsync(service, Budget));
        }
        catch (Exception failure) when (failure is not OutOfMemoryException)
        {
            // Whatever the restart threw is its outcome: a nowait restart runs alone, so an
            // exception left to escape would be audited nowhere.
            answer = ZabbixAgentAnswer.NotSupported(key, failure.Message);
        }
        finally
        {
            lock (_gate) _restarting.Remove(service);
        }

        _audit($"{key}: {answer.Value ?? answer.Error}");
        return answer;
    }

    private string OnlyListed() => $"This agent restarts only {string.Join(", ", _services)}.";

    // A service name the rules and the grammar take as it is: no wildcard, comma, bracket, quote or
    // space, which could widen an AllowKey line or split the key's parameters; and no longer than
    // the service control manager's 256 characters.
    private static bool IsServiceName(string name)
        => name.Length is > 0 and <= 256
            && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.' or '$');
}

/// <summary>
/// What restarts a service: <see cref="ServiceRestarter"/> on Windows, a fake in the tests.
/// </summary>
internal interface IServiceRestarter
{
    /// <summary>
    /// Restarts <paramref name="service"/> within <paramref name="budget"/>, and says how it went.
    /// </summary>
    /// <param name="service">The service's name.</param>
    /// <param name="budget">How long the stop and the start may take together.</param>
    /// <returns>The outcome, in one line.</returns>
    /// <exception cref="InvalidOperationException">The service didn't restart: why, in one
    /// line.</exception>
    Task<string> RestartAsync(string service, TimeSpan budget);
}
