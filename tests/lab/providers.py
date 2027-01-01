# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0

"""Add isolated history and mobile fixtures to a newly rendered lab pod. See docs/TESTING.md."""

import json
from pathlib import Path
import subprocess
import sys
import time

import yaml


# Elasticsearch 7.17.29 for 7.x, 8.19.8 for 8.0. Only the pod's loopback can reach either fixture.
ELASTIC = "docker.elastic.co/elasticsearch/elasticsearch@sha256:"
ES7 = "01126a41bb0faf36039fc92d628dc3c3c7a6c487811049d9509545d34be04b92"
ES8 = "f534d32743ef7aaf051687471611626c4c1796c07f43b34f6873600c13f8eeba"
PYTHON = "docker.io/library/python@sha256:2055081c860db8c842b663415b795b026e7e5cc63b59c5193fcc9997713ea5b8"
URL = "http://127.0.0.1:9200"


def environment(**settings):
    return [{"name": name, "value": value} for name, value in settings.items()]


def render(path):
    pod = yaml.safe_load(path.read_text())
    containers = pod["spec"]["containers"]
    by_name = {c["name"]: c for c in containers}
    server = by_name["server"]["env"]
    web = by_name["web"]["env"]
    current = pod["metadata"]["labels"]["zabbix-version"] == "8.0"
    containers.append({
        "name": "elastic",
        "image": ELASTIC + (ES8 if current else ES7),
        "env": environment(
            ES_JAVA_OPTS="-Xms384m -Xmx384m -XX:ActiveProcessorCount=2",
            ES_SETTING_DISCOVERY_TYPE="single-node",
            ES_SETTING_NETWORK_HOST="127.0.0.1",
            ES_SETTING_XPACK_SECURITY_ENABLED="false",
            ES_SETTING_XPACK_ML_ENABLED="false",
            ES_SETTING_INGEST_GEOIP_DOWNLOADER_ENABLED="false",
            # Use free space thresholds for the small lab index even on a large shared disk.
            ES_SETTING_CLUSTER_ROUTING_ALLOCATION_DISK_WATERMARK_LOW="16gb",
            ES_SETTING_CLUSTER_ROUTING_ALLOCATION_DISK_WATERMARK_HIGH="12gb",
            ES_SETTING_CLUSTER_ROUTING_ALLOCATION_DISK_WATERMARK_FLOOD__STAGE="8gb",
        ),
    })
    if current:
        provider = {"provider": "elasticsearch", "url": URL, "types": ["str"]}
        server.extend(environment(ZBX_HISTORYPROVIDER_0=json.dumps(provider), ZBX_ENABLEMOBILEDEVICES="1",
                                  ZBX_BRIDGEADAPTERURL="http://127.0.0.1:10054/rpc"))
        web.extend(environment(ZBX_HISTORYPROVIDERS=json.dumps([provider])))
        containers.append({
            "name": "bridge",
            "image": PYTHON,
            "command": ["python", "-c", Path(__file__).with_name("mobile-bridge.py").read_text()],
        })
    else:
        server.extend(environment(ZBX_HISTORYSTORAGEURL=URL, ZBX_HISTORYSTORAGETYPES="str"))
        web.extend(environment(ZBX_HISTORYSTORAGEURL=URL, ZBX_HISTORYSTORAGETYPES='["str"]'))
    path.write_text(yaml.safe_dump(pod, sort_keys=False))


def index(pod):
    # Only character history moves. Set up its mapping before starting the tests, with no
    # replicas on this single node. Zabbix writes directly to str with date indexing off.
    curl = ["podman", "exec", pod + "-elastic", "curl", "-fsS"]
    for _ in range(90):
        if subprocess.run(curl + [URL], capture_output=True).returncode == 0:
            break
        time.sleep(2)
    else:
        raise SystemExit(f"Elasticsearch did not become ready in {pod}")
    schema = {
        "settings": {"number_of_shards": 1, "number_of_replicas": 0},
        "mappings": {"properties": {
            "itemid": {"type": "long"},
            "clock": {"type": "date", "format": "epoch_second"},
            "value": {"type": "text", "index": False, "fields": {"analyzed": {"type": "text", "analyzer": "standard"}}},
        }},
    }
    subprocess.run(curl + ["-XPUT", URL + "/str", "-H", "Content-Type: application/json", "-d", json.dumps(schema)],
                   stdout=subprocess.DEVNULL, check=True)


if __name__ == "__main__":
    if sys.argv[1] == "render":
        render(Path(sys.argv[2]))
    elif sys.argv[1] == "index":
        index(sys.argv[2])
    else:
        raise SystemExit("Expected render <manifest> or index <pod>")
