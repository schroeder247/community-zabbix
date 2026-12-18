#!/usr/bin/env bash
# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#
# Regenerates the Zabbix templates in templates/ from their generators in the test project (tests/Zabbix.Tests/
# DotNetTemplate.cs and AspNetCoreTemplate.cs over ZabbixTemplateModel.cs, docs/adr/0016-dotnet-application-monitoring.md
# §4): it builds the test project and runs each template's file test with ZABBIX_WRITE_TEMPLATES=1, which writes each
# template where the test reads it. Run without the variable, in CI and in the inner loop, the same tests fail while a
# committed template differs from what its generator writes. The generators take the keys from the package, the version
# from Directory.Build.props, and the trademark notice from ZabbixTrademarkNotice, so a release commit that changes the
# version regenerates them too.
#
#   tools/regenerate-templates.sh            regenerate; review `git diff templates/`
#   tools/regenerate-templates.sh --check    fail when a committed template differs from what the generator writes
#
# Needs the .NET SDK global.json pins.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
check=false
for argument in "$@"; do
  case "$argument" in
    --check) check=true ;;
    *) echo "regenerate-templates: unknown argument '$argument' (usage: tools/regenerate-templates.sh [--check])" >&2; exit 2 ;;
  esac
done

dotnet build "$root/tests/Zabbix.Tests/Zabbix.Tests.csproj" --nologo -v quiet
run=("$root/tests/Zabbix.Tests/bin/Debug/net10.0/Zabbix.Tests"
  --filter-method Community.Zabbix.Tests.DotNetTemplateTests.The_committed_template_is_the_generator_s
  --filter-method Community.Zabbix.Tests.AspNetCoreTemplateTests.The_committed_template_is_the_generator_s)

if $check; then
  "${run[@]}"
  echo "regenerate-templates: the committed templates are what their generators write"
else
  ZABBIX_WRITE_TEMPLATES=1 "${run[@]}"
  git -C "$root" status --short -- templates/
fi
