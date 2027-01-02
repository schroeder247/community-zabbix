# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#
# Writes MAPPING.md: every get in schema/zabbix-api.json, and the C# each of its parameters becomes in a typed query
# (ADR 0032). The facts the schema doesn't hold yet (a range's bounds, whether a boolean is read both ways) are the
# tables below, read from Zabbix 8.0.0's ui/include/classes/api/services/*.php and checked against 7.0.32 for the
# ranges. In the SDK they belong in schema/overlay.json, where the generator reads reviewed facts.
#
#   python3 map_gets.py ../../../schema/zabbix-api.json > MAPPING.md
import json
import sys

# (from, till) -> per method: (from bound, till bound, C# member, source line)
RANGES = {
    ("time_from", "time_till"): {
        "alert.get": (">", "<", "Clock", "CAlert.php 324, 329"),
        "auditlog.get": (">=", "<=", "Clock", "CAuditLog.php 119, 123"),
        "event.get": (">=", "<=", "Clock", "CEvent.php 441, 446"),
        "problem.get": (">=", "<=", "Clock", "CProblem.php 270, 275"),
        "history.get": (">=", "<=", "Clock", "CHistory.php 268, 272; time_from is raised to the housekeeping limit (179)"),
        "trend.get": (">=", "<=", "Clock", "CTrend.php 132, 136; rounded out to whole hours (244-258)"),
        "apmlog.get": (">=", "<", "Timestamp", "CApmLog.php 134, 135"),
        "apmspan.get": (">=", "<", "Timestamp", "CApmSpan.php 135, 136"),
        "apmmetric.get": (">=", "<", "Timestamp", "CApmMetric.php 236, 239 (guess: same as logs)"),
        "apmtrace.get": (">=", "<", "Timestamp", "CApmTrace.php 144, 145 (guess: same as spans)"),
    },
    ("eventid_from", "eventid_till"): {
        "event.get": (">=", "<=", "EventId", "CEvent.php 451, 456"),
        "problem.get": (">=", "<=", "EventId", "CProblem.php 280, 285"),
    },
    ("lastChangeSince", "lastChangeTill"): {
        "trigger.get": (">", "<", "LastChange", "CTrigger.php 280, 286"),
    },
    ("min_duration", "max_duration"): {
        "apmspan.get": (">=", "<=", "Duration", "CApmSpan.php 179, 185"),
        "apmtrace.get": (">=", "<=", "Duration", "CApmTrace.php 167"),
    },
}
# one-sided bounds
LOWER_ONLY = {("trigger.get", "min_severity"): "Severity >= (CTrigger.php 446)",
              ("triggerprototype.get", "min_severity"): "Severity >= (CTriggerPrototype.php 334)"}
# not a field's range: a method on the Where view
METHODS = {
    ("event.get", "problem_time_from"): "e.ProblemDuring(from, till): the problem was open at some point in [from, till] (CEvent.php 296-319)",
    ("event.get", "problem_time_till"): None,
    ("token.get", "valid_at"): "t.IsValidAt(time): expires_at = 0 or > time (CToken.php 109)",
    ("token.get", "expired_at"): "t.IsExpiredAt(time): expires_at != 0 and <= time (CToken.php 115)",
    ("apmlog.get", "with_flags_on"): "l.TraceFlags.HasAll(flags) (CApmLog.php 151)",
    ("apmlog.get", "with_flags_off"): "l.TraceFlags.HasNone(flags) (CApmLog.php 157)",
    ("apmmetric.get", "with_flags_on"): "m.Flags.HasAll(flags)",
    ("apmmetric.get", "with_flags_off"): "m.Flags.HasNone(flags)",
    ("event.get", "groupBy"): "CountByAsync(e => e.Field): countOutput with groupBy",
    ("item.get", "host"): "i.HostTechnicalName == name",
    ("item.get", "group"): "i.GroupName == name",
    ("trigger.get", "host"): "t.HostTechnicalName == name",
    ("trigger.get", "group"): "t.GroupName == name",
    ("triggerprototype.get", "host"): "t.HostTechnicalName == name",
    ("triggerprototype.get", "group"): "t.GroupName == name",
}
# booleans read both ways: "x !== null" then "x ? ... : ..." (the rest of the conditions are presence flags)
SWITCHES = {
    "acknowledged", "suppressed", "symptom", "inherited", "templated", "expired", "dependent", "maintenance",
}
SWITCH_METHODS = {"discoveryrule.get", "discoveryruleprototype.get", "event.get", "problem.get", "graph.get",
                  "graphprototype.get", "hostprototype.get", "item.get", "itemprototype.get", "report.get",
                  "trigger.get", "triggerprototype.get", "usermacro.get"}
SWITCH_EXTRA = {("item.get", "monitored"), ("item.get", "with_triggers"), ("itemprototype.get", "monitored"),
                ("discoveryrule.get", "monitored"), ("discoveryruleprototype.get", "monitored")}
# shape the reply or widen the read: options, not conditions (Configure, or a method of their own)
OPTIONS = {"inheritedTags", "expandUrls", "expandDescription", "expandComment", "expandExpression", "getAccess",
           "current", "deep_parentids", "webitems", "limitSelects", "preservekeys", "editable", "maxValueSize",
           "selectStatusTimeline", "nopermissions"}
GRAMMAR = {"output", "filter", "search", "searchByAny", "startSearch", "excludeSearch", "searchWildcardsEnabled",
           "sortfield", "sortorder", "limit", "countOutput", "groupCount", "searchInventory"}


def member(name: str) -> str:
    return name[:-1] if name.endswith("Ids") else name


def main() -> None:
    api = json.load(open(sys.argv[1]))
    gets = sorted((t for t in api["types"] if t.get("role") == "get" and t.get("getParameters")), key=lambda t: t["method"])
    # REUSE-IgnoreStart: the header of the page this writes, not this file's own.
    header = ["<!--", "This Source Code Form is subject to the terms of the Mozilla Public",
              "License, v. 2.0. If a copy of the MPL was not distributed with this",
              "file, You can obtain one at https://mozilla.org/MPL/2.0/.",
              "SPDX-FileCopyrightText: 2026 Community Zabbix contributors",
              "SPDX-License-Identifier: MPL-2.0", "-->"]
    # REUSE-IgnoreEnd
    out = header + [
           "# ADR 0032: every get, mapped", "",
           f"Generated by `map_gets.py` from `schema/zabbix-api.json` ({len(gets)} gets). Each row is a get parameter and what it",
           "becomes on the query's `Where` view (`h` below). Columns: **AND-only** parts can't take `||`.", "",
           "Legend: `==`/`In` list or value parameter; range `>=`... with the server's own bounds, sent exactly;",
           "flag (no `!`: Zabbix reads `false` as `true` or ignores it); switch (`x`, `!x`); tags (`h.Tags[\"k\"] == v`).", ""]
    totals: dict[str, int] = {}

    def count(kind: str) -> None:
        totals[kind] = totals.get(kind, 0) + 1

    for g in gets:
        m = g["method"]
        rows = []
        f_n, s_n, o_n = len(g.get("filterable", [])), len(g.get("searchable", [])), len(g.get("sortable", []))
        fields = {f["wire"]: f for f in g["fields"]}
        filt = "any field of the record" if f_n == 0 and "filter" in fields else f"{f_n} fields"
        rows.append(f"| filter / search / sort | `==`, `In` on {filt}; `Contains`... on {s_n}; `orderby` on {o_n} | filter, search |")
        done = set()
        for (lo, hi), per in RANGES.items():
            if m in per and lo in fields:
                fb, tb, name, src = per[m]
                rows.append(f"| `{lo}`, `{hi}` | range `h.{name}`: server compares `{fb}`, `{tb}` ({src}) | AND-only |")
                done |= {lo, hi}
                count("range")
        for wire, f in fields.items():
            if wire in done or wire in GRAMMAR or wire.startswith("select"):
                continue
            kind = f["kind"]
            if (m, wire) in LOWER_ONLY:
                rows.append(f"| `{wire}` | range, lower bound only: `h.{LOWER_ONLY[(m, wire)]}` | AND-only |"); count("range"); continue
            if (m, wire) in METHODS:
                if METHODS[(m, wire)]:
                    rows.append(f"| `{wire}` | `{METHODS[(m, wire)]}` | AND-only |"); count("method")
                continue
            if wire in OPTIONS:
                rows.append(f"| `{wire}` | option, not a condition: `Configure(q => q.{f['name']} = ...)` | |"); count("option"); continue
            if wire == "offset":
                rows.append("| `offset` | `Skip(n)`: compiles on this get, which has an offset | |"); count("skip"); continue
            if kind == "list:object:TagFilter" or (kind.startswith("list:object:") and "Attribute" in kind):
                ev = "evaltype" if wire in ("tags", "problem_tags", "service_tags") else wire + "_evaltype"
                rows.append(f"| `{wire}`, `{ev}` | tags `h.{f['name']}[\"k\"] == v`, `!=`, `Contains`, `Exists()`... | ORs within, AND-only outside |"); count("tags"); continue
            if wire.endswith("evaltype"):
                continue
            if kind == "apibool" or kind == "bool":
                if f.get("presence") or not ((wire in SWITCHES and m in SWITCH_METHODS) or (m, wire) in SWITCH_EXTRA):
                    rows.append(f"| `{wire}` | flag `h.{f['name']}` | AND-only |"); count("flag")
                else:
                    rows.append(f"| `{wire}` | switch `h.{f['name']}`, `!h.{f['name']}` | AND-only |"); count("switch")
                continue
            if kind.startswith("list:") and wire == g["object"] + "ids" if "object" in g else False:
                rows.append(f"| `{wire}` | the record's own id: `h.{member(f['name'])} == x` goes to this list; ORed with another field it stays in `filter` | filter |"); count("own id"); continue
            if kind.startswith("list:"):
                rows.append(f"| `{wire}` | `h.{member(f['name'])} == x`, `.In(...)` ({kind[5:]}) | AND-only |"); count("list"); continue
            if kind.startswith("enum:") or kind in ("string", "int", "id", "ulong"):
                rows.append(f"| `{wire}` | `h.{f['name']} == x` ({kind}) | AND-only |"); count("value"); continue
            rows.append(f"| `{wire}` | unmapped ({kind}): `Configure` | |"); count("unmapped")
        out += [f"## `{m}`", "", "| Parameter | In a query | Combines |", "| --- | --- | --- |", *rows, ""]
    out.insert(12, "Totals: " + ", ".join(f"{k} {v}" for k, v in sorted(totals.items())) + ".\n")
    print("\n".join(out))


if __name__ == "__main__":
    main()
