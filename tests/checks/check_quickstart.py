# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
"""Build and run SDK chapter 1 against the three disposable labs, with an optional canceled send.

Run from this reviewed checkout only. Compiles and executes the Markdown code using the local
RC packages. Creates a group, host and item per run and removes remaining fixtures by ID.
"""
import argparse
from http.client import HTTPConnection
import json
import os
from pathlib import Path
import re
import subprocess
import tempfile
import uuid
import xml.etree.ElementTree as ET
from zipfile import ZipFile


def exercise(program, state, port, trapper, prefix, cancel, sample, conflict):
    token = state / f"token-{port}"

    def rpc(method, params):
        connection = HTTPConnection("127.0.0.1", port, timeout=20)
        try:
            body = {"jsonrpc": "2.0", "id": 1, "method": method, "params": params}
            connection.request("POST", "/api_jsonrpc.php", json.dumps(body),
                               {"Content-Type": "application/json", "Authorization": "Bearer " + token.read_text().strip()})
            data = json.loads(connection.getresponse().read())
            if "result" not in data:
                raise RuntimeError(f"{method} failed")
            return data["result"]
        finally:
            connection.close()

    def fixtures():
        hosts = rpc("host.get", {"filter": {"host": prefix + "gs-web-01"}, "output": ["hostid"]})
        groups = rpc("hostgroup.get", {"filter": {"name": prefix + "Getting started"}, "output": ["groupid"]})
        return [h["hostid"] for h in hosts], [g["groupid"] for g in groups]

    if any(fixtures()):
        raise RuntimeError("Expected unused lab names")
    existing = []
    try:
        if conflict:
            # Only the harness owns this disabled host. The chapter may remove its new group, never this host.
            group, = rpc("hostgroup.get", {"filter": {"name": "Linux servers"}, "output": ["groupid"]})
            existing = rpc("host.create", {"host": prefix + "gs-web-01", "status": 1,
                                           "groups": [{"groupid": group["groupid"]}]})["hostids"]
            if len(existing) != 1:
                raise RuntimeError("Failed to create the control host")
        command = ["dotnet", str(program), f"http://localhost:{port}/", str(token), f"localhost:{trapper}"]
        if sample:
            command.append(prefix)
        result = subprocess.run(command, timeout=200, text=True, stdout=subprocess.PIPE)
        print(result.stdout.strip())
        if result.returncode != int(cancel or conflict):
            raise RuntimeError(f"Unexpected program exit {result.returncode}")
        expected = ["the server took no value", "deleted"] if cancel else [
            "sent:   processed=1 failed=0", "read:   42 at", "error:  Validation:", "deleted"]
        if conflict:
            expected = ["deleted"]
        if any(line not in result.stdout for line in expected):
            raise RuntimeError("Expected output missing")
    finally:
        hosts, groups = fixtures()
        print(f"port {port}, before harness cleanup: {len(hosts)} host(s), {len(groups)} group(s)")
        if hosts:
            rpc("host.delete", hosts)
        if groups:
            rpc("hostgroup.delete", groups)
        if any(fixtures()):
            raise RuntimeError("Harness cleanup failed")
    return hosts != existing or bool(groups)


servers = {"7.0": (18070, 18051), "7.4": (18074, 18053), "8.0": (18080, 18052)}
parser = argparse.ArgumentParser()
parser.add_argument("--server", choices=servers, help="limit the check to one lab server")
parser.add_argument("--feed", type=Path, required=True, help="directory containing freshly packed RC packages")
parser.add_argument("--lab-state", type=Path, required=True, help="disposable lab state directory")
failures = parser.add_mutually_exclusive_group()
failures.add_argument("--existing-host", action="store_true", help="force a partial create and verify the existing host survives")
failures.add_argument("--cancel", action="store_true", help="inject cancellation before the first send")
parser.add_argument("--sample", action="store_true", help="use the companion GettingStarted sample as the control")
args = parser.parse_args()
with ZipFile(next(args.feed.glob("Community.Zabbix.Sdk.*.nupkg"))) as package:
    version = ET.fromstring(package.read("Community.Zabbix.Sdk.nuspec")).findtext("{*}metadata/{*}version")
    if not version:
        raise RuntimeError("Missing SDK package version")
chapter = Path("docs/sdk/01-quickstart.md").read_text().split("\n## Run it\n")[0]
parts = re.findall(r"^```csharp\n(.*?)^```", chapter, re.M | re.S)
if len(parts) != 7:
    raise RuntimeError("Recheck how chapter 1 assembles the program")
source = "\n".join(parts)
prefix = "zbx-it-check-" + uuid.uuid4().hex + "-"
if args.sample:
    source = Path("samples/GettingStarted/Program.cs").read_text()
else:
    for name in ("gs-web-01", "Getting started"):
        if '"' + name + '"' not in source:
            raise RuntimeError("Review the fixture names")
        source = source.replace('"' + name + '"', '"' + prefix + name + '"')
if args.cancel:
    start = "using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(2));"
    if source.count(start) != 1:
        raise RuntimeError("Review the cancellation point")
    source = source.replace(start, start + "\nstop.Cancel();")

with tempfile.TemporaryDirectory() as directory:
    root = Path(directory)
    env = dict(os.environ, NUGET_PACKAGES=str(root / "cache"))

    def run(*command):
        subprocess.run(["dotnet", *command], cwd=root, env=env, check=True)

    run("new", "console", "-o", "Hello", "--no-restore")
    run("new", "nugetconfig", "-o", "Hello")
    run("nuget", "add", "source", str(args.feed.resolve()), "--name", "zabbix-local",
        "--configfile", "Hello/nuget.config")
    for package in ("Sdk", "Wire"):
        run("add", "Hello", "package", "Community.Zabbix." + package, "--version", version)
    (root / "Hello/Program.cs").write_text(source)
    run("build", "Hello", "-c", "Release", "-o", "app")
    failed = [exercise(root / "app/Hello.dll", args.lab_state, port, trapper, prefix, args.cancel, args.sample, args.existing_host)
                for port, trapper in ([servers[args.server]] if args.server else servers.values())]
    raise SystemExit(int(any(failed)))
