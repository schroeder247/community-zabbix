// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;
using Polly;
using Polly.DependencyInjection;

namespace Community.Zabbix;

/// <summary>
/// Represents the resilience pipelines of a component that connects to a server, one for each
/// <see cref="ZabbixConnectionRole"/>: what <c>ConfigureResilience</c> sets, and what a component's options hold as their
/// <c>Resilience</c>. Each component reads the roles it uses: the wire client <see cref="Request"/>, the push agent
/// <see cref="Upload"/>, the active agent and the active proxy <see cref="Config"/> and <see cref="Upload"/>.
/// </summary>
/// <remarks>
/// <para>
/// <c>Bind</c> reads them from a component's section with Polly's own keys
/// (<c>"Resilience": { "Upload": { "Retry": { "MaxDelay": "00:01:00" } } }</c>), and they reload while the component runs, as
/// the API client's resilience handler does. A component built with its builder or registered in a container checks each
/// pipeline once when it's built, so a setting Polly refuses fails there.
/// </para>
/// <para>
/// Which outcomes a pipeline retries is decided first by the component's gate and then by its
/// <see cref="ZabbixPipelineOptions.Retry"/>'s <c>ShouldHandle</c>: a caller narrows the gate and never widens it. No gate
/// retries a cancellation.
/// </para>
/// </remarks>
public sealed class ZabbixResilienceOptions : IValidatableObject
{
    /// <summary>
    /// Gets or sets the pipeline of the wire client's calls: three retries, from 2 seconds with exponential backoff and jitter,
    /// within 30 seconds in all; a read from an agent gets at least what one read may take with the client's
    /// <see cref="ZabbixWireClientOptions.CheckTimeout"/> (the connect, the check's timeout and a second). The gate retries a request no node received, and a read the server may have received
    /// (<c>status.get</c>, <c>queue.get</c>, <c>zabbix.stats</c>, <c>expressions.evaluate</c>, an agent's item other than
    /// <c>system.run</c>); never a committed <c>sender data</c>, an agent's <c>system.run</c> the agent may have received, <c>alert.send</c>, <c>report.test</c>, <c>item.test</c> or a request it doesn't know,
    /// never the server's refusal, and never a TLS handshake either end refused (a certificate, a pin or a pre-shared key that
    /// doesn't match, an <see cref="System.Security.Authentication.AuthenticationException"/>), which no retry can change.
    /// </summary>
    [Required]
    public ZabbixPipelineOptions Request { get; set; } = ZabbixPipelineOptions.Create(maxRetryAttempts: 3, TimeSpan.FromSeconds(2), maxDelay: null, TimeSpan.FromSeconds(30));

    /// <summary>
    /// Gets or sets the pipeline of the active agent's <c>active checks</c> and the active proxy's <c>proxy config</c>: retried
    /// until it succeeds, from 2 to 60 seconds with exponential backoff and jitter, as Zabbix's agent backs off a failed
    /// refresh, with no total. The gate retries a failed exchange and the server's refusal (a host or a proxy it doesn't know).
    /// The cadence that asks again after a success is the component's own.
    /// </summary>
    [Required]
    public ZabbixPipelineOptions Config { get; set; } = ZabbixPipelineOptions.Create(int.MaxValue, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(60), totalTimeout: null);

    /// <summary>
    /// Gets or sets the pipeline of the push agent's <c>sender data</c>, the active agent's <c>agent data</c> and the active
    /// proxy's <c>proxy data</c>: retried until delivered, from 0.5 to 30 seconds with exponential backoff and jitter, with no
    /// total. The gate retries a failed exchange and a delivery its loop keeps (<c>Retried</c>, <c>Held</c>), a push agent's
    /// committed <c>sender data</c> included: the store promises at-least-once delivery. A batch the retries run out on is
    /// dropped and logged.
    /// </summary>
    [Required]
    public ZabbixPipelineOptions Upload { get; set; } = ZabbixPipelineOptions.Create(int.MaxValue, TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(30), totalTimeout: null);

    /// <summary>What <c>AddResilience</c> added, each run for every pipeline of the component, inside its retry; code only.</summary>
    internal List<Action<ResiliencePipelineBuilder, AddResiliencePipelineContext<ZabbixPipelineKey>>> Strategies { get; } = [];

    /// <summary>The pipeline of <paramref name="role"/>.</summary>
    /// <param name="role">The role.</param>
    /// <returns>Its options.</returns>
    internal ZabbixPipelineOptions For(ZabbixConnectionRole role) => role switch
    {
        ZabbixConnectionRole.Request => Request,
        ZabbixConnectionRole.Config => Config,
        ZabbixConnectionRole.Upload => Upload,
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, "The value is not a connection role."),
    };

    /// <summary>A copy that changes to these options don't reach: what a client built without a container keeps.</summary>
    /// <returns>The copy, with a copy of each pipeline.</returns>
    internal ZabbixResilienceOptions Clone()
    {
        // A missing pipeline is copied as the role's default, as the client copies a missing Connection.
        var copy = new ZabbixResilienceOptions();
        if (Request is not null) copy.Request = Request.Clone();
        if (Config is not null) copy.Config = Config.Clone();
        if (Upload is not null) copy.Upload = Upload.Clone();
        copy.Strategies.AddRange(Strategies);
        return copy;
    }

    /// <inheritdoc/>
    /// <remarks>Each pipeline is built once, so a setting Polly refuses fails here, with Polly's reason, named by its role.</remarks>
    IEnumerable<ValidationResult> IValidatableObject.Validate(ValidationContext validationContext)
    {
        foreach ((string role, ZabbixPipelineOptions? pipeline) in new[] { (nameof(Request), Request), (nameof(Config), Config), (nameof(Upload), Upload) })
        {
            if (pipeline is null) continue;                                                // [Required] says so
            foreach (ValidationResult failure in pipeline.Failures())
                yield return new ValidationResult($"{role}: {failure.ErrorMessage}", [.. failure.MemberNames.Select(member => $"{role}.{member}")]);
        }
    }
}

/// <summary>
/// The generated validator for <see cref="ZabbixResilienceOptions"/>, named by each component's
/// <c>[ValidateObjectMembers]</c> so the options generator does not synthesize a copy in each assembly.
/// </summary>
[OptionsValidator]
internal sealed partial class ZabbixResilienceOptionsValidator : IValidateOptions<ZabbixResilienceOptions>
{
}
