// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Polly;
using Polly.Registry;
using Polly.Telemetry;

namespace Community.Zabbix.Hosting;

/// <summary>
/// The resilience pipelines of one component, by role and destination: the container's, which <see cref="Register"/> added
/// with <c>AddResiliencePipeline</c>, or a registry of the component's own, which <see cref="Create"/> builds for a component
/// constructed without a container, from the same factory and with the same names. Each destination of a component gets
/// its own instance of a role's pipeline.
/// </summary>
internal sealed class ZabbixPipelines : IDisposable, IAsyncDisposable
{
    private readonly ResiliencePipelineProvider<ZabbixPipelineKey> _provider;
    private readonly ResiliencePipelineRegistry<ZabbixPipelineKey>? _owned;

    private ZabbixPipelines(ResiliencePipelineProvider<ZabbixPipelineKey> provider, ResiliencePipelineRegistry<ZabbixPipelineKey>? owned, Type component, string name)
    {
        _provider = provider;
        _owned = owned;
        Component = component;
        Name = name;
    }

    /// <summary>The component's type.</summary>
    public Type Component { get; }

    /// <summary>The component's name.</summary>
    public string Name { get; }

    /// <summary>The pipeline of <paramref name="role"/>, for the component's one destination or for <paramref name="destination"/>.</summary>
    /// <param name="role">The role.</param>
    /// <param name="destination">The destination as <c>ServerActive</c> spells it, when the component has several; <see langword="null"/> otherwise.</param>
    /// <returns>The pipeline, built at its first use and shared from then on.</returns>
    public ResiliencePipeline Get(ZabbixConnectionRole role, string? destination = null) => _provider.GetPipeline(new ZabbixPipelineKey(Component, Name, role, destination));

    /// <summary>The pipelines a container registered for the component.</summary>
    /// <param name="services">The container.</param>
    /// <param name="component">The component's type.</param>
    /// <param name="name">The component's name.</param>
    /// <returns>The component's pipelines; the container owns them.</returns>
    public static ZabbixPipelines FromContainer(IServiceProvider services, Type component, string name)
        => new(services.GetRequiredService<ResiliencePipelineProvider<ZabbixPipelineKey>>(), owned: null, component, name);

    /// <summary>
    /// The pipelines of a component constructed without a container, built from its options as a container builds them, on
    /// its logging and clock. The component owns them, and disposes them with itself. <c>AddResilience</c> is a builder's verb,
    /// so they add nothing it added.
    /// </summary>
    /// <param name="component">The component's type.</param>
    /// <param name="name">The component's name.</param>
    /// <param name="resilience">The component's resilience options, read once, here.</param>
    /// <param name="loggers">Where Polly logs; nowhere when <see langword="null"/>.</param>
    /// <param name="time">The clock the delays and the timeouts run on; the system's when <see langword="null"/>.</param>
    /// <param name="roles">The roles the component uses, each with its gate.</param>
    /// <returns>The component's pipelines.</returns>
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The registry is the returned instance's, which disposes it.")]
    public static ZabbixPipelines Create(Type component, string name, ZabbixResilienceOptions resilience, ILoggerFactory? loggers, TimeProvider? time, params ReadOnlySpan<ZabbixPipelineRole> roles)
    {
        TimeProvider clock = time ?? TimeProvider.System;
        var options = new ResiliencePipelineRegistryOptions<ZabbixPipelineKey> { BuilderFactory = () => new ResiliencePipelineBuilder { TimeProvider = clock } };
        SetNames(options);
        var registry = new ResiliencePipelineRegistry<ZabbixPipelineKey>(options);
        TelemetryOptions telemetry = ZabbixPipelineFactory.Telemetry(new TelemetryOptions { LoggerFactory = loggers ?? NullLoggerFactory.Instance });
        foreach (ZabbixPipelineRole role in roles)
        {
            ZabbixPipelineOptions pipeline = resilience.For(role.Role).Clone();
            ZabbixRetryGate gate = role.Gate;
            registry.TryAddBuilder(new ZabbixPipelineKey(component, name, role.Role), (builder, _) =>
            {
                builder.ConfigureTelemetry(telemetry);
                ZabbixPipelineFactory.Configure(builder, pipeline, gate);
            });
        }
        return new ZabbixPipelines(registry, registry, component, name);
    }

    /// <summary>
    /// Registers the component's pipelines with <c>AddResiliencePipeline</c>, one for each role it uses, keyed by the
    /// component's type, its name and the role, so they bring Polly's telemetry, the container's <see cref="TimeProvider"/> and
    /// reloads: each reads the component's named options, and is built again when they change. What <c>AddResilience</c> added
    /// goes inside each pipeline's retry. Call it once per component: its <c>AddZabbix…</c> does, with the component.
    /// </summary>
    /// <typeparam name="TOptions">The component's options.</typeparam>
    /// <param name="services">The container.</param>
    /// <param name="component">The component's type.</param>
    /// <param name="name">The component's name: its options' name.</param>
    /// <param name="resilience">Reads the resilience options from the component's options.</param>
    /// <param name="roles">The roles the component uses, each with its gate.</param>
    public static void Register<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] TOptions>(
        IServiceCollection services, Type component, string name, Func<TOptions, ZabbixResilienceOptions> resilience, params ReadOnlySpan<ZabbixPipelineRole> roles)
        where TOptions : class
    {
        services.AddResiliencePipelineRegistry<ZabbixPipelineKey>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IConfigureOptions<ResiliencePipelineRegistryOptions<ZabbixPipelineKey>>, ZabbixPipelineNaming>());
        foreach (ZabbixPipelineRole role in roles)
        {
            ZabbixConnectionRole connection = role.Role;
            ZabbixRetryGate gate = role.Gate;
            services.AddResiliencePipeline(new ZabbixPipelineKey(component, name, connection), (builder, context) =>
            {
                context.EnableReloads<TOptions>(name);
                ZabbixResilienceOptions options = resilience(context.GetOptions<TOptions>(name));
                builder.ConfigureTelemetry(ZabbixPipelineFactory.Telemetry(context.ServiceProvider.GetRequiredService<IOptions<TelemetryOptions>>().Value));
                ZabbixPipelineFactory.Configure(builder, options.For(connection), gate);
                foreach (Action<ResiliencePipelineBuilder, Polly.DependencyInjection.AddResiliencePipelineContext<ZabbixPipelineKey>> strategy in options.Strategies)
                    strategy(builder, context);
            });
        }
    }

    /// <summary>
    /// Names the telemetry of every pipeline the registry builds, and gives each destination its own instance: the builder
    /// is the component's, its name and its role, and the instance adds the destination.
    /// </summary>
    /// <param name="options">The registry's options.</param>
    internal static void SetNames(ResiliencePipelineRegistryOptions<ZabbixPipelineKey> options)
    {
        options.BuilderComparer = BuilderComparer.Instance;
        options.BuilderNameFormatter = static key =>
        {
            ZabbixPipelineKey.ThrowIfDefault(key);
            return key.Component.Name + "." + key.Role.ToString();
        };
        options.InstanceNameFormatter = static key =>
        {
            ZabbixPipelineKey.ThrowIfDefault(key);
            return key.Destination is null ? key.Name : key.Name + "[" + key.Destination + "]";
        };
    }

    /// <inheritdoc/>
    public void Dispose() => _owned?.Dispose();

    /// <inheritdoc/>
    public ValueTask DisposeAsync() => _owned?.DisposeAsync() ?? ValueTask.CompletedTask;

    /// <summary>One builder for every destination of a component's role: the key without its destination.</summary>
    private sealed class BuilderComparer : IEqualityComparer<ZabbixPipelineKey>
    {
        public static BuilderComparer Instance { get; } = new();

        public bool Equals(ZabbixPipelineKey x, ZabbixPipelineKey y)
            => x.Component == y.Component && string.Equals(x.Name, y.Name, StringComparison.Ordinal) && x.Role == y.Role;

        public int GetHashCode(ZabbixPipelineKey obj) => HashCode.Combine(obj.Component, obj.Name, obj.Role);
    }

    /// <summary>The registry's names, set once in a container however many components register their pipelines.</summary>
    private sealed class ZabbixPipelineNaming : IConfigureOptions<ResiliencePipelineRegistryOptions<ZabbixPipelineKey>>
    {
        public void Configure(ResiliencePipelineRegistryOptions<ZabbixPipelineKey> options) => SetNames(options);
    }
}
