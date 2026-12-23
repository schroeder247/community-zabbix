#!/usr/bin/env bash
# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#
# At every start of the codespace (devcontainer.json, postStartCommand): waits for the lab's API, makes an API token for
# Admin unless the saved one still works, and writes the settings the samples and the learning paths read to
# ~/.zabbix-lab/env, which bash and PowerShell load: ZABBIX_URL, ZABBIX_SERVER and ZABBIX_API_TOKEN. The token is in
# ~/.zabbix-lab/token. The lab is a throwaway server, with Zabbix's default Admin password.
set -euo pipefail

state="$HOME/.zabbix-lab"
api="http://localhost:8080/api_jsonrpc.php"
mkdir -p "$state"
chmod 700 "$state"

rpc() { # rpc <json> [token]
  curl --silent --show-error --max-time 30 -H 'Content-Type: application/json-rpc' ${2:+-H "Authorization: Bearer $2"} -d "$1" "$api"
}

# The frontend answers before the server has created the database: wait for a read that works.
for attempt in $(seq 1 150); do
  if rpc '{"jsonrpc":"2.0","method":"user.login","params":{"username":"Admin","password":"zabbix"},"id":1}' 2>/dev/null | grep -q '"result":"'; then
    break
  fi
  [[ $attempt -lt 150 ]] || { echo "post-start: the lab's API at $api didn't answer in 5 minutes; see docker logs" >&2; exit 1; }
  sleep 2
done

token=""
[[ -s "$state/token" ]] && token="$(cat "$state/token")"
if [[ -z "$token" ]] || ! rpc '{"jsonrpc":"2.0","method":"host.get","params":{"countOutput":true},"id":1}' "$token" | grep -q '"result":"'; then
  session="$(rpc '{"jsonrpc":"2.0","method":"user.login","params":{"username":"Admin","password":"zabbix"},"id":1}' | sed -n 's/.*"result":"\([0-9a-f]*\)".*/\1/p')"
  tokenid="$(rpc "{\"jsonrpc\":\"2.0\",\"method\":\"token.create\",\"params\":{\"name\":\"codespace-$(date +%s)\",\"userid\":\"1\"},\"id\":2}" "$session" | sed -n 's/.*"tokenids":\["\([0-9]*\)"\].*/\1/p')"
  token="$(rpc "{\"jsonrpc\":\"2.0\",\"method\":\"token.generate\",\"params\":[\"$tokenid\"],\"id\":3}" "$session" | sed -n 's/.*"token":"\([0-9a-f]*\)".*/\1/p')"
  rpc '{"jsonrpc":"2.0","method":"user.logout","params":[],"id":4}' "$session" >/dev/null || true
  [[ -n "$token" ]] || { echo "post-start: the lab answered, but no API token could be made" >&2; exit 1; }
  (umask 077; printf '%s\n' "$token" >"$state/token")
fi

cat >"$state/env" <<ENV
export ZABBIX_URL=http://localhost:8080/
export ZABBIX_SERVER=localhost
export ZABBIX_API_TOKEN="\$(cat "$state/token")"
ENV
grep -qF '.zabbix-lab/env' "$HOME/.bashrc" 2>/dev/null || printf '\n[ -f ~/.zabbix-lab/env ] && . ~/.zabbix-lab/env\n' >>"$HOME/.bashrc"

profile="$HOME/.config/powershell/profile.ps1"
mkdir -p "$(dirname "$profile")"
grep -qF 'zabbix-lab' "$profile" 2>/dev/null || cat >>"$profile" <<'PS1'
# The codespace's lab (.devcontainer/post-start.sh): what the samples and the learning paths read.
$env:ZABBIX_URL = 'http://localhost:8080/'
$env:ZABBIX_SERVER = 'localhost'
if (Test-Path ~/.zabbix-lab/token) { $env:ZABBIX_API_TOKEN = (Get-Content ~/.zabbix-lab/token -Raw).Trim() }
PS1
echo "post-start: the lab answers at http://localhost:8080/ (Admin, zabbix); the API token is in $state/token"
