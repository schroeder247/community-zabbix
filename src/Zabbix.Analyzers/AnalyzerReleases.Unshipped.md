; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|--------------------
ZBX2001 | Compatibility | Warning | A member arrived in a later Zabbix version than the project targets
ZBX2002 | Compatibility | Warning | A member is gone in the Zabbix version the project targets
ZBX2003 | Compatibility | Warning | ZabbixServerVersion is not a Zabbix version
ZBX2004 | Usage | Warning | A query's tag conditions can't be sent in one Zabbix get
ZBX2005 | Usage | Warning | A call added to a batch is made on another client
