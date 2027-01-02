// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace BlazorConsole.Management;

/// <summary>
/// The logging one agent or proxy gets: the application's own, with a copy of each event for its
/// page. Each has its own, so the page can show one's log without another's.
/// </summary>
public sealed class ActivityLoggerFactory(
    ILoggerFactory application,
    ComponentActivity activity) : ILoggerFactory
{
    public ILogger CreateLogger(string categoryName)
        => new ActivityLogger(application.CreateLogger(categoryName), activity);

    public void AddProvider(ILoggerProvider provider) => application.AddProvider(provider);

    public void Dispose()
    {
        // Nothing to release: the logging is the application's.
    }

    private sealed class ActivityLogger(ILogger application, ComponentActivity activity) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => application.BeginScope(state);

        public bool IsEnabled(LogLevel logLevel)
            => logLevel is >= LogLevel.Information and < LogLevel.None
                || application.IsEnabled(logLevel);

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            application.Log(logLevel, eventId, state, exception, formatter);
            if (logLevel is < LogLevel.Information or LogLevel.None)
                return;
            string message = formatter(state, exception);
            activity.Add(new ActivityLine(
                DateTimeOffset.UtcNow,
                logLevel,
                eventId.Id,
                exception is null ? message : $"{message} ({exception.Message})"));
        }
    }
}
