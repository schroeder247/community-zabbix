// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.ComponentModel.DataAnnotations;
using System.Reflection;
using Community.Zabbix.Protocol;
using Community.Zabbix.Proxy;
using Microsoft.Extensions.Logging.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// Bounds and contracts that used to hold only on paper: a durable store whose backend breaks the append contract, a
/// proxy session of a length the server refuses, and a payload cap larger than a frame can be.
/// </summary>
public sealed class WireContractBoundsTests
{
    private static readonly TimeSpan Failsafe = TimeSpan.FromSeconds(10);

    /// <summary>A backend that answers one sequence too few for every batch while <see cref="ShortAnswers"/> is set.</summary>
    private sealed class ShortAnsweringStore(Microsoft.Extensions.Logging.ILoggerFactory? loggers = null) : ListBackedStore<int>(loggers: loggers)
    {
        public bool ShortAnswers { get; set; } = true;

        protected override async ValueTask<IReadOnlyList<long>> AppendAsync(IReadOnlyList<ZabbixStoreEntry<int>> records, CancellationToken cancellationToken)
        {
            IReadOnlyList<long> sequences = await base.AppendAsync(records, cancellationToken);
            return ShortAnswers ? [.. sequences.Skip(1)] : sequences;
        }
    }

    [Fact]
    public async Task A_backend_that_answers_the_wrong_number_of_sequences_fails_its_writers_is_logged_and_the_store_goes_on()
    {
        var logs = new FakeLogCollector();
        using var loggers = new SingleLoggerFactory(new FakeLogger(logs));
        await using var store = new ShortAnsweringStore(loggers);

        // The writer waits on the commit: it is told, rather than left waiting on a loop that ended.
        InvalidOperationException broken = await Assert.ThrowsAsync<InvalidOperationException>(
            () => store.WriteAsync(1, TestContext.Current.CancellationToken).AsTask().WaitAsync(Failsafe, TimeProvider.System, TestContext.Current.CancellationToken));

        Assert.Contains("0 sequence(s) for 1 record(s)", broken.Message, StringComparison.Ordinal);
        Assert.Contains(logs.GetSnapshot(), record => record.Id.Id == 2000 && record.Exception is InvalidOperationException);
        Assert.Equal(0, store.Count);                                                         // not held: nothing of the batch can be handed out

        store.ShortAnswers = false;                                                           // the loop is still there for the next write
        await store.WriteAsync(2, TestContext.Current.CancellationToken).AsTask().WaitAsync(Failsafe, TimeProvider.System, TestContext.Current.CancellationToken);
        Assert.Equal(1, store.Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0123456789abcdef")]
    [InlineData("0123456789abcdef0123456789abcdef0")]
    public void An_uplink_refuses_a_session_that_is_not_32_characters(string session)
    {
        var options = new ZabbixProxyUplinkOptions { Session = session };

        ArgumentException refused = Assert.Throws<ArgumentException>(() => new ZabbixProxyUplink((_, _) => default, "proxy-01", options, loggers: null, time: null, meters: null));

        Assert.Contains("32 characters", refused.Message, StringComparison.Ordinal);
        Assert.False(Validator.TryValidateObject(options, new ValidationContext(options), validationResults: null, validateAllProperties: true));
    }

    [Fact]
    public void An_uplink_takes_a_session_of_32_characters_and_makes_one_when_given_none()
    {
        var options = new ZabbixProxyUplinkOptions { Session = "0123456789abcdef0123456789abcdef" };

        Assert.Equal(options.Session, new ZabbixProxyUplink((_, _) => default, "proxy-01", options, loggers: null, time: null, meters: null).Session);
        Assert.Equal(32, new ZabbixProxyUplink((_, _) => default, "proxy-01").Session.Length);
        Assert.True(Validator.TryValidateObject(options, new ValidationContext(options), validationResults: null, validateAllProperties: true));
    }

    [Theory]
    [InlineData(typeof(ZabbixListenerOptions))]
    [InlineData(typeof(ZabbixConnectionOptions))]
    public void A_payload_cap_that_validates_is_one_a_frame_can_reach(Type options)
    {
        // A frame is read into one array: a cap above Array.MaxLength validated, and silently meant Array.MaxLength.
        RangeAttribute range = options.GetProperty("MaxPayloadBytes")!.GetCustomAttribute<RangeAttribute>()!;

        Assert.Equal(ZabbixHeader.MaxFramePayload, Array.MaxLength);
        Assert.Equal(ZabbixHeader.MaxFramePayload, Convert.ToInt64(range.Maximum, System.Globalization.CultureInfo.InvariantCulture));
        Assert.True(range.IsValid(ZabbixHeader.MaxFramePayload));
        Assert.False(range.IsValid(ZabbixHeader.MaxFramePayload + 1));
    }
}
