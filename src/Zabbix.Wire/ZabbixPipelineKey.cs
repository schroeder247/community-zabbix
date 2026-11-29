// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>
/// Identifies one of a component's resilience pipelines: the key <c>AddResiliencePipeline</c> registers it under, which a
/// <c>ResiliencePipelineProvider&lt;ZabbixPipelineKey&gt;</c> returns it by, and which an <c>AddResilience</c> callback reads
/// from its context. A pipeline belongs to a component's type, its name and the role of the connection, and each of an
/// agent's destinations has its own.
/// </summary>
/// <remarks>
/// The pipeline's telemetry is named after its key: <c>pipeline.name</c> is the component's type and the role
/// (<c>ZabbixActiveAgent.Upload</c>), and <c>pipeline.instance</c> the component's name, with the destination when the
/// component has several (<c>web-01[zbx-1;zbx-2]</c>).
/// </remarks>
public readonly record struct ZabbixPipelineKey
{
    /// <summary>Initializes the key of a component's pipeline for a role, for a component with one destination.</summary>
    /// <param name="component">The component's type: <c>typeof(ZabbixActiveAgent)</c>.</param>
    /// <param name="name">The component's name: its options' name, and the key it's registered under.</param>
    /// <param name="role">What the connection is for.</param>
    /// <exception cref="ArgumentNullException"><paramref name="component"/> or <paramref name="name"/> is <see langword="null"/>.</exception>
    public ZabbixPipelineKey(Type component, string name, ZabbixConnectionRole role)
        : this(component, name, role, destination: null)
    {
    }

    /// <summary>Initializes the key of one destination's pipeline for a role.</summary>
    /// <param name="component">The component's type: <c>typeof(ZabbixActiveAgent)</c>.</param>
    /// <param name="name">The component's name: its options' name, and the key it's registered under.</param>
    /// <param name="role">What the connection is for.</param>
    /// <param name="destination">
    /// The destination, as <c>ServerActive</c> spells it (<c>zbx-1:10051;zbx-2:10051</c>), when the component has several;
    /// <see langword="null"/> when it has one.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="component"/> or <paramref name="name"/> is <see langword="null"/>.</exception>
    public ZabbixPipelineKey(Type component, string name, ZabbixConnectionRole role, string? destination)
    {
        ArgumentNullException.ThrowIfNull(component);
        ArgumentNullException.ThrowIfNull(name);
        Component = component;
        Name = name;
        Role = role;
        Destination = destination;
    }

    /// <summary>Gets the component's type.</summary>
    public Type Component { get; }

    /// <summary>Gets the component's name.</summary>
    public string Name { get; }

    /// <summary>Gets what the connection is for.</summary>
    public ZabbixConnectionRole Role { get; }

    /// <summary>Gets the destination when the component has several; <see langword="null"/> when it has one.</summary>
    public string? Destination { get; }
}
