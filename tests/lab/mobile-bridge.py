# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0

"""Only the two bridge RPCs the disposable 8.0 server needs. No mobile service or push delivery."""

from http.server import BaseHTTPRequestHandler, HTTPServer
import json
import secrets


class Bridge(BaseHTTPRequestHandler):
    def do_POST(self):
        rpc = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        method = rpc["method"]
        if self.path != "/rpc" or not rpc["params"]["device_id"] or method not in ("device.init", "device.deactivate"):
            self.send_error(400)
            return

        # trapper_device_management.c passes the adapter key through as an object. No cipher is used
        # here. The client under test supplies its own two real public keys to device.onboard.
        result = {}
        if method == "device.init":
            result = {
                "enrollment_token": secrets.token_hex(24),
                "adapter_enc_key": {"kty": "EC", "crv": "P-256", "kid": "test-key"},
                "bridge_url": "https://bridge.invalid/enroll",
            }
        data = json.dumps({"jsonrpc": "2.0", "result": result, "id": rpc["id"]}).encode()
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def log_message(self, *args):
        pass


HTTPServer(("127.0.0.1", 10054), Bridge).serve_forever()
