// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Tests;

/// <summary>
/// Proxy configuration replies captured from live Zabbix servers (one host, then a second host added), trimmed to the tables the SDK reads; field lists and row shapes are the servers' own.
/// </summary>
internal static class ProxyConfigFixtures
{
    /// <summary>8.0.0rc1, revision 0 asked: a full sync of one host and its trapper item (trapper_hosts defaulted to {$TRAPPER.ALLOWED_HOSTS}).</summary>
    public const string Full80 = """
        {"full_sync":1,"config_revision":1793,"data":{"hosts":{"fields":["hostid","host","status","ipmi_authtype","ipmi_privilege","ipmi_username","ipmi_password","name","tls_connect","tls_accept","tls_issuer","tls_subject","tls_psk_identity","tls_psk"],"data":[[10828,"zbx-proxy-h1",0,-1,2,"","","zbx-proxy-h1",1,1,"","","",""]]},"items":{"fields":["itemid","type","snmp_oid","hostid","key_","delay","history","status","value_type","trapper_hosts","logtimefmt","params","ipmi_sensor","authtype","username","password","publickey","privatekey","flags","interfaceid","inventory_link","jmx_endpoint","master_itemid","timeout","url","query_fields","posts","status_codes","follow_redirects","post_type","http_proxy","headers","retrieve_mode","request_method","output_format","ssl_cert_file","ssl_key_file","ssl_key_password","verify_peer","verify_host","allow_traps"],"data":[[71029,2,"",10828,"zbx.trap","0","31d",0,4,"{$TRAPPER.ALLOWED_HOSTS}","","","",0,"","","","",0,null,0,"",null,"","","","","200",1,0,"","",0,0,0,"","","",0,0,0]]},"globalmacro":{"fields":["globalmacroid","macro","value","type"],"data":[[2,"{$SNMP_COMMUNITY}","public",0],[3,"{$TRAPPER.ALLOWED_HOSTS}","127.0.0.1,::1",0]]},"hosts_templates":{"fields":["hosttemplateid","hostid","templateid","link_type"],"data":[]},"hostmacro":{"fields":["hostmacroid","hostid","macro","value","type","automatic"],"data":[]}}}
        """;

    /// <summary>8.0.0rc1, the revision above asked after a second host was added: only that host and its item.</summary>
    public const string Delta80 = """
        {"config_revision":1795,"data":{"hosts":{"fields":["hostid","host","status","ipmi_authtype","ipmi_privilege","ipmi_username","ipmi_password","name","tls_connect","tls_accept","tls_issuer","tls_subject","tls_psk_identity","tls_psk"],"data":[[10829,"zbx-proxy-h2",0,-1,2,"","","zbx-proxy-h2",1,1,"","","",""]]},"items":{"fields":["itemid","type","snmp_oid","hostid","key_","delay","history","status","value_type","trapper_hosts","logtimefmt","params","ipmi_sensor","authtype","username","password","publickey","privatekey","flags","interfaceid","inventory_link","jmx_endpoint","master_itemid","timeout","url","query_fields","posts","status_codes","follow_redirects","post_type","http_proxy","headers","retrieve_mode","request_method","output_format","ssl_cert_file","ssl_key_file","ssl_key_password","verify_peer","verify_host","allow_traps"],"data":[[71042,2,"",10829,"zbx.trap2","0","31d",0,4,"{$TRAPPER.ALLOWED_HOSTS}","","","",0,"","","","",0,null,0,"",null,"","","","","200",1,0,"","",0,0,0,"","","",0,0,0]]},"globalmacro":{"fields":["globalmacroid","macro","value","type"],"data":[[2,"{$SNMP_COMMUNITY}","public",0],[3,"{$TRAPPER.ALLOWED_HOSTS}","127.0.0.1,::1",0]]}}}
        """;

    /// <summary>7.0.31, revision 0 asked: a full sync of one host and its trapper item (trapper_hosts empty).</summary>
    public const string Full70 = """
        {"full_sync":1,"config_revision":1798,"data":{"hosts":{"fields":["hostid","host","status","ipmi_authtype","ipmi_privilege","ipmi_username","ipmi_password","name","tls_connect","tls_accept","tls_issuer","tls_subject","tls_psk_identity","tls_psk"],"data":[[10701,"zbx-proxy-h1",0,-1,2,"","","zbx-proxy-h1",1,1,"","","",""]]},"items":{"fields":["itemid","type","snmp_oid","hostid","key_","delay","history","status","value_type","trapper_hosts","logtimefmt","params","ipmi_sensor","authtype","username","password","publickey","privatekey","flags","interfaceid","inventory_link","jmx_endpoint","master_itemid","timeout","url","query_fields","posts","status_codes","follow_redirects","post_type","http_proxy","headers","retrieve_mode","request_method","output_format","ssl_cert_file","ssl_key_file","ssl_key_password","verify_peer","verify_host","allow_traps"],"data":[[50823,2,"",10701,"zbx.trap","0","31d",0,4,"","","","",0,"","","","",0,null,0,"",null,"","","","","200",1,0,"","",0,0,0,"","","",0,0,0]]},"globalmacro":{"fields":["globalmacroid","macro","value","type"],"data":[[2,"{$SNMP_COMMUNITY}","public",0]]},"hosts_templates":{"fields":["hosttemplateid","hostid","templateid","link_type"],"data":[]},"hostmacro":{"fields":["hostmacroid","hostid","macro","value","type","automatic"],"data":[]}}}
        """;

    /// <summary>
    /// 7.0.33, a full sync's hosts, interfaces and discovery rules: a host with three interfaces and one with none, and
    /// three enabled rules (a fourth, disabled, is not in it). 7.4.17 and 8.0.0 answered the same tables with the same columns.
    /// </summary>
    public const string Discovery70 = """
        {"full_sync":1,"config_revision":37,"data":{"hosts":{"fields":["hostid","host","status","ipmi_authtype","ipmi_privilege","ipmi_username","ipmi_password","name","tls_connect","tls_accept","tls_issuer","tls_subject","tls_psk_identity","tls_psk"],"data":[[10683,"h",0,-1,2,"","","h",1,1,"","","",""],[10684,"noif",0,-1,2,"","","noif",1,1,"","","",""]]},"interface":{"fields":["interfaceid","hostid","main","type","useip","ip","dns","port","available"],"data":[[31,10683,1,1,1,"192.0.2.5","","10050",0],[32,10683,0,1,0,"","dev.example","{$PORT}",0],[33,10683,1,2,1,"192.0.2.5","","161",0]]},"interface_snmp":{"fields":["interfaceid","version","bulk","community","securityname","securitylevel","authpassphrase","privpassphrase","authprotocol","privprotocol","contextname","max_repetitions"],"data":[[33,2,1,"{$SNMP_COMMUNITY}","",0,"","",0,0,"",10]]},"drules":{"fields":["druleid","name","iprange","delay","concurrency_max"],"data":[[7,"one","192.0.2.1-9,198.51.100.0/24","30s",0],[8,"two","192.0.2.1-9,198.51.100.0/24","30s",5],[10,"macro","192.0.2.1-9,198.51.100.0/24","{$D}",0]]},"dchecks":{"fields":["dcheckid","druleid","type","key_","snmp_community","ports","snmpv3_securityname","snmpv3_securitylevel","snmpv3_authpassphrase","snmpv3_privpassphrase","uniq","snmpv3_authprotocol","snmpv3_privprotocol","snmpv3_contextname","host_source","name_source","allow_redirect"],"data":[[9,7,9,"acme.name","","7100,7200-7210","",0,"","",0,0,0,"",3,0,0],[10,7,9,"acme.model","","7100","",0,"","",0,0,0,"",1,0,0],[11,8,11,"1.3.6.1.2.1.1.1.0","{$SNMP_COMMUNITY}","161","",0,"","",0,0,0,"",1,0,0],[12,8,12,"","","0","",0,"","",0,0,0,"",1,0,1],[14,10,12,"","","0","",0,"","",0,0,0,"",1,0,0]]}}}
        """;

    /// <summary>7.0.33, after a rule was disabled, another deleted, and the first host lost an interface and moved another.</summary>
    public const string DiscoveryDelta70 = """
        {"config_revision":55,"data":{"hosts":{"fields":["hostid","host","status","ipmi_authtype","ipmi_privilege","ipmi_username","ipmi_password","name","tls_connect","tls_accept","tls_issuer","tls_subject","tls_psk_identity","tls_psk"],"data":[[10683,"h",0,-1,2,"","","h",1,1,"","","",""]]},"interface":{"fields":["interfaceid","hostid","main","type","useip","ip","dns","port","available"],"data":[[31,10683,1,1,1,"192.0.2.99","","10050",0],[33,10683,1,2,1,"192.0.2.5","","161",0]]},"drules":{"fields":["druleid","name","iprange","delay","concurrency_max"],"data":[[10,"macro","192.0.2.1-9,198.51.100.0/24","{$D}",0]]},"dchecks":{"fields":["dcheckid","druleid","type","key_","snmp_community","ports","snmpv3_securityname","snmpv3_securitylevel","snmpv3_authpassphrase","snmpv3_privpassphrase","uniq","snmpv3_authprotocol","snmpv3_privprotocol","snmpv3_contextname","host_source","name_source","allow_redirect"],"data":[[14,10,12,"","","0","",0,"","",0,0,0,"",1,0,0]]}}}
        """;

    /// <summary>7.0.33, after the last rule was deleted: both tables, without rows.</summary>
    public const string DiscoveryGone70 = """
        {"config_revision":61,"data":{"drules":{"fields":["druleid","name","iprange","delay","concurrency_max"],"data":[]},"dchecks":{"fields":["dcheckid","druleid","type","key_","snmp_community","ports","snmpv3_securityname","snmpv3_securitylevel","snmpv3_authpassphrase","snmpv3_privpassphrase","uniq","snmpv3_authprotocol","snmpv3_privprotocol","snmpv3_contextname","host_source","name_source","allow_redirect"],"data":[]}}}
        """;
}
