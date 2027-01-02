// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace BlazorConsole.Management;

/// <summary>
/// The agents and proxies of this process. It starts them with the application, and makes one
/// change at a time.
/// </summary>
public sealed partial class ComponentManager(
    ComponentFactory factory,
    SettingsFile file,
    ILogger<ComponentManager> logger) : IHostedService, IDisposable
{
    private readonly SemaphoreSlim _turn = new(1, 1);
    private readonly ILogger _logger = logger;
    private volatile IReadOnlyList<ManagedComponent> _components = [];

    /// <summary>Gets the agents and proxies, by name.</summary>
    public IReadOnlyList<ManagedComponent> Components => _components;

    /// <summary>
    /// Gets why the settings weren't read. Nothing is saved over a file this application can't
    /// read.
    /// </summary>
    public string? Failure { get; private set; }

    /// <summary>Finds an agent or a proxy.</summary>
    /// <param name="kind">What it is.</param>
    /// <param name="name">Its name.</param>
    /// <returns>It, or <see langword="null"/> when there is none.</returns>
    public ManagedComponent? Find(ComponentKind kind, string name)
        => _components.FirstOrDefault(component => component.Settings.Kind == kind
            && component.Settings.Name == name);

    /// <summary>
    /// Starts those that are to run. One that can't start leaves the others and the page running.
    /// </summary>
    /// <param name="cancellationToken">Cancels the read of the settings.</param>
    /// <returns>A task that ends when each has started or failed to.</returns>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            _components = InOrder(
                (await file.ReadAsync(cancellationToken))
                    .Select(settings => new ManagedComponent(factory, settings)));
        }
        catch (Exception unreadable)
            when (unreadable is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Failure = unreadable.Message;
            LogUnread(unreadable.Message);
            return;
        }

        await Task.WhenAll(
            _components.Where(component => component.Settings.Runs).Select(async component =>
            {
                if (await component.ApplyAsync(component.Settings) is { } why)
                    LogNotStarted(component.Settings.Kind, component.Settings.Name, why);
            }));
    }

    /// <summary>Stops them all as the application stops. They run again when it starts.</summary>
    /// <param name="cancellationToken">Not used: each stop has a limit of its own.</param>
    /// <returns>A task that ends when they have stopped.</returns>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _turn.WaitAsync(CancellationToken.None);
        try
        {
            await Task.WhenAll(_components.Select(component => component.StopAsync()));
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <summary>Adds an agent or a proxy.</summary>
    /// <param name="settings">Its settings.</param>
    /// <returns>Why it was refused, or <see langword="null"/> when it's there.</returns>
    public Task<string?> AddAsync(ComponentSettings settings) => TakeTurnAsync(async () =>
    {
        if (Find(settings.Kind, settings.Name) is not null)
            return Taken(settings);
        var added = new ManagedComponent(factory, settings);
        if (await added.ApplyAsync(settings) is { } refused)
            return refused;
        _components = InOrder(_components.Append(added));
        return null;
    });

    /// <summary>Gives an agent or a proxy other settings, or starts or stops it.</summary>
    /// <param name="component">The agent or proxy.</param>
    /// <param name="settings">Its settings from now on.</param>
    /// <returns>Why they were refused, or <see langword="null"/> when they're in force.</returns>
    public Task<string?> ChangeAsync(ManagedComponent component, ComponentSettings settings)
        => TakeTurnAsync(async () =>
        {
            if (Find(settings.Kind, settings.Name) is { } other && other != component)
                return Taken(settings);
            if (await component.ApplyAsync(settings) is { } refused)
                return refused;
            _components = InOrder(_components);
            return null;
        });

    /// <summary>Stops an agent or a proxy, and forgets it.</summary>
    /// <param name="component">The agent or proxy.</param>
    /// <returns>Why the change wasn't saved, or <see langword="null"/>.</returns>
    public Task<string?> RemoveAsync(ManagedComponent component) => TakeTurnAsync(async () =>
    {
        await component.StopAsync();
        _components = [.. _components.Where(other => other != component)];
        return null;
    });

    /// <inheritdoc/>
    public void Dispose() => _turn.Dispose();

    private async Task<string?> TakeTurnAsync(Func<Task<string?>> change)
    {
        if (Failure is not null)
            return Failure;
        await _turn.WaitAsync();
        try
        {
            if (await change() is { } refused)
                return refused;
            await file.WriteAsync(_components.Select(component => component.Settings));
            return null;
        }
        catch (Exception unwritten) when (unwritten is IOException or UnauthorizedAccessException)
        {
            return $"The change is in force, but it wasn't saved: {unwritten.Message}";
        }
        finally
        {
            _turn.Release();
        }
    }

    // Two of one kind and name would report as one to the server, which would lose track of both.
    private static string Taken(ComponentSettings settings)
        => $"There is already one of this kind named {settings.Name}.";

    private static ManagedComponent[] InOrder(IEnumerable<ManagedComponent> components)
        =>
        [
            .. components
                .OrderBy(component => component.Settings.IsProxy)
                .ThenBy(
                    component => component.Settings.Name,
                    StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(component => component.Settings.Kind)
        ];

    [LoggerMessage(LogLevel.Error, "{Kind} {Name} didn't start: {Reason}")]
    private partial void LogNotStarted(ComponentKind kind, string name, string reason);

    [LoggerMessage(LogLevel.Error, "No agent or proxy was started: {Reason}")]
    private partial void LogUnread(string reason);
}
