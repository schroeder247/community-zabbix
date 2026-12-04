// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Community.Zabbix;

/// <summary>
/// Adds the health of an API client to an application's health checks, as a library adds a check for what it connects to:
/// <c>services.AddHealthChecks().AddZabbixClient("prod")</c>. The check resolves the client <c>AddZabbixClient</c> registered
/// under the name when it runs. A web host maps the checks with <c>MapHealthChecks</c>, and an agent's <c>AddHealthChecks()</c>
/// (<c>Community.Zabbix.Agent</c>) sends or answers them as Zabbix items.
/// </summary>
/// <remarks>
/// The check answers from the client's own traffic: when a call ended in the last 30 seconds, the newest one decides.
/// A call that got no answer (a failed connection, a timeout, an open circuit, a reply that isn't the API's) reports the
/// registration's failure status, and so does a call the server refused for the client's credential
/// (<see cref="ZabbixApiErrorKind.NotAuthorized"/> or <see cref="ZabbixApiErrorKind.SessionTerminated"/>): the application
/// can't use the server with it. Any other answer, another refusal included, is healthy. When the client has been idle
/// longer, the check calls <c>apiinfo.version</c>, which takes no credential and prolongs no session, and its answer counts
/// as traffic, so checks closer together than that send one request.
/// </remarks>
public static class ZabbixClientHealthChecksBuilderExtensions
{
    /// <summary>
    /// Adds a check of the API client registered as <paramref name="clientName"/>: whether its server answers and takes its credential.
    /// </summary>
    /// <param name="builder">The application's health checks.</param>
    /// <param name="clientName">The client's name, as <c>AddZabbixClient</c> registered it; empty for the unnamed client.</param>
    /// <param name="name">The check's name; <c>zabbix-client</c>, or <c>zabbix-client-{clientName}</c> for a named client, when <see langword="null"/>.</param>
    /// <param name="failureStatus">What the check reports when the server doesn't answer or refuses the credential; <see cref="HealthStatus.Unhealthy"/> when <see langword="null"/>.</param>
    /// <param name="tags">The check's tags, to filter checks by; <c>zabbix</c> and <c>api</c> when <see langword="null"/>.</param>
    /// <param name="timeout">How long the check may take, its probe included; the health check service's default when <see langword="null"/>.</param>
    /// <returns>The health checks.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> or <paramref name="clientName"/> is <see langword="null"/>.</exception>
    public static IHealthChecksBuilder AddZabbixClient(this IHealthChecksBuilder builder, string clientName = "", string? name = null, HealthStatus? failureStatus = null,
        IEnumerable<string>? tags = null, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(clientName);
        return builder.Add(new HealthCheckRegistration(
            name ?? (clientName.Length == 0 ? "zabbix-client" : "zabbix-client-" + clientName),
            provider => new ZabbixClientHealthCheck(
                provider.GetRequiredKeyedService<ZabbixClient>(clientName),
                provider.GetRequiredKeyedService<ZabbixClientActivity>(clientName),
                provider.GetRequiredService<TimeProvider>()),
            failureStatus,
            tags ?? ["zabbix", "api"],
            timeout));
    }

    private sealed class ZabbixClientHealthCheck(ZabbixClient client, ZabbixClientActivity activity, TimeProvider time) : IHealthCheck
    {
        // How long the client's own last call speaks for it. Long enough that a check every few seconds costs a busy
        // client nothing; short enough that a server that went away shows within a usual probe interval.
        private static readonly TimeSpan s_activityWindow = TimeSpan.FromSeconds(30);

        public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(context);
            if (activity.Last is { } last && time.GetElapsedTime(last.Timestamp) < s_activityWindow)
                return Of(last, context, $"the client's last call, {Seconds(time.GetElapsedTime(last.Timestamp))} s ago");

            // The probe goes through the client's pipeline, so the transport records its outcome as it records any call's.
            try
            {
                await client.ApiInfo.GetVersionAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                return HealthCheckResult.Healthy("the server answered apiinfo.version");
            }
            catch (ZabbixApiException refused)
            {
                return HealthCheckResult.Healthy($"the server answered apiinfo.version with an error: {refused.Message}");
            }
            catch (Exception failure) when (failure is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                return new HealthCheckResult(context.Registration.FailureStatus, $"apiinfo.version got no answer: {failure.Message}", failure);
            }
        }

        // The refusal's kind is said and its message isn't: the server's words can echo the request.
        private static HealthCheckResult Of(ZabbixClientActivity.Outcome outcome, HealthCheckContext context, string which) => outcome switch
        {
            { Failure: { } failure } => new HealthCheckResult(context.Registration.FailureStatus, $"{which}, got no answer: {failure.Message}", failure),
            { Refusal.Kind: ZabbixApiErrorKind.NotAuthorized or ZabbixApiErrorKind.SessionTerminated } => new HealthCheckResult(context.Registration.FailureStatus,
                $"{which}, was refused for the client's credential ({outcome.Refusal.Kind})"),
            _ => HealthCheckResult.Healthy($"{which}, was answered"),
        };

        private static string Seconds(TimeSpan age) => age.TotalSeconds.ToString("0", CultureInfo.InvariantCulture);
    }
}
