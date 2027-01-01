// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net.NetworkInformation;
using System.Reflection;
using Community.Zabbix.Items;

namespace Community.Zabbix.Tests;

/// <summary>
/// The typed catalogue of Zabbix's own keys: an entry's key text is what the server stores and what an agent is asked for,
/// and its type is the one the bundled items' answers parse as. The reflection tests hold every entry, so a key added to
/// the bundled items without an entry here, or an entry whose key nothing answers, fails.
/// </summary>
public sealed class ZabbixItemKeysTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>An entry's key, then the text Zabbix's agents know it by.</summary>
    public static TheoryData<string, string> Keys => new()
    {
        { ZabbixItemKeys.Agent.Ping.ToString(), "agent.ping" },
        { ZabbixItemKeys.Agent.Variant.ToString(), "agent.variant" },
        { ZabbixItemKeys.Agent.HostMetadata.ToString(), "agent.hostmetadata" },

        { ZabbixItemKeys.Host.Uname.ToString(), "system.uname" },
        { ZabbixItemKeys.Host.Uptime.ToString(), "system.uptime" },
        { ZabbixItemKeys.Host.BootTime.ToString(), "system.boottime" },
        { ZabbixItemKeys.Host.LocalTime.ToString(), "system.localtime" },
        { ZabbixItemKeys.Host.LocalTimeText.ToString(), "system.localtime[local]" },
        { ZabbixItemKeys.Host.Architecture.ToString(), "system.sw.arch" },
        { ZabbixItemKeys.Host.OSVersion.ToString(), "system.sw.os" },
        { ZabbixItemKeys.Host.OSShortVersion.ToString(), "system.sw.os[short]" },
        { ZabbixItemKeys.Host.OSName.ToString(), "system.sw.os[name]" },
        { ZabbixItemKeys.Host.OSDetails.ToString(), "system.sw.os.get" },
        { ZabbixItemKeys.Host.HostName().ToString(), "system.hostname" },
        { ZabbixItemKeys.Host.HostName(ZabbixHostNameKind.ShortHostName).ToString(), "system.hostname[shorthost]" },
        { ZabbixItemKeys.Host.HostName(ZabbixHostNameKind.FullyQualifiedName, lowercase: true).ToString(), "system.hostname[fqdn,lower]" },
        { ZabbixItemKeys.Host.HostName(ZabbixHostNameKind.Default, lowercase: true).ToString(), "system.hostname[,lower]" },

        { ZabbixItemKeys.Cpu.Count.ToString(), "system.cpu.num" },
        { ZabbixItemKeys.Cpu.ConfiguredCount.ToString(), "system.cpu.num[max]" },
        { ZabbixItemKeys.Cpu.Discovery.ToString(), "system.cpu.discovery" },
        { ZabbixItemKeys.Cpu.Load().ToString(), "system.cpu.load[all,avg1]" },
        { ZabbixItemKeys.Cpu.Load(ZabbixCpuLoadScope.PerProcessor).ToString(), "system.cpu.load[percpu,avg1]" },
        { ZabbixItemKeys.Cpu.Load(ZabbixCpuLoadScope.All, ZabbixAverageWindow.FiveMinutes).ToString(), "system.cpu.load[all,avg5]" },
        { ZabbixItemKeys.Cpu.Load(ZabbixCpuLoadScope.PerProcessor, ZabbixAverageWindow.FifteenMinutes).ToString(), "system.cpu.load[percpu,avg15]" },
        { ZabbixItemKeys.Cpu.UserPercent().ToString(), "system.cpu.util[,user]" },
        { ZabbixItemKeys.Cpu.SystemPercent(3).ToString(), "system.cpu.util[3,system]" },
        { ZabbixItemKeys.Cpu.IdlePercent(null, ZabbixAverageWindow.FiveMinutes).ToString(), "system.cpu.util[,idle,avg5]" },
        { ZabbixItemKeys.Cpu.GuestNicePercent(0, ZabbixAverageWindow.FifteenMinutes).ToString(), "system.cpu.util[0,guest_nice,avg15]" },
        { ZabbixItemKeys.Cpu.ContextSwitches.ToString(), "system.cpu.switches" },
        { ZabbixItemKeys.Cpu.Interrupts.ToString(), "system.cpu.intr" },
        { ZabbixItemKeys.Cpu.Description().ToString(), "system.hw.cpu" },
        { ZabbixItemKeys.Cpu.Vendor(1).ToString(), "system.hw.cpu[1,vendor]" },
        { ZabbixItemKeys.Cpu.MaxFrequencies.ToString(), "system.hw.cpu[,maxfreq]" },
        { ZabbixItemKeys.Cpu.CurrentFrequencyHertz(2).ToString(), "system.hw.cpu[2,curfreq]" },

        { ZabbixItemKeys.Memory.TotalBytes.ToString(), "vm.memory.size[total]" },
        { ZabbixItemKeys.Memory.AvailableBytes.ToString(), "vm.memory.size[available]" },
        { ZabbixItemKeys.Memory.AvailablePercent.ToString(), "vm.memory.size[pavailable]" },
        { ZabbixItemKeys.Memory.UsedPercent.ToString(), "vm.memory.size[pused]" },
        { ZabbixItemKeys.Memory.WiredBytes.ToString(), "vm.memory.size[wired]" },
        { ZabbixItemKeys.Memory.AnonymousBytes.ToString(), "vm.memory.size[anon]" },
        { ZabbixItemKeys.Memory.VirtualAvailablePercent.ToString(), "vm.vmemory.size[pavailable]" },

        { ZabbixItemKeys.Swap.FreeBytes.ToString(), "system.swap.size[,free]" },
        { ZabbixItemKeys.Swap.UsedPercent.ToString(), "system.swap.size[,pused]" },
        { ZabbixItemKeys.Swap.PagesIn.ToString(), "system.swap.in[,pages]" },
        { ZabbixItemKeys.Swap.OutSectors().ToString(), "system.swap.out[,sectors]" },
        { ZabbixItemKeys.Swap.InOperations("sda2").ToString(), "system.swap.in[sda2,count]" },

        { ZabbixItemKeys.Disk.Discovery.ToString(), "vfs.fs.discovery" },
        { ZabbixItemKeys.Disk.FileSystems.ToString(), "vfs.fs.get" },
        { ZabbixItemKeys.Disk.TotalBytes("/").ToString(), "vfs.fs.size[/,total]" },
        { ZabbixItemKeys.Disk.FreeBytes("/").ToString(), "vfs.fs.size[/,free]" },
        { ZabbixItemKeys.Disk.UsedBytes("/").ToString(), "vfs.fs.size[/,used]" },
        { ZabbixItemKeys.Disk.FreePercent("/").ToString(), "vfs.fs.size[/,pfree]" },
        { ZabbixItemKeys.Disk.UsedPercent("C:").ToString(), "vfs.fs.size[C:,pused]" },
        { ZabbixItemKeys.Disk.InodesFreePercent("/var").ToString(), "vfs.fs.inode[/var,pfree]" },
        { ZabbixItemKeys.Disk.InodesTotal("/var").ToString(), "vfs.fs.inode[/var,total]" },
        { ZabbixItemKeys.Disk.Devices(".*").ToString(), "vfs.dev.get[devices,.*]" },
        { ZabbixItemKeys.Disk.Disks(".*").ToString(), "vfs.dev.get[disks,.*]" },
        { ZabbixItemKeys.Disk.DiskStatistics(".*").ToString(), "vfs.dev.get[disk_stats,.*]" },
        { ZabbixItemKeys.Disk.DeviceStatistics(".*").ToString(), "vfs.dev.get[device_stats,.*]" },
        { ZabbixItemKeys.Network.InterfaceDetails(".*").ToString(), "net.if.get[.*]" },
        { ZabbixItemKeys.Disk.DeviceDiscovery.ToString(), "vfs.dev.discovery" },
        { ZabbixItemKeys.Disk.ReadSectorsPerSecond().ToString(), "vfs.dev.read[,sps]" },
        { ZabbixItemKeys.Disk.ReadOperationsPerSecond("sda", ZabbixAverageWindow.FiveMinutes).ToString(), "vfs.dev.read[sda,ops,avg5]" },
        { ZabbixItemKeys.Disk.WriteSectors("sda").ToString(), "vfs.dev.write[sda,sectors]" },
        { ZabbixItemKeys.Disk.WriteOperations().ToString(), "vfs.dev.write[,operations]" },

        { ZabbixItemKeys.File.Exists("/etc/passwd").ToString(), "vfs.file.exists[/etc/passwd]" },
        { ZabbixItemKeys.File.Exists("/p", ZabbixFileTypes.Directory).ToString(), "vfs.file.exists[/p,dir]" },
        { ZabbixItemKeys.File.Exists("/p", ZabbixFileTypes.File | ZabbixFileTypes.SymbolicLink).ToString(), "vfs.file.exists[/p,\"file,sym\"]" },
        { ZabbixItemKeys.File.Exists("/p", ZabbixFileTypes.None, ZabbixFileTypes.Device).ToString(), "vfs.file.exists[/p,,dev]" },
        { ZabbixItemKeys.File.Exists("/p", ZabbixFileTypes.All).ToString(), "vfs.file.exists[/p,all]" },
        { ZabbixItemKeys.File.SizeBytes("/p").ToString(), "vfs.file.size[/p,bytes]" },
        { ZabbixItemKeys.File.LineCount("/p").ToString(), "vfs.file.size[/p,lines]" },
        { ZabbixItemKeys.File.ModifiedTime("/p").ToString(), "vfs.file.time[/p,modify]" },
        { ZabbixItemKeys.File.ChangedTime("/p").ToString(), "vfs.file.time[/p,change]" },
        { ZabbixItemKeys.File.OwnerName("/p").ToString(), "vfs.file.owner[/p,user,name]" },
        { ZabbixItemKeys.File.GroupId("/p").ToString(), "vfs.file.owner[/p,group,id]" },
        { ZabbixItemKeys.File.Details("/p").ToString(), "vfs.file.get[/p]" },
        { ZabbixItemKeys.File.Contents("/p").ToString(), "vfs.file.contents[/p]" },
        { ZabbixItemKeys.File.Contents("/p", "UTF-16").ToString(), "vfs.file.contents[/p,UTF-16]" },
        { ZabbixItemKeys.File.FirstMatchingLine("/p", "^root").ToString(), "vfs.file.regexp[/p,^root]" },
        { ZabbixItemKeys.File.FirstMatchingLine("/p", "^(a|b),", null, 2, null, "\\1").ToString(), "vfs.file.regexp[/p,\"^(a|b),\",,2,,\\1]" },
        { ZabbixItemKeys.File.HasMatchingLine("/p", "[0-9]+", null, null, 9).ToString(), "vfs.file.regmatch[/p,\"[0-9]+\",,,9]" },
        { ZabbixItemKeys.File.Md5Sum("/p").ToString(), "vfs.file.md5sum[/p]" },
        { ZabbixItemKeys.File.Crc32Checksum("/p").ToString(), "vfs.file.cksum[/p,crc32]" },
        { ZabbixItemKeys.File.Sha256Checksum("/p").ToString(), "vfs.file.cksum[/p,sha256]" },
        { ZabbixItemKeys.File.Permissions("/p").ToString(), "vfs.file.permissions[/p]" },
        { ZabbixItemKeys.File.DirectoryEntryCount("/d").ToString(), "vfs.dir.count[/d]" },
        { ZabbixItemKeys.File.DirectoryEntryCount("/d", null, null, ZabbixFileTypes.File, ZabbixFileTypes.None, 1).ToString(), "vfs.dir.count[/d,,,file,,1]" },
        {
            ZabbixItemKeys.File.DirectoryEntries("/d", "a", "b", ZabbixFileTypes.Directory, ZabbixFileTypes.Fifo, 2, 10, 20, TimeSpan.FromMinutes(1), TimeSpan.FromHours(1), "c").ToString(),
            "vfs.dir.get[/d,a,b,dir,fifo,2,10,20,60,3600,c]"
        },
        { ZabbixItemKeys.File.DirectorySizeBytes("/d").ToString(), "vfs.dir.size[/d]" },
        { ZabbixItemKeys.File.DirectorySizeBytes("/d", null, null, 1).ToString(), "vfs.dir.size[/d,,,,1]" },
        { ZabbixItemKeys.File.DirectoryDiskBytes("/d").ToString(), "vfs.dir.size[/d,,,disk]" },

        { ZabbixItemKeys.Process.Count().ToString(), "proc.num" },
        { ZabbixItemKeys.Process.Count("nginx").ToString(), "proc.num[nginx]" },
        { ZabbixItemKeys.Process.Count(null, null, ZabbixProcessState.Running).ToString(), "proc.num[,,run]" },
        { ZabbixItemKeys.Process.Count("nginx", "www", ZabbixProcessState.All, "worker").ToString(), "proc.num[nginx,www,all,worker]" },
        { ZabbixItemKeys.Process.MemoryBytes().ToString(), "proc.mem" },
        { ZabbixItemKeys.Process.MemoryBytes(null, null, ZabbixProcessMemoryStatistic.Sum, null, ZabbixProcessMemoryType.ResidentSet).ToString(), "proc.mem[,,sum,,rss]" },
        { ZabbixItemKeys.Process.MemoryBytes("nginx", null, ZabbixProcessMemoryStatistic.Maximum).ToString(), "proc.mem[nginx,,max]" },
        { ZabbixItemKeys.Process.AverageMemoryBytes("nginx").ToString(), "proc.mem[nginx,,avg]" },
        { ZabbixItemKeys.Process.MemoryPercent().ToString(), "proc.mem[,,sum,,pmem]" },
        { ZabbixItemKeys.Process.AverageMemoryPercent("nginx").ToString(), "proc.mem[nginx,,avg,,pmem]" },
        { ZabbixItemKeys.Process.CpuPercent().ToString(), "proc.cpu.util" },
        { ZabbixItemKeys.Process.CpuPercent(null, null, ZabbixProcessCpuTime.Total, null, ZabbixAverageWindow.FiveMinutes).ToString(), "proc.cpu.util[,,total,,avg5]" },
        { ZabbixItemKeys.Process.CpuPercent("nginx", null, ZabbixProcessCpuTime.Privileged).ToString(), "proc.cpu.util[nginx,,system]" },
        { ZabbixItemKeys.Process.Details().ToString(), "proc.get" },
        { ZabbixItemKeys.Process.ThreadDetails().ToString(), "proc.get[,,,thread]" },
        { ZabbixItemKeys.Process.Summary("nginx").ToString(), "proc.get[nginx,,,summary]" },
        { ZabbixItemKeys.Process.Info("explorer.exe").ToString(), "proc_info[explorer.exe]" },
        { ZabbixItemKeys.Process.Info("explorer.exe", ZabbixProcessInfoCounter.WorkingSetKilobytes, ZabbixProcessInfoStatistic.Sum).ToString(), "proc_info[explorer.exe,wkset,sum]" },

        { ZabbixItemKeys.Kernel.MaxFiles.ToString(), "kernel.maxfiles" },
        { ZabbixItemKeys.Kernel.MaxProcesses.ToString(), "kernel.maxproc" },
        { ZabbixItemKeys.Kernel.OpenFiles.ToString(), "kernel.openfiles" },

        { ZabbixItemKeys.Network.InterfaceDiscovery.ToString(), "net.if.discovery" },
        { ZabbixItemKeys.Network.InterfaceList.ToString(), "net.if.list" },
        { ZabbixItemKeys.Network.BytesReceived("eth0").ToString(), "net.if.in[eth0]" },
        { ZabbixItemKeys.Network.MulticastReceived("eth0").ToString(), "net.if.in[eth0,multicast]" },
        { ZabbixItemKeys.Network.BytesSent("eth0").ToString(), "net.if.out[eth0]" },
        { ZabbixItemKeys.Network.SendCarrierErrors("eth0").ToString(), "net.if.out[eth0,carrier]" },
        { ZabbixItemKeys.Network.TotalPackets("eth0").ToString(), "net.if.total[eth0,packets]" },
        { ZabbixItemKeys.Network.Collisions("eth0").ToString(), "net.if.collisions[eth0]" },
        { ZabbixItemKeys.Network.MacAddresses().ToString(), "system.hw.macaddr" },
        { ZabbixItemKeys.Network.MacAddresses("^eth", addressesOnly: true).ToString(), "system.hw.macaddr[^eth,short]" },
        { ZabbixItemKeys.Network.IsTcpListening(80).ToString(), "net.tcp.listen[80]" },
        { ZabbixItemKeys.Network.IsUdpListening(68).ToString(), "net.udp.listen[68]" },
        { ZabbixItemKeys.Network.TcpSocketCount().ToString(), "net.tcp.socket.count" },
        { ZabbixItemKeys.Network.TcpSocketCount(null, 80, null, null, TcpState.Established).ToString(), "net.tcp.socket.count[,80,,,established]" },
        { ZabbixItemKeys.Network.TcpSocketCount(null, null, null, null, TcpState.SynReceived).ToString(), "net.tcp.socket.count[,,,,syn_recv]" },
        { ZabbixItemKeys.Network.UdpSocketCount(null, 68).ToString(), "net.udp.socket.count[,68]" },
        { ZabbixItemKeys.Network.UdpSocketCount(null, null, null, null, ZabbixUdpSocketState.Unconnected).ToString(), "net.udp.socket.count[,,,,unconn]" },
        { ZabbixItemKeys.Network.IsTcpPortOpen(null, 80).ToString(), "net.tcp.port[,80]" },
        { ZabbixItemKeys.Network.IsTcpPortOpen("10.0.0.1", 80).ToString(), "net.tcp.port[10.0.0.1,80]" },
        { ZabbixItemKeys.Network.IsTcpServiceUp(ZabbixTcpService.Ssh).ToString(), "net.tcp.service[ssh]" },
        { ZabbixItemKeys.Network.IsTcpServiceUp(ZabbixTcpService.Tcp, null, 8080).ToString(), "net.tcp.service[tcp,,8080]" },
        { ZabbixItemKeys.Network.TcpServiceResponseTime(ZabbixTcpService.Https, "10.0.0.1", 8443).ToString(), "net.tcp.service.perf[https,10.0.0.1,8443]" },
        { ZabbixItemKeys.Network.IsNtpUp().ToString(), "net.udp.service[ntp]" },
        { ZabbixItemKeys.Network.NtpResponseTime("10.0.0.1").ToString(), "net.udp.service.perf[ntp,10.0.0.1]" },
        { ZabbixItemKeys.Network.DnsResolves("example.com").ToString(), "net.dns[,example.com]" },
        { ZabbixItemKeys.Network.DnsResolves("example.com", null, ZabbixDnsRecordType.IPv6Address).ToString(), "net.dns[,example.com,AAAA]" },
        { ZabbixItemKeys.Network.DnsResponseTime("example.com", "10.0.0.2", ZabbixDnsRecordType.Address, TimeSpan.FromSeconds(2), 3, useTcp: true).ToString(), "net.dns.perf[10.0.0.2,example.com,A,2,3,tcp]" },
        { ZabbixItemKeys.Network.DnsRecords("example.com", null, ZabbixDnsRecordType.StartOfAuthority, null, null, useTcp: true).ToString(), "net.dns.record[,example.com,SOA,,,tcp]" },
        { ZabbixItemKeys.Network.ServerStatistics().ToString(), "zabbix.stats" },
        { ZabbixItemKeys.Network.ServerStatistics("10.0.0.1", 10051).ToString(), "zabbix.stats[10.0.0.1,10051]" },
        { ZabbixItemKeys.Network.ServerQueue().ToString(), "zabbix.stats[,,queue]" },
        { ZabbixItemKeys.Network.ServerQueue("10.0.0.1", 10051, TimeSpan.FromSeconds(6), TimeSpan.FromMinutes(1)).ToString(), "zabbix.stats[10.0.0.1,10051,queue,6,60]" },

        { ZabbixItemKeys.Web.Page("localhost").ToString(), "web.page.get[localhost]" },
        { ZabbixItemKeys.Web.Page("localhost", "index.html", 8080).ToString(), "web.page.get[localhost,index.html,8080]" },
        { ZabbixItemKeys.Web.PageLoadTime("localhost", null, 80).ToString(), "web.page.perf[localhost,,80]" },
        { ZabbixItemKeys.Web.PageMatch("localhost", "OK", null, 80).ToString(), "web.page.regexp[localhost,,80,OK]" },
        { ZabbixItemKeys.Web.PageMatch("localhost", "OK", null, null, 10, "\\0").ToString(), "web.page.regexp[localhost,,,OK,10,\\0]" },
        { ZabbixItemKeys.Web.Certificate("example.com").ToString(), "web.certificate.get[example.com]" },
        { ZabbixItemKeys.Web.Certificate("example.com", 8443, "10.0.0.1").ToString(), "web.certificate.get[example.com,8443,10.0.0.1]" },
    };

    [Theory]
    [MemberData(nameof(Keys))]
    public void An_entry_writes_the_key_Zabbix_knows(string actual, string expected) => Assert.Equal(expected, actual);

    [Fact]
    public void Every_entry_with_no_parameters_has_a_key_that_parses()
    {
        List<(string Member, ZabbixItemKey Key)> properties = [.. PropertyEntries()];

        Assert.NotEmpty(properties);
        Assert.All(properties, entry =>
        {
            Assert.True(ZabbixItemKey.TryParse(entry.Key.ToString(), out ZabbixItemKey parsed), entry.Member);
            Assert.Equal(entry.Key, parsed);
            Assert.NotEqual(string.Empty, parsed.Name);
        });
    }

    /// <summary>A key's name written wrong compiles and fails only on the agent, so the agent's own table reads every entry's.</summary>
    [Fact]
    public void Every_entry_names_a_key_the_built_in_table_answers()
    {
        ZabbixItemDictionary table = ZabbixItemDictionary.BuiltIn("web-01");

        Assert.All(PropertyEntries().Concat(MethodEntries()), entry => Assert.True(table.ContainsKey(entry.Key.Name), $"{entry.Member}: {entry.Key}"));
    }

    [Fact]
    public void Every_key_the_built_in_table_answers_has_an_entry()
    {
        HashSet<string> named = [.. PropertyEntries().Concat(MethodEntries()).Select(entry => entry.Key.Name)];

        // The typed factories emit the current spellings. The agent accepts both deprecated DNS names too.
        if (named.Contains("net.dns")) named.Add("net.tcp.dns");
        if (named.Contains("net.dns.record")) named.Add("net.tcp.dns.query");
        List<string> missing = [.. ZabbixItemDictionary.BuiltIn("web-01").Keys.Where(key => !named.Contains(key)).Order(StringComparer.Ordinal)];

        Assert.Empty(missing);
    }

    /// <summary>The mode decides the type: each value is one the implementation writes for that key.</summary>
    [Fact]
    public void An_entry_reads_the_text_its_key_answers_with()
    {
        Assert.True(ZabbixItemKeys.Agent.Ping.ParseValue("1"));
        Assert.Equal(2L, ZabbixItemKeys.Agent.Variant.ParseValue("2"));
        Assert.Equal(TimeSpan.FromHours(1), ZabbixItemKeys.Host.Uptime.ParseValue("3600"));
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1_700_000_000), ZabbixItemKeys.Host.BootTime.ParseValue("1700000000"));
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1_700_000_000), ZabbixItemKeys.Host.LocalTime.ParseValue("1700000000"));
        Assert.Equal("2026-11-04,09:30:00.000,+01:00", ZabbixItemKeys.Host.LocalTimeText.ParseValue("2026-11-04,09:30:00.000,+01:00"));
        Assert.Equal(1.5, ZabbixItemKeys.Cpu.Load().ParseValue("1.500000"));
        Assert.Equal(12.5, ZabbixItemKeys.Cpu.UserPercent().ParseValue("12.500000"));
        Assert.Equal(18_446_744_073_709_551_615UL, ZabbixItemKeys.Cpu.ContextSwitches.ParseValue("18446744073709551615"));
        Assert.Equal(3_400_000_000L, ZabbixItemKeys.Cpu.MaxFrequencyHertz(0).ParseValue("3400000000"));
        Assert.Equal("processor 0: 3400MHz", ZabbixItemKeys.Cpu.MaxFrequencies.ParseValue("processor 0: 3400MHz"));
        Assert.Equal(8_192L, ZabbixItemKeys.Memory.AvailableBytes.ParseValue("8192"));
        Assert.Equal(50.0, ZabbixItemKeys.Memory.AvailablePercent.ParseValue("50.000000"));
        Assert.Equal(1_024L, ZabbixItemKeys.Swap.FreeBytes.ParseValue("1024"));
        Assert.Equal(25.0, ZabbixItemKeys.Swap.FreePercent.ParseValue("25.000000"));
        Assert.Equal(1_024L, ZabbixItemKeys.Disk.FreeBytes("/").ParseValue("1024"));
        Assert.Equal(25.0, ZabbixItemKeys.Disk.FreePercent("/").ParseValue("25.000000"));
        Assert.Equal(100UL, ZabbixItemKeys.Disk.ReadSectors().ParseValue("100"));
        Assert.Equal(2.5, ZabbixItemKeys.Disk.ReadSectorsPerSecond().ParseValue("2.500000"));
        Assert.False(ZabbixItemKeys.File.Exists("/p").ParseValue("0"));
        Assert.True(ZabbixItemKeys.File.HasMatchingLine("/p", "x").ParseValue("1"));
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1_700_000_000), ZabbixItemKeys.File.ModifiedTime("/p").ParseValue("1700000000"));
        Assert.Equal("S-1-5-18", ZabbixItemKeys.File.OwnerId("C:\\p").ParseValue("S-1-5-18"));
        Assert.Equal("0644", ZabbixItemKeys.File.Permissions("/p").ParseValue("0644"));
        Assert.Equal(4_294_967_295L, ZabbixItemKeys.File.Crc32Checksum("/p").ParseValue("4294967295"));
        Assert.Equal("d41d8cd98f00b204e9800998ecf8427e", ZabbixItemKeys.File.Md5Checksum("/p").ParseValue("d41d8cd98f00b204e9800998ecf8427e"));
        Assert.Equal(4_096L, ZabbixItemKeys.Process.MemoryBytes().ParseValue("4096"));
        Assert.Equal(4_096.5, ZabbixItemKeys.Process.AverageMemoryBytes().ParseValue("4096.500000"));
        Assert.Equal(1.25, ZabbixItemKeys.Process.MemoryPercent().ParseValue("1.250000"));
        Assert.Equal(4.0, ZabbixItemKeys.Process.Info("x.exe").ParseValue("4.000000"));
        Assert.Equal(TimeSpan.FromSeconds(0.25), ZabbixItemKeys.Network.TcpServiceResponseTime(ZabbixTcpService.Ssh).ParseValue("0.250000"));
        Assert.Equal(TimeSpan.Zero, ZabbixItemKeys.Network.DnsResponseTime("x").ParseValue("0.000000"));
        Assert.Equal("""{"response":"success","data":{"queue":3}}""", ZabbixItemKeys.Network.ServerQueue().ParseValue("""{"response":"success","data":{"queue":3}}"""));
        Assert.Equal(TimeSpan.FromSeconds(0.5), ZabbixItemKeys.Web.PageLoadTime("x").ParseValue("0.500000"));
    }

    /// <summary>The bundled items' real answers, for keys every platform has, parse as their entries say.</summary>
    [Fact]
    public async Task An_entry_parses_what_the_bundled_items_answer()
    {
        using var system = new ZabbixSystemItems();
        using var fileSystems = new ZabbixFileSystemItems();
        string fileSystem = (Path.GetPathRoot(Path.GetTempPath()) ?? "/").TrimEnd('\\');

        Assert.True(ZabbixItemKeys.Memory.TotalBytes.ParseValue(await Answer(system, ZabbixItemKeys.Memory.TotalBytes.Key)) > 0);
        Assert.InRange(ZabbixItemKeys.Memory.AvailablePercent.ParseValue(await Answer(system, ZabbixItemKeys.Memory.AvailablePercent.Key)), 0.0, 100.0);
        Assert.True(ZabbixItemKeys.Host.Uptime.ParseValue(await Answer(system, ZabbixItemKeys.Host.Uptime.Key)) > TimeSpan.Zero);
        Assert.True(ZabbixItemKeys.Host.BootTime.ParseValue(await Answer(system, ZabbixItemKeys.Host.BootTime.Key)).Year > 2000);
        Assert.True(ZabbixItemKeys.Host.LocalTime.ParseValue(await Answer(system, ZabbixItemKeys.Host.LocalTime.Key)).Year > 2000);
        Assert.Contains(",", ZabbixItemKeys.Host.LocalTimeText.ParseValue(await Answer(system, ZabbixItemKeys.Host.LocalTimeText.Key)), StringComparison.Ordinal);
        Assert.True(ZabbixItemKeys.Cpu.Count.ParseValue(await Answer(system, ZabbixItemKeys.Cpu.Count.Key)) > 0);
        Assert.True(ZabbixItemKeys.Disk.TotalBytes(fileSystem).ParseValue(await Answer(fileSystems, ZabbixItemKeys.Disk.TotalBytes(fileSystem).Key)) > 0);
        Assert.InRange(ZabbixItemKeys.Disk.UsedPercent(fileSystem).ParseValue(await Answer(fileSystems, ZabbixItemKeys.Disk.UsedPercent(fileSystem).Key)), 0.0, 100.0);
    }

    [Fact]
    public void A_key_with_a_number_or_a_text_no_key_accepts_is_refused()
    {
        Assert.Throws<ArgumentNullException>("path", () => ZabbixItemKeys.Disk.FreeBytes(null!));
        Assert.Throws<ArgumentException>("path", () => ZabbixItemKeys.Disk.FreeBytes(string.Empty));
        Assert.Throws<ArgumentOutOfRangeException>("port", () => ZabbixItemKeys.Network.IsTcpListening(65_536));
        Assert.Throws<ArgumentOutOfRangeException>("port", () => ZabbixItemKeys.Network.IsTcpListening(-1));
        Assert.Throws<ArgumentOutOfRangeException>("processor", () => ZabbixItemKeys.Cpu.UserPercent(-1));
        Assert.Throws<ArgumentOutOfRangeException>("startLine", () => ZabbixItemKeys.File.HasMatchingLine("/p", "x", null, 0));
        Assert.Throws<ArgumentOutOfRangeException>("timeout", () => ZabbixItemKeys.Network.DnsResolves("x", null, ZabbixDnsRecordType.StartOfAuthority, TimeSpan.FromMilliseconds(500)));
        Assert.Throws<ArgumentOutOfRangeException>("attempts", () => ZabbixItemKeys.Network.DnsResolves("x", null, ZabbixDnsRecordType.StartOfAuthority, null, 0));
        Assert.Throws<ArgumentOutOfRangeException>("scope", () => ZabbixItemKeys.Cpu.Load((ZabbixCpuLoadScope)99));
        Assert.Throws<ArgumentOutOfRangeException>("window", () => ZabbixItemKeys.Cpu.UserPercent(null, (ZabbixAverageWindow)99));
        Assert.Throws<ArgumentOutOfRangeException>("state", () => ZabbixItemKeys.Network.TcpSocketCount(null, null, null, null, TcpState.DeleteTcb));
        Assert.Throws<ArgumentOutOfRangeException>("include", () => ZabbixItemKeys.File.Exists("/p", (ZabbixFileTypes)1024));
        Assert.Throws<ArgumentException>("port", () => ZabbixItemKeys.Network.IsTcpServiceUp(ZabbixTcpService.Tcp));
        Assert.Throws<FormatException>(() => ZabbixItemKeys.File.Details("C:\\a,b\\"));
    }

    /// <summary>
    /// The factories took default arguments before they took overloads, and every default was its type's default value
    /// (null, false, or an enumeration's first member). So each shorter overload must be the longest one's leading
    /// parameters, by name and type, and a call with only those must build the key the longest builds with the rest left
    /// at their type's default: a call written against the default arguments then binds and builds as it did.
    /// </summary>
    [Fact]
    public void A_call_with_only_the_leading_arguments_builds_the_key_the_former_default_arguments_built()
    {
        int compared = 0;
        foreach (Type group in Groups())
        {
            foreach (IGrouping<string, MethodInfo> overloads in group.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(method => !method.IsSpecialName)
                .GroupBy(method => method.Name))
            {
                MethodInfo longest = overloads.MaxBy(method => method.GetParameters().Length)!;
                ParameterInfo[] all = longest.GetParameters();
                foreach (MethodInfo shorter in overloads.Where(method => method != longest))
                {
                    string member = $"{group.Name}.{shorter.Name}({shorter.GetParameters().Length})";
                    ParameterInfo[] leading = shorter.GetParameters();
                    Assert.True(leading.Length < all.Length, $"{member} has as many parameters as the longest overload.");
                    for (int i = 0; i < leading.Length; i++)
                    {
                        Assert.True(
                            leading[i].Name == all[i].Name && leading[i].ParameterType == all[i].ParameterType,
                            $"{member}: parameter {i} is not the longest overload's.");
                    }

                    object?[] arguments = [.. leading.Select(Sample)];
                    object?[] longArguments = [.. arguments, .. all.Skip(leading.Length).Select(parameter => DefaultOf(parameter.ParameterType))];
                    (object? viaShorter, Exception? shorterError) = Call(shorter, arguments);
                    (object? viaLongest, Exception? longestError) = Call(longest, longArguments);
                    if (shorterError is not null || longestError is not null)
                    {
                        Assert.Equal(longestError?.GetType(), shorterError?.GetType());
                        Assert.Equal((longestError as ArgumentException)?.ParamName, (shorterError as ArgumentException)?.ParamName);
                    }
                    else
                    {
                        Assert.Equal(viaLongest!.GetType(), viaShorter!.GetType());
                        Assert.True(KeyOf(viaLongest).ToString() == KeyOf(viaShorter).ToString(), $"{member} built {KeyOf(viaShorter)}, the longest overload {KeyOf(viaLongest)}.");
                    }

                    compared++;
                }
            }
        }

        // The overloads that replaced the default arguments: a later factory adds to them.
        Assert.InRange(compared, 167, int.MaxValue);
    }

    private static (object? Result, Exception? Error) Call(MethodInfo method, object?[] arguments)
    {
        try
        {
            return (method.Invoke(null, arguments), null);
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            return (null, exception.InnerException);
        }
    }

    // A value other than the type's default, so a leading argument that went missing on its way to the longest overload shows.
    private static object Sample(ParameterInfo parameter)
    {
        Type type = Nullable.GetUnderlyingType(parameter.ParameterType) ?? parameter.ParameterType;
        if (type == typeof(string)) return "x";
        if (type == typeof(int)) return 2;
        if (type == typeof(long)) return 2L;
        if (type == typeof(bool)) return true;
        if (type == typeof(TimeSpan)) return TimeSpan.FromSeconds(2);
        Assert.True(type.IsEnum, $"{parameter.Member.Name}.{parameter.Name} is of a type this test cannot fill.");
        Array values = Enum.GetValuesAsUnderlyingType(type);
        return Enum.ToObject(type, values.GetValue(values.Length > 1 ? 1 : 0)!);
    }

    private static object? DefaultOf(Type type)
        => type.IsValueType && Nullable.GetUnderlyingType(type) is null ? Activator.CreateInstance(type) : null;

    private static async Task<string> Answer(ZabbixItemProvider provider, ZabbixItemKey key)
    {
        ZabbixAgentAnswer answer = await provider.GetValueAsync(key, Ct);
        Assert.True(answer.IsSupported, $"{key}: {answer.Error}");
        return Assert.IsType<string>(answer.Value);
    }

    private static IEnumerable<Type> Groups()
        => typeof(ZabbixItemKeys).GetNestedTypes(BindingFlags.Public).Where(type => type is { IsAbstract: true, IsSealed: true });

    private static IEnumerable<(string Member, ZabbixItemKey Key)> PropertyEntries()
        => Groups().SelectMany(group => group.GetProperties(BindingFlags.Public | BindingFlags.Static)
            .Select(property => ($"{group.Name}.{property.Name}", KeyOf(property.GetValue(null)))));

    /// <summary>
    /// Each method's shortest overload called with its required arguments alone: text, a number, or an enumeration's first
    /// member.
    /// </summary>
    private static IEnumerable<(string Member, ZabbixItemKey Key)> MethodEntries()
        => Groups().SelectMany(group => group.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(method => !method.IsSpecialName)
            .GroupBy(method => method.Name)
            .Select(overloads => overloads.MinBy(method => method.GetParameters().Length)!)
            .Select(method => ($"{group.Name}.{method.Name}", KeyOf(method.Invoke(null, [.. method.GetParameters().Select(Argument)])))));

    private static object? Argument(ParameterInfo parameter)
    {
        if (parameter.HasDefaultValue) return parameter.DefaultValue;
        Type type = parameter.ParameterType;
        if (type == typeof(string)) return "x";
        if (type == typeof(int)) return 1;
        Assert.True(type.IsEnum, $"{parameter.Member.Name}.{parameter.Name} is required and of a type this test cannot fill.");
        return Activator.CreateInstance(type);
    }

    private static ZabbixItemKey KeyOf(object? item)
    {
        Assert.NotNull(item);
        Assert.Equal(typeof(ZabbixItemKey<>), item.GetType().GetGenericTypeDefinition());
        return Assert.IsType<ZabbixItemKey>(item.GetType().GetProperty(nameof(ZabbixItemKey<int>.Key))?.GetValue(item));
    }
}
