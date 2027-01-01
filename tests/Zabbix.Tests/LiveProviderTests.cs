// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text.Json;

namespace Community.Zabbix.Tests;

/// <summary>Opt-in checks for the disposable lab's history provider and mobile bridge.</summary>
public sealed class LiveProviderTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task Character_history_round_trips_through_Elasticsearch(string version)
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("ZABBIX_TEST_ELASTICSEARCH") == "1",
            "Configure Elasticsearch for str history and set ZABBIX_TEST_ELASTICSEARCH=1.");
        (_, ZabbixServerNode trapper) = LiveMatrix.RequireTrapper(version);
        await using LiveScope scope = LiveScope.Open(version, "elastic");
        const string Key = "zbxtest.elastic";
        LiveFixtures.LiveHost host = await LiveFixtures.HostAsync(scope, "str", [(Key, ZabbixItemValueType.Character)]);
        LiveFixtures.LiveItem item = host[Key];
        using var sender = new ZabbixSender([trapper]);
        DateTimeOffset time = DateTimeOffset.UtcNow.AddMinutes(-2);
        var values = Enumerable.Range(0, 12).Select(i =>
            new ZabbixValue(host.Host, Key, scope.Name("東京-" + i), time.AddSeconds(i))).ToArray();
        await LiveFixtures.SendWhenKnownAsync(sender, values);

        var parameters = new ZabbixHistoryGetParameters
        {
            ValueType = item.Type,
            ItemIds = [item.ItemId],
            Sort = [ZabbixHistoryRecordFields.Clock],
            Limit = 20
        };
        var rows = await LiveApi.EventuallyAsync<IReadOnlyList<ZabbixHistoryRecord>>(async () =>
        {
            var result = await scope.Server.History.ListAsync(parameters, Cancel);
            return result.Count >= values.Length ? result : null;
        }, "Elasticsearch to refresh the str index");
        Assert.Equal(values.Length, rows.Count);
        for (int i = 0; i < rows.Count; i++)
        {
            Assert.Equal(scope.Name("東京-" + i), rows[i].Value);
            Assert.Equal(time.AddSeconds(i), rows[i].Clock);
        }

        parameters.Limit = null;
        // The pinned 7.0.33 and 7.4.17 use _search even for countOutput. Its default page has only ten rows.
        if (version == "8.0")
        {
            Assert.Equal(values.Length, await scope.Server.History.CountAsync(parameters, Cancel));
        }
        else
        {
            var error = await Assert.ThrowsAsync<InvalidDataException>(() => scope.Server.History.CountAsync(parameters, Cancel));
            Assert.Contains("Elasticsearch", error.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task An_enrolled_device_can_be_found_and_offboarded()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("ZABBIX_TEST_MOBILE") == "1",
            "Configure a disposable 8.0 mobile bridge and set ZABBIX_TEST_MOBILE=1.");
        await using LiveScope scope = LiveScope.Open("8.0", "mobile");
        var devices = scope.Server.Devices;
        using var identity = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var encryption = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        ECPoint id = identity.ExportParameters(false).Q;
        ECPoint enc = encryption.ExportParameters(false).Q;
        ZabbixDeviceInitResult init = await devices.InitAsync(new ZabbixDeviceInitRequest(), Cancel);
        Assert.False(string.IsNullOrEmpty(init.Uuid));
        var offboard = new ZabbixDeviceOffboardRequest(init.Uuid);
        var get = new ZabbixDeviceGetParameters { Filter = { Uuid = [init.Uuid] } };
        try
        {
            Assert.False(string.IsNullOrEmpty(init.EnrollmentToken));
            Assert.False(string.IsNullOrEmpty(init.MobileEnrollmentToken));
            Assert.NotNull(init.BridgeAdapterEncryptionKey);
            using JsonDocument key = JsonDocument.Parse(init.BridgeAdapterEncryptionKey);
            Assert.Equal(JsonValueKind.Object, key.RootElement.ValueKind);
            var onboard = new ZabbixDeviceOnboardRequest(init.EnrollmentToken,
                new("P-256", "EC", scope.Name("id"), Base64Url.EncodeToString(id.X!), Base64Url.EncodeToString(id.Y!)),
                new("P-256", "EC", scope.Name("enc"), Base64Url.EncodeToString(enc.X!), Base64Url.EncodeToString(enc.Y!)),
                scope.Name("push"), scope.Name("phone"));
            ZabbixDeviceOnboardResult result = await devices.OnboardAsync(onboard, Cancel);
            Assert.False(string.IsNullOrEmpty(result.Token));
            ZabbixDevice device = Assert.Single(await devices.ListAsync(get, Cancel));
            Assert.Equal(onboard.Name, device.Name);
            Assert.Equal(ZabbixDeviceStatus.Activated, device.Status);
        }
        finally
        {
            Assert.Equal(init.Uuid, (await devices.OffboardAsync(offboard, CancellationToken.None)).Uuid);
        }
        Assert.Empty(await devices.ListAsync(get, Cancel));
    }
}
