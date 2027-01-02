// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

public partial class ZabbixEventClient
{
    // Every source and object an event can have (defines.inc.php: EVENT_SOURCE_*, EVENT_OBJECT_*), trigger events first,
    // as they are the most of them. event.get takes one of each per call and reads trigger events when told neither
    // (CEvent.php 8.0:57-58, 217-218), so an event of another source is found only by asking for its pair.
    private static readonly System.Collections.Immutable.ImmutableArray<(ZabbixEventSource Source, ZabbixEventObject Object)> s_kinds =
    [
        (ZabbixEventSource.Triggers, ZabbixEventObject.Trigger),
        (ZabbixEventSource.Internal, ZabbixEventObject.Item),
        (ZabbixEventSource.Internal, ZabbixEventObject.Trigger),
        (ZabbixEventSource.Internal, ZabbixEventObject.LowLevelDiscoveryRule),
        (ZabbixEventSource.Service, ZabbixEventObject.Service),
        (ZabbixEventSource.Discovery, ZabbixEventObject.DiscoveredHost),
        (ZabbixEventSource.Discovery, ZabbixEventObject.DiscoveredService),
        (ZabbixEventSource.Autoregistration, ZabbixEventObject.AutoregistrationHost),
    ];

    /// <summary><c>event.get</c> for the one event whose <c>eventid</c> is <paramref name="id"/>, of any source and object.</summary>
    /// <param name="id">The event's id.</param>
    /// <param name="cancellationToken">Cancels the calls.</param>
    /// <returns>The event, or <see langword="null"/> when the server has none with that id that the caller may read.</returns>
    /// <exception cref="ZabbixApiException">The server answered <c>event.get</c> with an error (<see cref="ZabbixApiException.Kind"/> classifies it).</exception>
    /// <exception cref="HttpRequestException">A request could not be sent, or the server answered with an HTTP failure status.</exception>
    /// <exception cref="TimeoutException">A reply did not arrive within the call's deadline (<see cref="ZabbixClientOptions.Timeouts"/>).</exception>
    /// <exception cref="InvalidDataException">A reply is not the API's answer to its request.</exception>
    /// <exception cref="System.Text.Json.JsonException">A result is not what the model reads.</exception>
    /// <remarks>
    /// <c>event.get</c> reads one source and one object per call, a trigger's when told neither, so this asks for each of
    /// the eight pairs in turn until one has the event: a trigger event costs one call, an internal event two to four, and
    /// an id no event has eight. When the source and object are known, the overload that takes them costs one call.
    /// </remarks>
    public virtual async Task<ZabbixEvent?> FindAsync(ZabbixEventId id, CancellationToken cancellationToken = default)
    {
        foreach ((ZabbixEventSource source, ZabbixEventObject kind) in s_kinds)
            if (await FindAsync(id, source, kind, cancellationToken).ConfigureAwait(false) is { } found) return found;
        return null;
    }

    /// <summary><c>event.get</c> for the one event whose <c>eventid</c> is <paramref name="id"/>, of the given source and object.</summary>
    /// <param name="id">The event's id.</param>
    /// <param name="source">What raised the event: a trigger, discovery, autoregistration, the server itself (internal) or a service.</param>
    /// <param name="objectType">What the event is about: for an internal event, an item, a trigger or a low-level discovery rule.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The event, or <see langword="null"/> when the server has none with that id, source and object that the caller may read.</returns>
    /// <exception cref="ZabbixApiException">The server answered <c>event.get</c> with an error (<see cref="ZabbixApiException.Kind"/> classifies it).</exception>
    /// <exception cref="HttpRequestException">The request could not be sent, or the server answered with an HTTP failure status.</exception>
    /// <exception cref="TimeoutException">The reply did not arrive within the call's deadline (<see cref="ZabbixClientOptions.Timeouts"/>).</exception>
    /// <exception cref="InvalidDataException">The reply is not the API's answer to this request.</exception>
    /// <exception cref="System.Text.Json.JsonException">The result is not what the model reads.</exception>
    public virtual async Task<ZabbixEvent?> FindAsync(ZabbixEventId id, ZabbixEventSource source, ZabbixEventObject objectType, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<ZabbixEvent> found = await ListAsync(new ZabbixEventGetParameters { EventIds = [id], Source = source, ObjectType = objectType }, cancellationToken).ConfigureAwait(false);
        return ZabbixLookup.Single(found);
    }

    /// <summary>Reads one event across all source and object pairs.</summary>
    /// <param name="id">The event's id.</param>
    /// <param name="cancellationToken">Cancels the calls.</param>
    /// <returns>The matching event.</returns>
    /// <exception cref="ZabbixNotFoundException">No matching event is visible.</exception>
    public virtual async Task<ZabbixEvent> GetAsync(ZabbixEventId id, CancellationToken cancellationToken = default)
        => await FindAsync(id, cancellationToken).ConfigureAwait(false) ?? throw ZabbixNotFoundException.ForId("event", id.Value);

    /// <summary>One <c>event</c>, by its id, of any source and object; no call is made until it's asked.</summary>
    /// <param name="id">The event's id.</param>
    /// <returns>The event's resource, which reads it as <see cref="FindAsync(ZabbixEventId, CancellationToken)"/> does.</returns>
    public virtual ZabbixObjectResource<ZabbixEvent, ZabbixEventId> ById(ZabbixEventId id) => new(id, "event", FindAsync);
}
