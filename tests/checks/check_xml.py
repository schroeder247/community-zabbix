# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
"""Compile, never run, C# code fragments from all DocFX input assemblies in a common context.

Diagnostics include missing surrounding application code. Triage before calling them defects.
"""
import json
from pathlib import Path
import re
import subprocess
import tempfile
import xml.etree.ElementTree as ET
from collections import Counter


# Application-owned names used by the fragments. No extension methods or SDK aliases.
FIXTURES = """
interface IOrderQueue { long Count { get; } }
interface ProblemLog { ValueTask WriteAsync(IReadOnlyList<ZabbixConnectorRecord> batch, CancellationToken ct); }
interface Tasks { ValueTask<ZabbixProxyTaskResult?> RunAsync(ZabbixProxyTask task, CancellationToken ct); }
record Counter(long Value);
class DatabaseCheck : Microsoft.Extensions.Diagnostics.HealthChecks.IHealthCheck
{
    public Task<Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult> CheckHealthAsync(
        Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckContext context, CancellationToken token)
        => throw new NotImplementedException();
}
class QueueItems((string Name, string Kind)[] queues) : ZabbixItemProvider
{
    public override IReadOnlyList<ZabbixItemDefinition> Items => throw new NotImplementedException();
    public override ValueTask<ZabbixAgentAnswer> GetValueAsync(ZabbixItemKey key, CancellationToken ct)
        => throw new NotImplementedException();
}
namespace RegistrationExamples
{
    public interface IQueueReader { ValueTask<long> DepthAsync(string name, CancellationToken token); }
    public class QueueReader(string connectionString) : IQueueReader
    {
        public ValueTask<long> DepthAsync(string name, CancellationToken token)
            => throw new NotImplementedException();
    }
}
"""


# What can't stand in a method, where the other fragments are compiled.
DECLARATIONS = ("[assembly:", "public static TBuilder", "public sealed class QueueItems")


def registration_example(text, index):
    """The fragments that declare form one library, and two calls of its extension method are unlabelled."""
    attribute = ""
    if text.startswith("[assembly:"):
        attribute, _, text = text.partition("\n")
        attribute = "using RegistrationExamples;\n" + attribute + "\n"
    elif text.startswith("public static TBuilder"):
        text = "public static class Registration {\n" + text + "\n}"
    elif text.startswith("agent.Items."):
        text = (f"static class Registration{index} {{ static void Run(ZabbixActiveAgent agent) {{\n" +
                text + "\n} }")
    elif not text.startswith("public sealed class QueueItems"):
        raise RuntimeError("Unrecognized unlabelled example")
    return attribute + "namespace RegistrationExamples;\n" + text + "\n"


def surrounding_code(member, text):
    """Choose a receiver from the API documented, preserving the snippet verbatim."""
    builder = "IHostApplicationBuilder"
    if "builder.Services" not in text:
        for family in ("WireClient", "Client", "ActiveAgent", "PassiveAgent", "PushAgent", "PassiveProxy",
                       "ActiveProxy", "Listener"):
            if family + "BuilderExtensions." in member:
                builder = "Zabbix" + family + "Builder"
                break
        if any(word in member for word in ("HealthReportsAgent", "DotNet", "Meter", "InstrumentOptions", "ZabbixDiscovery")):
            builder = "ZabbixActiveAgentBuilder"
        if "ProxyBuilderExtensions" in member and "PassiveProxy" not in member:
            builder = "ZabbixActiveProxyBuilder"
        if "ZabbixConnectionBuilder" in member:
            builder = "ZabbixWireClientBuilder"
        if "ZabbixApiMethod" in member:
            builder = "ZabbixClientBuilder"
        if any(word in member for word in ("PeersBuilder", "ProxyConfigurationVerdict", "ProxyTaskResult")):
            builder = "ZabbixPassiveProxyBuilder"
    if "WebApplication app = builder.Build()" in text:
        builder = "WebApplicationBuilder"
    context = ["string token", "CancellationToken cancellationToken", "Version version"]
    if " builder =" not in text:
        context.append(builder + " builder")
    candidates = {
        "wire": "ZabbixWireClient", "link": "ZabbixWireLink", "services": "IServiceProvider",
        "loggers": "ILoggerFactory", "key": "byte[]", "group": "ZabbixHostGroupId",
        "agent": "ZabbixActiveAgent" if "agent.Items" in text else "ZabbixPushAgentBuilder",
        "api": "FakeZabbixApi", "pages": "IZabbixFrontendPage[]", "password": "string",
        "pending": "ZabbixItemKey<long>", "Pending": "ZabbixItemKey<ulong>", "hostId": "ZabbixHostId",
        "stoppingToken": "CancellationToken", "queue": "Queue<string>", "args": "string[]",
        "trapper": "ZabbixTrapper", "uplink": "ZabbixProxyUplink", "zabbix": "ZabbixClient",
        "batch": "ZabbixBatch", "app": "WebApplication", "requests": "ZabbixItemKey<long>",
        "ValidateAgainstOurCa": "System.Net.Security.RemoteCertificateValidationCallback",
        "queues": "(string Name, string Kind)[]", "diskFree": "ZabbixItemKey<long>",
        "tasks": "Tasks", "time": "TimeProvider", "meters": "System.Diagnostics.Metrics.IMeterFactory",
        "records": "Channel<ZabbixConnectorRecord>", "counter": "Counter",
    }
    if "services.AddZabbix" in text:
        candidates["services"] = "IServiceCollection"
    if re.search(r"uplink\.UploadAsync\(\s*page", text):
        candidates["page"] = "ZabbixProxyDataPage"
    for key, kind in candidates.items():
        declared = " " + key + " =" in text or (key == "queue" and "IOrderQueue queue" in text)
        if not declared and re.search(r"\b" + key + r"\b", text):
            context.append(kind + " " + key)
    for key in sorted(set(re.findall(r"\b[a-z]\w*RecordId\b", text))):
        context.append("ulong " + key)
    return context


def compile_examples(tfm):
    projects = json.loads(Path("docfx.json").read_text())["metadata"][0]["src"][0]["files"]
    references, names = [], []
    examples = json_blocks = 0
    assemblies = Path("tests/Zabbix.Tests/bin/Release") / tfm
    refs = ["Community.Zabbix", "Community.Zabbix.Requests", "Community.Zabbix.Testing",
            "Community.Zabbix.Protocol", "Community.Zabbix.Proxy", "Community.Zabbix.Connector",
            "Community.Zabbix.Hosting", "Community.Zabbix.Items", "System.Net", "System.Net.Sockets",
            "System.Text", "System.Text.Json", "System.Threading.Channels", "Microsoft.Extensions.Hosting",
            "Microsoft.Extensions.DependencyInjection", "Microsoft.Extensions.Configuration",
            "Microsoft.EntityFrameworkCore", "Microsoft.Extensions.Logging", "Polly",
            "Microsoft.AspNetCore.Builder", "System.Security.Cryptography.X509Certificates", "Polly.CircuitBreaker",
            "System.Globalization", "System.Text.Json.Serialization.Metadata"]
    with tempfile.TemporaryDirectory() as work:
        root = Path(work)
        for project in projects:
            p = Path("src") / project
            path = p.parent / "bin" / "Release" / tfm / ("Community." + p.stem + ".xml")
            xml = ET.parse(path)
            for member in xml.iter("member"):
                blocks = []
                for example in member.findall("./example"):
                    examples += 1
                    code_nodes = example.findall("code")
                    if not code_nodes:
                        code_nodes = [c for c in example.findall("c") if (c.text or "").startswith("JsonSerializer.")]
                    if not code_nodes:
                        raise RuntimeError(f"Unhandled example in {member.attrib['name']}")
                    for node in code_nodes:
                        body = (node.text or "").strip()
                        if node.get("language") == "json":
                            json.loads(body)
                            json_blocks += 1
                        elif node.get("language") is None and body.startswith('"'):
                            json.loads("{" + body + "}")
                            json_blocks += 1
                        elif node.get("language") in (None, "csharp"):
                            blocks.append(node)
                        else:
                            raise RuntimeError(f"Unhandled language in {member.attrib['name']}")
                if member.get("name", "").startswith("M:Community.Zabbix.ZabbixTimePeriod.Create("):
                    blocks += [c for c in member.findall("./param/c") if "Range.Create" in (c.text or "")]
                for code in blocks:
                    name = member.attrib["name"]
                    text = "".join(code.itertext()).strip()
                    if code.tag == "code" and (code.get("language") is None or text.startswith(DECLARATIONS)):
                        i = len(names)
                        (root / f"s{i}.cs").write_text(registration_example(text, i))
                        names.append(name)
                        continue
                    if code.tag == "c":
                        text += ";"
                    field = ""
                    if text.startswith("static readonly "):
                        field, _, text = text.partition("\n")
                    context = surrounding_code(name, text)
                    if code.tag == "c" and text.startswith("JsonSerializer."):
                        context.extend(["ZabbixHostCreateRequest request", "string text"])
                    i = len(names)
                    snippet = ("static class Snippet" + str(i) + " { " + field + "\nstatic async Task Example(" +
                               ", ".join(context) + ") {\n" + text + "\n} }\n")
                    (root / f"s{i}.cs").write_text(snippet)
                    names.append(name)
        print(tfm, examples, "XML examples,", json_blocks, "JSON blocks parsed")
        if examples < 466 or len(names) < 464:
            raise RuntimeError("Fewer fragments than the audited baseline. Recheck XML inputs and selectors.")
        for assembly in sorted(assemblies.glob("*.dll")):
            if assembly.name.startswith(("Community.Zabbix.", "Microsoft.Extensions.", "Microsoft.EntityFrameworkCore",
                                         "Polly", "OpenTelemetry", "Npgsql")):
                references.append(f'<Reference Include="{assembly.stem}"><HintPath>{assembly.resolve()}</HintPath></Reference>')
        (root / "Imports.cs").write_text("".join("global using " + ns + ";\n" for ns in refs))
        (root / "Fixtures.cs").write_text(FIXTURES)
        (root / "Examples.csproj").write_text(
            '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>'
            f'<TargetFramework>{tfm}</TargetFramework><ImplicitUsings>enable</ImplicitUsings>'
            '<EnableNETAnalyzers>false</EnableNETAnalyzers></PropertyGroup><ItemGroup>'
            '<FrameworkReference Include="Microsoft.AspNetCore.App"/>' +
            "".join(references) + "</ItemGroup></Project>")
        result = subprocess.run(["dotnet", "build", str(root / "Examples.csproj"), "-v:q",
                                 "--configfile", str(Path("nuget.config").resolve())],
                                text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        diagnostics = {}
        for line in result.stdout.splitlines():
            if ": error " not in line:
                continue
            m = re.search(r"\bs(\d+)\.cs\(.*?error (CS\d+): (.*?) \[", line)
            if not m:
                raise RuntimeError(line)
            diagnostics.setdefault(int(m[1]), (m[2], m[3]))
        if result.returncode and not diagnostics:
            raise RuntimeError(result.stdout[-1000:])
        if any(e in {"CS0106", "CS1002", "CS1513"} for e, _ in diagnostics.values()):
            raise RuntimeError("Fix fragment wrapping before interpreting compiler diagnostics.")
        print(tfm, len(names), "fragments,", len(names) - len(diagnostics), "compile, first errors",
              Counter(error for error, _ in diagnostics.values()))
        for i, (error, message) in sorted(diagnostics.items()):
            print(i, names[i].partition("(")[0], error, message)
        return len(diagnostics)


if __name__ == "__main__":
    raise SystemExit(int(sum(compile_examples(target) for target in ("net10.0", "net11.0")) > 0))
