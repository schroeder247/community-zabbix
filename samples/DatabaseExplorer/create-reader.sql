-- This Source Code Form is subject to the terms of the Mozilla Public
-- License, v. 2.0. If a copy of the MPL was not distributed with this
-- file, You can obtain one at https://mozilla.org/MPL/2.0/.
-- SPDX-FileCopyrightText: 2026 Community Zabbix contributors
-- SPDX-License-Identifier: MPL-2.0

-- A role that reads what the DatabaseExplorer sample maps, and nothing else. Zabbix keeps secrets in its tables (pre-shared
-- keys, item passwords, secret macros), so hosts and items are granted by column.
-- Run it as the database's owner:  psql -v password=<a password> -f create-reader.sql
\set ON_ERROR_STOP on
CREATE ROLE zabbix_reader LOGIN PASSWORD :'password';
ALTER ROLE zabbix_reader SET default_transaction_read_only = on;
ALTER ROLE zabbix_reader SET statement_timeout = '30s';

GRANT SELECT (hostid, host, status, flags) ON hosts TO zabbix_reader;
GRANT SELECT (itemid, hostid, key_, delay, history, value_type, status, flags) ON items TO zabbix_reader;
GRANT SELECT (triggerid, description, priority) ON triggers TO zabbix_reader;
GRANT SELECT ON functions, events, history, history_uint, history_str, history_text, history_log TO zabbix_reader;
