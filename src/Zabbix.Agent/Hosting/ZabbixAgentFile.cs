// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Frozen;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Community.Zabbix.Hosting;

/// <summary>
/// Reads a Zabbix agent's configuration file, <c>zabbix_agentd.conf</c> or <c>zabbix_agent2.conf</c>, as the agents read it,
/// and writes what the SDK's agents have an equivalent for into the rows of the configuration document.
/// </summary>
/// <remarks>
/// The reading follows upstream's parsers for 7.0 to 8.0: <c>__parse_cfg_file</c> in <c>src/libs/zbxcfg/cfg.c</c>
/// (zabbix_agentd) and <c>parseConfig</c> in the agent 2 SDK's <c>conf/conf.go</c>. A line is trimmed of blanks; an empty
/// line and a line that starts with <c>#</c> are skipped; a parameter name is compared case-sensitively; a value that is
/// exactly <c>${NAME}</c> is the environment variable, and the line is skipped when it is unset (7.4 and later); a parameter
/// given twice keeps its last value, because both agents overwrite the earlier one; <c>Include</c> is followed where it
/// stands, ten levels deep at most, a relative path from the main file's folder, a <c>*</c> only in the last component.
/// </remarks>
internal static partial class ZabbixAgentFile
{
    // cfg.c's ZBX_MAX_INCLUDE_LEVEL: the main file is level 1.
    private const int MaxIncludeLevel = 10;

    // Every parameter of zabbix_agentd and zabbix_agent2 in 7.0, 7.4 and 8.0, Unix and Windows (the manual's appendix pages).
    // Both agents refuse a name they don't know; a name only one of them knows is passed over, as one the SDK doesn't read.
    private static readonly FrozenSet<string> s_parameters = FrozenSet.Create(StringComparer.Ordinal,
    [
        "Alias", "AllowKey", "AllowKeyRegexp", "AllowRoot", "BufferSend", "BufferSize", "ControlSocket", "DebugLevel", "DenyKey",
        "DenyKeyRegexp", "EnablePersistentBuffer", "EnableProfiler", "EnableRemoteCommands", "ForceActiveChecksOnStart",
        "HeartbeatFrequency", "HostInterface", "HostInterfaceItem", "HostMetadata", "HostMetadataItem", "Hostname", "HostnameItem",
        "Include", "ListenBacklog", "ListenIP", "ListenPort", "LoadModule", "LoadModulePath", "LogFile", "LogFileSize",
        "LogRemoteCommands", "LogType", "MaxLinesPerSecond", "PerfCounter", "PerfCounterEn", "PersistentBufferFile",
        "PersistentBufferPeriod", "PidFile", "PluginSocket", "PluginTimeout", "ProfilerDir", "ProfilerInterval",
        "ProfilerMaxFilesPerProfile", "RefreshActiveChecks", "Server", "ServerActive", "SourceIP", "StartAgents", "StatusPort",
        "TLSAccept", "TLSCAFile", "TLSCertFile", "TLSCipherAll", "TLSCipherAll13", "TLSCipherCert", "TLSCipherCert13",
        "TLSCipherPSK", "TLSCipherPSK13", "TLSConnect", "TLSCRLFile", "TLSKeyFile", "TLSPSKFile", "TLSPSKIdentity",
        "TLSServerCertIssuer", "TLSServerCertSubject", "Timeout", "UnsafeUserParameters", "User", "UserParameter",
        "UserParameterDir",
    ]);

    // The rules Zabbix tries in file order, which the SDK's KeyRules hold as the same lines.
    private static readonly FrozenSet<string> s_keyRules = FrozenSet.Create(StringComparer.Ordinal, ["AllowKey", "DenyKey", "EnableRemoteCommands"]);

    /// <summary>One parameter line, where it was read.</summary>
    private sealed record Line(string Parameter, string Value, string File, int Number);

    /// <summary>Reads <paramref name="stream"/> and the files it includes into the rows named <paramref name="name"/>.</summary>
    /// <param name="stream">The main file's content.</param>
    /// <param name="location">The main file's full path, which a relative <c>Include</c> starts from; <see langword="null"/> for a stream.</param>
    /// <param name="label">What the errors call the main file when it has no <paramref name="location"/>.</param>
    /// <param name="name">The rows' name.</param>
    /// <returns>The configuration keys and values, case-insensitive.</returns>
    /// <exception cref="FormatException">The file holds what Zabbix's agents refuse, or what the SDK can't hold without changing its meaning.</exception>
    public static Dictionary<string, string?> Read(Stream stream, string? location, string label, string name)
    {
        var lines = new List<Line>();
        string? folder = location is null ? null : Path.GetDirectoryName(location);
        Parse(stream, location ?? label, folder, 1, lines);
        return Map(lines, name);
    }

    private static void Parse(Stream stream, string file, string? folder, int level, List<Line> lines)
    {
        if (level > MaxIncludeLevel)
            throw Refused($"Recursion detected! Skipped processing of '{file}'.");

        // Zabbix reads UTF-8 only; a byte that isn't is refused, as cfg.c's zbx_is_utf8 refuses the line.
        using var reader = new StreamReader(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true), detectEncodingFromByteOrderMarks: true);
        string? text;
        int number = 0;
        while ((text = ReadLine(reader, file, number + 1)) is not null)
        {
            number++;
            string line = text.Trim(' ', '\t', '\r', '\n');
            if (line.Length == 0 || line[0] == '#') continue;

            int equals = line.IndexOf('=', StringComparison.Ordinal);
            if (equals < 0)
                throw Refused($"invalid entry \"{line}\" (not following \"parameter=value\" notation) in config file \"{file}\", line {number}");
            string parameter = line[..equals].TrimEnd(' ', '\t');
            // An empty value, like an unset variable, leaves the parameter as if the line weren't there.
            string? value = Environment(line[(equals + 1)..].TrimStart(' ', '\t'));
            if (string.IsNullOrEmpty(value)) continue;

            if (parameter == "Include")
            {
                Include(value, folder, level, lines);
                continue;
            }
            if (!s_parameters.Contains(parameter) && !parameter.StartsWith("Plugins.", StringComparison.Ordinal))
                throw Refused($"unknown parameter \"{parameter}\" in config file \"{file}\", line {number}");
            lines.Add(new Line(parameter, value, file, number));
        }
    }

    private static string? ReadLine(StreamReader reader, string file, int number)
    {
        try
        {
            return reader.ReadLine();
        }
        catch (DecoderFallbackException)
        {
            throw Refused($"non-UTF-8 character at line {number} in config file \"{file}\"");
        }
    }

    // A value that is exactly ${NAME} names an environment variable (cfg.c's envvar_name_get, 7.4 and later): its value
    // trimmed, or null when it is unset, which skips the line. Any other value is literal.
    private static string? Environment(string value)
    {
        if (!EnvironmentVariable().IsMatch(value)) return value;
        string? set = System.Environment.GetEnvironmentVariable(value[2..^1]);
        return set?.Trim(' ', '\t', '\r', '\n');
    }

    [GeneratedRegex(@"^\$\{[A-Za-z_][A-Za-z0-9_]*\}$", RegexOptions.CultureInvariant)]
    private static partial Regex EnvironmentVariable();

    // cfg.c's parse_cfg_object: a file, every regular file of a folder, or the files of a folder whose names match the last
    // component's '*' pattern. The order upstream reads a folder in is the file system's; this reads it in ordinal order,
    // so a repeated parameter's last value is the same on every run.
    private static void Include(string value, string? folder, int level, List<Line> lines)
    {
        bool windows = OperatingSystem.IsWindows();
        (string path, string? pattern) = SplitInclude(value, windows);
        if (!IsRooted(path, windows))
        {
            if (folder is null)
                throw new FormatException($"A relative Include starts from the configuration file's folder, and a stream, or a file a provider gives without a path on disk, has none: {value}");
            path = Path.Combine(folder, path);
        }

        if (File.Exists(path))
        {
            if (pattern is not null) throw Refused($"{value}: base path is not a directory");
            IncludeFile(path, folder, level, lines);
            return;
        }
        if (!Directory.Exists(path)) throw Refused($"{path}: No such file or directory");

        Regex? match = pattern is null ? null : Glob(pattern, windows);
        foreach (string file in Directory.EnumerateFiles(path).Order(StringComparer.Ordinal))
        {
            if (match is null || match.IsMatch(Path.GetFileName(file))) IncludeFile(file, folder, level, lines);
        }
    }

    // cfg.c's parse_glob: an Include's path, and the pattern of its last component when it holds a '*'. On Windows a backslash
    // separates as a forward slash does, as the system has it; elsewhere it is a character of a file name, as it is there. The
    // system is a parameter so that the split can be tested for every system on any of them.
    internal static (string Path, string? Pattern) SplitInclude(string value, bool windows)
    {
        int star = value.IndexOf('*', StringComparison.Ordinal);
        if (star < 0) return (value, null);

        ReadOnlySpan<char> separators = PathSeparators(windows);
        if (value.AsSpan(star).IndexOfAny(separators) >= 0)
            throw Refused($"{value}: glob pattern should be the last component of the path");
        int separator = value.AsSpan(0, star).LastIndexOfAny(separators);
        if (separator < 0)
            throw Refused($"{value}: path should be absolute");

        // A root keeps its separator: "/" and "C:\" are folders, "" and "C:" (the drive's current folder) are not what was written.
        bool root = separator == 0 || (windows && separator == 2 && value[1] == ':' && char.IsAsciiLetter(value[0]));
        return (root ? value[..(separator + 1)] : value[..separator], value[(separator + 1)..]);
    }

    // Path.IsPathRooted as each system has it: a separator or a drive letter first on Windows, which takes in a UNC path's
    // "\\server\share"; a forward slash first elsewhere.
    internal static bool IsRooted(string path, bool windows)
        => windows
            ? path.Length > 0 && (PathSeparators(windows).Contains(path[0]) || (path.Length > 1 && path[1] == ':' && char.IsAsciiLetter(path[0])))
            : path.StartsWith('/');

    // A path's separators, as cfg.c's ZBX_PATH_SEPARATOR is one of them on each system.
    private static ReadOnlySpan<char> PathSeparators(bool windows) => windows ? "\\/" : "/";

    // A relative Include in an included file starts from the main file's folder too (cfg.c's expand_include_path uses
    // main_cfg_file, the agent 2 SDK the file it was started with), so the main folder is passed down unchanged.
    private static void IncludeFile(string path, string? folder, int level, List<Line> lines)
    {
        using FileStream stream = File.OpenRead(path);
        Parse(stream, path, folder, level + 1, lines);
    }

    // match_glob: '*' matches any run of characters, every other character itself; case-insensitive on Windows only.
    internal static Regex Glob(string pattern, bool windows)
        => new("^" + string.Join(".*", pattern.Split('*').Select(Regex.Escape)) + "$",
            RegexOptions.CultureInvariant | (windows ? RegexOptions.IgnoreCase : RegexOptions.None), TimeSpan.FromSeconds(1));

    // What the SDK's agents have an equivalent for, into their rows: the active row when the file sets ServerActive (Zabbix's
    // agent runs active checks then), the passive row when it sets Server and doesn't set StartAgents to 0 (it listens then).
    private static Dictionary<string, string?> Map(List<Line> lines, string name)
    {
        var last = new Dictionary<string, Line>(StringComparer.Ordinal);
        var rules = new List<string>();
        foreach (Line line in lines)
        {
            if (line.Parameter is "AllowKeyRegexp" or "DenyKeyRegexp")
                throw new FormatException($"The SDK's key rules are wildcard patterns, and leaving out a rule would change which keys the agent answers, so this rule is refused: {line.Parameter} in config file \"{line.File}\", line {line.Number}");
            if (s_keyRules.Contains(line.Parameter)) rules.Add(KeyRule(line));
            else last[line.Parameter] = line;
        }

        Line? Get(string parameter) => last.GetValueOrDefault(parameter);
        string? timeout = Seconds(Get("Timeout"), 1, 30);
        string? refresh = Seconds(Get("RefreshActiveChecks"), 1, 86_400);
        string? heartbeat = Seconds(Get("HeartbeatFrequency"), 0, 3_600);
        string? bufferSend = Seconds(Get("BufferSend"), 1, 3_600);
        long? bufferSize = Get("BufferSize") is { } size ? Number(size, 2, 65_535) : null;
        long? port = Get("ListenPort") is { } listen ? Number(listen, 1_024, 32_767) : null;
        long? startAgents = Get("StartAgents") is { } start ? Number(start, 0, 100) : null;
        string? connect = Get("TLSConnect") is { } tlsConnect ? Connect(tlsConnect) : null;
        IReadOnlyList<string>? accept = Get("TLSAccept") is { } tlsAccept ? Accept(tlsAccept) : null;
        Line? serverActive = Get("ServerActive");
        Line? server = startAgents != 0 ? Get("Server") : null;
        // Both rows answer for the same host, and a file that writes neither needs no name.
        string? hostName = Get("Hostname") is { } hostname ? HostName(hostname)
            : serverActive is not null || server is not null ? HostNameOfItem(Get("HostnameItem"))
            : null;

        var data = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (serverActive is not null)
        {
            string row = $"{ZabbixConfigurationSections.Section}:{ZabbixConfigurationSections.ActiveAgents}:{name}:";
            data[row + nameof(ZabbixActiveAgentOptions.ServerActive)] = List(serverActive.Value, ",;");
            Set(data, row + nameof(ZabbixActiveAgentOptions.HostName), hostName);
            Set(data, row + nameof(ZabbixActiveAgentOptions.HostMetadata), Get("HostMetadata")?.Value);
            // Zabbix's agents ask HostMetadataItem only when HostMetadata is unset; the agent asks it at each registration.
            if (Get("HostMetadata") is null) Set(data, row + nameof(ZabbixActiveAgentOptions.HostMetadataItem), Get("HostMetadataItem")?.Value);

            // Sent with active checks, as Zabbix's agent sends ListenIP's first address and ListenPort, for autoregistration.
            Set(data, row + nameof(ZabbixActiveAgentOptions.ListenAddress), Get("ListenIP") is { } listenIp ? List(listenIp.Value, ",").Split(',')[0] : null);
            Set(data, row + nameof(ZabbixActiveAgentOptions.ListenPort), port?.ToString(CultureInfo.InvariantCulture));
            Set(data, row + nameof(ZabbixActiveAgentOptions.RefreshInterval), refresh);
            Set(data, row + nameof(ZabbixActiveAgentOptions.HeartbeatInterval), heartbeat);
            Set(data, row + nameof(ZabbixActiveAgentOptions.CheckTimeout), timeout);
            Set(data, row + "Connection:Timeout", timeout);
            Set(data, row + "Send:FlushInterval", bufferSend);
            Set(data, row + "Send:BatchSize", bufferSize?.ToString(CultureInfo.InvariantCulture));
            SetRules(data, row, rules);
            if (connect is not null)
            {
                data[row + "Connection:Tls:Mode"] = connect;
                if (connect == nameof(ZabbixTlsConnectMode.Psk)) SetPsk(data, row + "Connection:Tls:", Get);
                if (connect == nameof(ZabbixTlsConnectMode.Certificate)) SetCertificate(data, row + "Connection:Tls:", Get);
            }
        }

        if (server is not null)
        {
            string row = $"{ZabbixConfigurationSections.Section}:{ZabbixConfigurationSections.PassiveAgents}:{name}:";
            data[row + "AllowedPeers:0"] = List(server.Value, ",");
            Set(data, row + "HostName", hostName);
            Set(data, row + "Address", Get("ListenIP") is { } address ? List(address.Value, ",") : null);
            Set(data, row + "Port", port?.ToString(CultureInfo.InvariantCulture));
            Set(data, row + "CheckTimeout", timeout);
            SetRules(data, row, rules);
            if (accept is not null)
            {
                data[row + "TlsAccept"] = string.Join(", ", accept);
                if (accept.Contains("Psk")) SetPsk(data, row + "Tls:", Get);
                if (accept.Contains("Certificate")) SetCertificate(data, row + "Tls:", Get);
            }
        }
        return data;
    }

    private static void Set(Dictionary<string, string?> data, string key, string? value)
    {
        if (value is not null) data[key] = value;
    }

    private static void SetRules(Dictionary<string, string?> data, string row, List<string> rules)
    {
        for (int i = 0; i < rules.Count; i++) data[row + "KeyRules:" + i.ToString(CultureInfo.InvariantCulture)] = rules[i];
    }

    private static void SetPsk(Dictionary<string, string?> data, string tls, Func<string, Line?> get)
    {
        Set(data, tls + nameof(ZabbixTlsOptions.PskIdentity), get("TLSPSKIdentity")?.Value);
        if (get("TLSPSKFile") is not { } file) return;
        try
        {
            // The file holds the key's hex digits, which Zabbix reads up to the line's end.
            data[tls + nameof(ZabbixTlsOptions.Psk)] = File.ReadAllText(file.Value).Trim();
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new FormatException($"The TLSPSKFile \"{file.Value}\" named in config file \"{file.File}\", line {file.Number}, can't be read: {failure.Message}", failure);
        }
    }

    private static void SetCertificate(Dictionary<string, string?> data, string tls, Func<string, Line?> get)
    {
        Set(data, tls + nameof(ZabbixTlsOptions.CaFile), get("TLSCAFile")?.Value);
        Set(data, tls + nameof(ZabbixTlsOptions.CertificateFile), get("TLSCertFile")?.Value);
        Set(data, tls + nameof(ZabbixTlsOptions.KeyFile), get("TLSKeyFile")?.Value);
        Set(data, tls + nameof(ZabbixTlsOptions.CrlFile), get("TLSCRLFile")?.Value);
        Set(data, tls + nameof(ZabbixTlsOptions.PeerCertificateIssuer), get("TLSServerCertIssuer")?.Value);
        Set(data, tls + nameof(ZabbixTlsOptions.PeerCertificateSubject), get("TLSServerCertSubject")?.Value);
    }

    // EnableRemoteCommands is upstream's internal alias for a system.run rule at its place in the list.
    private static string KeyRule(Line line) => line.Parameter switch
    {
        "EnableRemoteCommands" => Number(line, 0, 1) == 1 ? "AllowKey=system.run[*]" : "DenyKey=system.run[*]",
        _ => line.Parameter + "=" + line.Value,
    };

    // Hostname is a comma-delimited list upstream, each name its own host; an agent of the SDK answers for one.
    private static string HostName(Line line)
    {
        string[] names = line.Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return names.Length == 1 ? names[0]
            : throw new FormatException($"Hostname in config file \"{line.File}\", line {line.Number} lists {names.Length} host names, and an agent of the SDK answers for one host: give each host its own row.");
    }

    // Hostname unset: what HostnameItem answers, system.hostname when it is unset too, as Zabbix's agents compute the name once,
    // at their start (zabbix_agentd.c's set_defaults, agent 2's updateHostname in config.go), and cut to ZBX_MAX_HOSTNAME_LEN
    // as both cut it. The source answers system.hostname as the bundled item does. Any other item is one only the agent's own
    // items could answer, and they don't exist while the file is read; leaving it out would change which host the agent
    // answers for, so it is refused, as a regular-expression key rule is.
    private static string HostNameOfItem(Line? item)
    {
        string text = item?.Value ?? "system.hostname";
        if (!ZabbixItemKey.TryParse(text, out ZabbixItemKey key) || key.Name != "system.hostname")
            throw new FormatException($"The SDK answers HostnameItem only when it is system.hostname, and leaving it out would change which host the agent answers for, so this item is refused; set Hostname to the host's name: HostnameItem in config file \"{item?.File}\", line {item?.Number}");
        try
        {
            string name = Items.ZabbixSystemItems.HostName(key);
            return name.Length > MaxHostNameLength ? name[..MaxHostNameLength] : name;
        }
        catch (Exception failure) when (failure is Items.ZabbixItemException or System.Net.Sockets.SocketException)
        {
            string where = item is null ? "system.hostname, the default HostnameItem," : $"HostnameItem in config file \"{item.File}\", line {item.Number},";
            throw new FormatException($"Hostname is unset, and {where} gives no host name: {failure.Message}", failure);
        }
    }

    // ZBX_MAX_HOSTNAME_LEN, agent 2's HostNameLen.
    private const int MaxHostNameLength = 128;

    // A list's blanks around its separators go, as zbx_trim_str_list removes them ("Spaces are allowed").
    private static string List(string value, string separators)
    {
        var text = new StringBuilder(value.Length);
        int start = 0;
        for (int i = 0; i <= value.Length; i++)
        {
            if (i < value.Length && !separators.Contains(value[i], StringComparison.Ordinal)) continue;
            text.Append(value.AsSpan(start, i - start).Trim(" \t"));
            if (i < value.Length) text.Append(value[i]);
            start = i + 1;
        }
        return text.ToString();
    }

    private static string? Seconds(Line? line, long min, long max)
        => line is null ? null : TimeSpan.FromSeconds(Number(line, min, max)).ToString("c", CultureInfo.InvariantCulture);

    // A whole number in the parameter's range, with zabbix_agentd's K, M, G, T suffix (zbx_str2uint64) or agent 2's s, m, h,
    // d, w one (getTimeSuffix). Anything else is the error both agents report for a value they can't take.
    private static long Number(Line line, long min, long max)
    {
        string value = line.Value;
        long factor = 1;
        if (value.Length > 1 && !char.IsAsciiDigit(value[^1]))
        {
            factor = value[^1] switch
            {
                'K' => 1L << 10,
                'M' => 1L << 20,
                'G' => 1L << 30,
                'T' => 1L << 40,
                's' => 1,
                'm' => 60,
                'h' => 3_600,
                'd' => 86_400,
                'w' => 604_800,
                _ => throw Wrong(line),
            };
            value = value[..^1];
        }
        if (!value.All(char.IsAsciiDigit) || !long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out long number)
            || number > max / factor || number * factor < min)
            throw Wrong(line);
        return number * factor;
    }

    private static string Connect(Line line) => line.Value switch
    {
        "unencrypted" => nameof(ZabbixTlsConnectMode.Unencrypted),
        "psk" => nameof(ZabbixTlsConnectMode.Psk),
        "cert" => nameof(ZabbixTlsConnectMode.Certificate),
        _ => throw Wrong(line),
    };

    // TLSAccept's words, as the names of ZabbixTlsAcceptModes' flags, which the binder reads as a set.
    private static List<string> Accept(Line line)
    {
        var modes = new List<string>();
        foreach (string word in line.Value.Split(',', StringSplitOptions.TrimEntries))
        {
            string mode = word switch
            {
                "unencrypted" => "Unencrypted",
                "psk" => "Psk",
                "cert" => "Certificate",
                _ => throw Wrong(line),
            };
            if (!modes.Contains(mode)) modes.Add(mode);
        }
        return modes;
    }

    // Zabbix's agent's own words for what it refuses, after a sentence of the SDK's that says whose they are.
    private static FormatException Refused(string upstream) => new($"Zabbix's agent refuses this configuration: {upstream}");

    private static FormatException Wrong(Line line) => Refused($"wrong value of \"{line.Parameter}\" in config file \"{line.File}\", line {line.Number}");
}
