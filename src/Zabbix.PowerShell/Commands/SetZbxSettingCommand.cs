// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Updates the frontend's global settings (<c>settings.update</c>).</para>
/// <para type="description">
/// Each setting is a parameter, and only the ones given are changed. With <c>-PassThru</c>, writes the settings as read
/// back after the update. Supports <c>-WhatIf</c>/<c>-Confirm</c> (ConfirmImpact Medium).
/// </para>
/// </summary>
[Cmdlet(VerbsCommon.Set, "ZbxSetting", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Medium)]
[OutputType(typeof(ZabbixSettings))]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "The server stores these as text, which may be a list of schemes, hold a macro or a tile template, or be empty.")]
public sealed class SetZbxSettingCommand : ZabbixSingletonSetCmdlet<ZabbixSettingsUpdateRequest>
{
    /// <summary>The default frontend theme, such as blue-theme, dark-theme, hc-light or hc-dark; blue-theme by default (<c>default_theme</c>).</summary>
    [Parameter] public string? DefaultTheme { get; set; }

    /// <summary>The maximum number of results returned by frontend searches and filters, from 1 to 999999; 1000 by default (<c>search_limit</c>).</summary>
    [Parameter] public int? SearchLimit { get; set; }

    /// <summary>The maximum number of elements shown in a single table cell, from 1 to 99999; 50 by default (<c>max_in_table</c>).</summary>
    [Parameter] public int? MaxInTable { get; set; }

    /// <summary>How often, in seconds, the frontend checks that Zabbix server is reachable and warns when it is not; 0 turns the warning off and 10, the default, turns it on (<c>server_check_interval</c>).</summary>
    [Parameter, ZabbixDuration] public TimeSpan? ServerCheckInterval { get; set; }

    /// <summary>The working time shown in graphs, as a time period such as 1-5,09:00-18:00 (the default); user macros are allowed (<c>work_period</c>).</summary>
    [Parameter, ZabbixValue<ZabbixTimePeriod>] public ZabbixTimePeriod? WorkPeriod { get; set; }

    /// <summary>Whether PHP and SQL error details are shown to users who are not Super admins and not in a group with debug mode enabled. Off by default (<c>show_technical_errors</c>).</summary>
    [Parameter] public bool? ShowTechnicalErrors { get; set; }

    /// <summary>The maximum period of history data shown in Latest data, Web monitoring and the Data overview widget, as a time unit from 1 day to 7 days; 24h by default (<c>history_period</c>).</summary>
    [Parameter, ZabbixValue<ZabbixDuration>] public ZabbixDuration? HistoryPeriod { get; set; }

    /// <summary>The default period of the time filter, as a time unit from 1 minute to 10 years with month and year suffixes allowed; 1h by default. Must not exceed the maximum period (<c>period_default</c>).</summary>
    [Parameter, ZabbixValue<ZabbixDuration>] public ZabbixDuration? PeriodDefault { get; set; }

    /// <summary>The longest period the time filter accepts, as a time unit from 1 year to 10 years with month and year suffixes allowed; 2y by default (<c>max_period</c>).</summary>
    [Parameter, ZabbixValue<ZabbixDuration>] public ZabbixDuration? MaxPeriod { get; set; }

    /// <summary>The hexadecimal color used for the "Not classified" severity; 97AAB3 by default (<c>severity_color_0</c>).</summary>
    [Parameter, Alias("SeverityColor0"), ZabbixMapColor, ZabbixMapColorCompletions] public ZabbixColor? SeverityColorNotClassified { get; set; }

    /// <summary>The hexadecimal color used for the "Information" severity; 7499FF by default (<c>severity_color_1</c>).</summary>
    [Parameter, Alias("SeverityColor1"), ZabbixMapColor, ZabbixMapColorCompletions] public ZabbixColor? SeverityColorInformation { get; set; }

    /// <summary>The hexadecimal color used for the "Warning" severity; FFC859 by default (<c>severity_color_2</c>).</summary>
    [Parameter, Alias("SeverityColor2"), ZabbixMapColor, ZabbixMapColorCompletions] public ZabbixColor? SeverityColorWarning { get; set; }

    /// <summary>The hexadecimal color used for the "Average" severity; FFA059 by default (<c>severity_color_3</c>).</summary>
    [Parameter, Alias("SeverityColor3"), ZabbixMapColor, ZabbixMapColorCompletions] public ZabbixColor? SeverityColorAverage { get; set; }

    /// <summary>The hexadecimal color used for the "High" severity; E97659 by default (<c>severity_color_4</c>).</summary>
    [Parameter, Alias("SeverityColor4"), ZabbixMapColor, ZabbixMapColorCompletions] public ZabbixColor? SeverityColorHigh { get; set; }

    /// <summary>The hexadecimal color used for the "Disaster" severity; E45959 by default (<c>severity_color_5</c>).</summary>
    [Parameter, Alias("SeverityColor5"), ZabbixMapColor, ZabbixMapColorCompletions] public ZabbixColor? SeverityColorDisaster { get; set; }

    /// <summary>The display name of the "Not classified" severity; "Not classified" by default (<c>severity_name_0</c>).</summary>
    [Parameter, Alias("SeverityName0")] public string? SeverityNameNotClassified { get; set; }

    /// <summary>The display name of the "Information" severity; "Information" by default (<c>severity_name_1</c>).</summary>
    [Parameter, Alias("SeverityName1")] public string? SeverityNameInformation { get; set; }

    /// <summary>The display name of the "Warning" severity; "Warning" by default (<c>severity_name_2</c>).</summary>
    [Parameter, Alias("SeverityName2")] public string? SeverityNameWarning { get; set; }

    /// <summary>The display name of the "Average" severity; "Average" by default (<c>severity_name_3</c>).</summary>
    [Parameter, Alias("SeverityName3")] public string? SeverityNameAverage { get; set; }

    /// <summary>The display name of the "High" severity; "High" by default (<c>severity_name_4</c>).</summary>
    [Parameter, Alias("SeverityName4")] public string? SeverityNameHigh { get; set; }

    /// <summary>The display name of the "Disaster" severity; "Disaster" by default (<c>severity_name_5</c>).</summary>
    [Parameter, Alias("SeverityName5")] public string? SeverityNameDisaster { get; set; }

    /// <summary>Whether the custom event status colors are used instead of the theme colors. Off by default (<c>custom_color</c>).</summary>
    [Parameter] public bool? CustomColor { get; set; }

    /// <summary>How long resolved problems remain displayed, as a time unit from 0 to 24 hours; 5m by default (<c>ok_period</c>).</summary>
    [Parameter, ZabbixValue<ZabbixDuration>] public ZabbixDuration? OkPeriod { get; set; }

    /// <summary>How long a trigger blinks after a state change, as a time unit from 0 to 24 hours; 2m by default (<c>blink_period</c>).</summary>
    [Parameter, ZabbixValue<ZabbixDuration>] public ZabbixDuration? BlinkPeriod { get; set; }

    /// <summary>The hexadecimal color of unacknowledged problem events; CC0000 by default (<c>problem_unack_color</c>).</summary>
    [Parameter, ZabbixMapColor, ZabbixMapColorCompletions] public ZabbixColor? ProblemUnacknowledgedColor { get; set; }

    /// <summary>The hexadecimal color of acknowledged problem events; CC0000 by default (<c>problem_ack_color</c>).</summary>
    [Parameter, ZabbixMapColor, ZabbixMapColorCompletions] public ZabbixColor? ProblemAcknowledgedColor { get; set; }

    /// <summary>The hexadecimal color of unacknowledged resolved events; 009900 by default (<c>ok_unack_color</c>).</summary>
    [Parameter, ZabbixMapColor, ZabbixMapColorCompletions] public ZabbixColor? OkUnacknowledgedColor { get; set; }

    /// <summary>The hexadecimal color of acknowledged resolved events; 009900 by default (<c>ok_ack_color</c>).</summary>
    [Parameter, ZabbixMapColor, ZabbixMapColorCompletions] public ZabbixColor? OkAcknowledgedColor { get; set; }

    /// <summary>Whether unacknowledged problem events blink. On by default (<c>problem_unack_style</c>).</summary>
    [Parameter] public bool? ProblemUnacknowledgedStyle { get; set; }

    /// <summary>Whether acknowledged problem events blink. On by default (<c>problem_ack_style</c>).</summary>
    [Parameter] public bool? ProblemAcknowledgedStyle { get; set; }

    /// <summary>Whether unacknowledged resolved events blink. On by default (<c>ok_unack_style</c>).</summary>
    [Parameter] public bool? OkUnacknowledgedStyle { get; set; }

    /// <summary>Whether acknowledged resolved events blink. On by default (<c>ok_ack_style</c>).</summary>
    [Parameter] public bool? OkAcknowledgedStyle { get; set; }

    /// <summary>The host group in which network discovery places discovered hosts (<c>discovery_groupid</c>): an id, a name, or the object.</summary>
    [Parameter]
    [Alias("DiscoveryGroupId")]
    [ZabbixReference<ZabbixHostGroup>]
    [ZabbixCompleter<ZabbixHostGroup>]
    public ZabbixReference<ZabbixHostGroup>? DiscoveryGroup { get; set; }

    /// <summary>The inventory mode given to new hosts: disabled (the default), manual, or automatic population from items (<c>default_inventory_mode</c>).</summary>
    [Parameter] public ZabbixHostInventoryMode? DefaultInventoryMode { get; set; }

    /// <summary>The user group notified when the database becomes unavailable; 0 sends no such notification (<c>alert_usrgrpid</c>): an id, a name, or the object.</summary>
    [Parameter]
    [Alias("AlertUserGroupId")]
    [ZabbixReference<ZabbixUserGroup>]
    [ZabbixCompleter<ZabbixUserGroup>]
    public ZabbixReference<ZabbixUserGroup>? AlertUserGroup { get; set; }

    /// <summary>Whether SNMP traps that match no item are logged. On by default (<c>snmptrap_logging</c>).</summary>
    [Parameter] public bool? SnmpTrapLogging { get; set; }

    /// <summary>The default frontend language as a locale code; en_US by default (<c>default_lang</c>).</summary>
    [Parameter] public string? DefaultLanguage { get; set; }

    /// <summary>The default frontend time zone as an IANA time zone name, or system to use the time zone of the web server; system by default (<c>default_timezone</c>).</summary>
    [Parameter] public string? DefaultTimezone { get; set; }

    /// <summary>The number of failed login attempts, from 1 to 32, after which the login form is blocked; 5 by default (<c>login_attempts</c>).</summary>
    [Parameter] public int? LoginAttempts { get; set; }

    /// <summary>How long the login form stays blocked after too many failed attempts, as a time unit from 30 seconds to 1 hour; 30s by default (<c>login_block</c>).</summary>
    [Parameter, ZabbixValue<ZabbixDuration>] public ZabbixDuration? LoginBlock { get; set; }

    /// <summary>Whether URLs entered in the frontend are checked against the list of valid URI schemes. On by default (<c>validate_uri_schemes</c>).</summary>
    [Parameter] public bool? ValidateUriSchemes { get; set; }

    /// <summary>A comma-separated list of the URI schemes accepted when URI scheme validation is on; http,https,ftp,file,mailto,tel,ssh by default (<c>uri_valid_schemes</c>).</summary>
    [Parameter] public string? UriValidSchemes { get; set; }

    /// <summary>The value of the X-Frame-Options HTTP header sent by the frontend; SAMEORIGIN by default (<c>x_frame_options</c>).</summary>
    [Parameter] public string? XFrameOptions { get; set; }

    /// <summary>Whether content embedded in the URL dashboard widget is sandboxed. On by default (<c>iframe_sandboxing_enabled</c>).</summary>
    [Parameter] public bool? IframeSandboxingEnabled { get; set; }

    /// <summary>The sandbox restrictions lifted for embedded content when sandboxing is on, as a space-separated list of sandbox tokens (<c>iframe_sandboxing_exceptions</c>).</summary>
    [Parameter] public string? IframeSandboxingExceptions { get; set; }

    /// <summary>The maximum number of rows and columns shown in the Data overview and Trigger overview widgets, from 5 to 999999; 50 by default (<c>max_overview_table_size</c>).</summary>
    [Parameter] public int? MaxOverviewTableSize { get; set; }

    /// <summary>The timeout for establishing a connection from the frontend to Zabbix server, as a time unit from 1 to 30 seconds; 3s by default (<c>connect_timeout</c>).</summary>
    [Parameter, ZabbixValue<ZabbixDuration>] public ZabbixDuration? ConnectTimeout { get; set; }

    /// <summary>The default network timeout for frontend communication with Zabbix server, as a time unit from 1 to 300 seconds; 3s by default (<c>socket_timeout</c>).</summary>
    [Parameter, ZabbixValue<ZabbixDuration>] public ZabbixDuration? SocketTimeout { get; set; }

    /// <summary>The network timeout for media type tests, as a time unit from 1 to 300 seconds; 65s by default (<c>media_type_test_timeout</c>).</summary>
    [Parameter, ZabbixValue<ZabbixDuration>] public ZabbixDuration? MediaTypeTestTimeout { get; set; }

    /// <summary>Network timeout for running the script, a time unit between 1 and 300 seconds; 60s unless set (<c>script_timeout</c>).</summary>
    [Parameter, ZabbixValue<ZabbixDuration>] public ZabbixDuration? ScriptTimeout { get; set; }

    /// <summary>Timeout for network operations during item tests, as a time unit between 1 and 600 seconds; 60s unless set (<c>item_test_timeout</c>).</summary>
    [Parameter, ZabbixValue<ZabbixDuration>] public ZabbixDuration? ItemTestTimeout { get; set; }

    /// <summary>The URL of the Zabbix frontend, used in notifications and links (<c>url</c>).</summary>
    [Parameter] public string? Url { get; set; }

    /// <summary>The network timeout for scheduled report tests, as a time unit from 1 to 300 seconds; 60s by default (<c>report_test_timeout</c>).</summary>
    [Parameter, ZabbixValue<ZabbixDuration>] public ZabbixDuration? ReportTestTimeout { get; set; }

    /// <summary>Whether changes are recorded in the audit log. On by default (<c>auditlog_enabled</c>).</summary>
    [Parameter] public bool? AuditLogEnabled { get; set; }

    /// <summary>Whether the audit log also records the low-level discovery, network discovery and autoregistration changes made by the server as the System user. On by default (<c>auditlog_mode</c>).</summary>
    [Parameter] public bool? AuditLogMode { get; set; }

    /// <summary>The tile provider of geographical maps, such as OpenStreetMap.Mapnik or OpenTopoMap; an empty string means a custom provider described by the tile URL, maximum zoom and attribution properties (<c>geomaps_tile_provider</c>).</summary>
    [Parameter] public string? GeomapsTileProvider { get; set; }

    /// <summary>The URL template of map tiles for a custom tile provider; used only when the tile provider is empty (<c>geomaps_tile_url</c>).</summary>
    [Parameter] public string? GeomapsTileUrl { get; set; }

    /// <summary>The maximum zoom level, from 0 to 30, of a custom tile provider; used only when the tile provider is empty (<c>geomaps_max_zoom</c>).</summary>
    [Parameter] public int? GeomapsMaxZoom { get; set; }

    /// <summary>The attribution text shown on maps from a custom tile provider; used only when the tile provider is empty (<c>geomaps_attribution</c>).</summary>
    [Parameter] public string? GeomapsAttribution { get; set; }

    /// <summary>The secret vault that stores vault secret macro values, HashiCorp Vault (the default) or CyberArk Vault (<c>vault_provider</c>).</summary>
    [Parameter] public ZabbixVaultProvider? VaultProvider { get; set; }

    /// <summary>The time limit for Zabbix agent checks, as a time unit from 1 to 600 seconds; user macros are allowed and the default is 3s (<c>timeout_zabbix_agent</c>).</summary>
    [Parameter, ZabbixValue<ZabbixDuration>] public ZabbixDuration? TimeoutZabbixAgent { get; set; }

    /// <summary>The time limit for simple checks, as a time unit from 1 to 600 seconds; user macros are allowed and the default is 3s (<c>timeout_simple_check</c>).</summary>
    [Parameter, ZabbixValue<ZabbixDuration>] public ZabbixDuration? TimeoutSimpleCheck { get; set; }

    /// <summary>The time limit for SNMP agent checks, as a time unit from 1 to 600 seconds; user macros are allowed and the default is 3s (<c>timeout_snmp_agent</c>).</summary>
    [Parameter, ZabbixValue<ZabbixDuration>] public ZabbixDuration? TimeoutSnmpAgent { get; set; }

    /// <summary>The time limit for external checks, as a time unit from 1 to 600 seconds; user macros are allowed and the default is 3s (<c>timeout_external_check</c>).</summary>
    [Parameter, ZabbixValue<ZabbixDuration>] public ZabbixDuration? TimeoutExternalCheck { get; set; }

    /// <summary>The time limit for database monitor checks, as a time unit from 1 to 600 seconds; user macros are allowed and the default is 3s (<c>timeout_db_monitor</c>).</summary>
    [Parameter, ZabbixValue<ZabbixDuration>] public ZabbixDuration? TimeoutDbMonitor { get; set; }

    /// <summary>The time limit for HTTP agent checks, as a time unit from 1 to 600 seconds; user macros are allowed and the default is 3s (<c>timeout_http_agent</c>).</summary>
    [Parameter, ZabbixValue<ZabbixDuration>] public ZabbixDuration? TimeoutHttpAgent { get; set; }

    /// <summary>The time limit for SSH agent checks, as a time unit from 1 to 600 seconds; user macros are allowed and the default is 3s (<c>timeout_ssh_agent</c>).</summary>
    [Parameter, ZabbixValue<ZabbixDuration>] public ZabbixDuration? TimeoutSshAgent { get; set; }

    /// <summary>The time limit for Telnet agent checks, as a time unit from 1 to 600 seconds; user macros are allowed and the default is 3s (<c>timeout_telnet_agent</c>).</summary>
    [Parameter, ZabbixValue<ZabbixDuration>] public ZabbixDuration? TimeoutTelnetAgent { get; set; }

    /// <summary>The time limit for script items, as a time unit from 1 to 600 seconds; user macros are allowed and the default is 3s (<c>timeout_script</c>).</summary>
    [Parameter, ZabbixValue<ZabbixDuration>] public ZabbixDuration? TimeoutScript { get; set; }

    /// <summary>The time limit for browser items, as a time unit from 1 to 600 seconds; user macros are allowed and the default is 60s (<c>timeout_browser</c>).</summary>
    [Parameter, ZabbixValue<ZabbixDuration>] public ZabbixDuration? TimeoutBrowser { get; set; }

    /// <summary>Where vault secret macros are resolved: by Zabbix server only (the default), or by the server and each proxy independently (<c>proxy_secrets_provider</c>, Zabbix 7.4 and later).</summary>
    [Parameter] public ZabbixProxySecretsProvider? ProxySecretsProvider { get; set; }

    /// <summary>The time limit for telemetry query items, as a time unit from 1 to 600 seconds; user macros are allowed and the default is 3s (<c>timeout_telemetry_query</c>, Zabbix 8.0 and later).</summary>
    [Parameter, ZabbixValue<ZabbixDuration>] public ZabbixDuration? TimeoutTelemetryQuery { get; set; }

    /// <summary>The network timeout for frontend requests to Zabbix server that link and unlink user devices, as a time unit from 1 to 300 seconds; 60s by default (<c>device_link_timeout</c>, Zabbix 8.0 and later).</summary>
    [Parameter, ZabbixValue<ZabbixDuration>] public ZabbixDuration? DeviceLinkTimeout { get; set; }

    /// <summary>Whether the frontend reads application performance monitoring data from ClickHouse (<c>apm_global_db.status</c>, Zabbix 8.0 and later).</summary>
    [Parameter] public ZabbixApmDatabaseStatus? ApmDatabaseStatus { get; set; }

    /// <summary>The URL of the ClickHouse database (<c>apm_global_db.url</c>, Zabbix 8.0 and later).</summary>
    [Parameter] public string? ApmDatabaseUrl { get; set; }

    /// <summary>The name of the ClickHouse database (<c>apm_global_db.db</c>, Zabbix 8.0 and later).</summary>
    [Parameter] public string? ApmDatabaseName { get; set; }

    /// <summary>How the frontend signs in to the ClickHouse database (<c>apm_global_db.authentication_type</c>, Zabbix 8.0 and later).</summary>
    [Parameter] public ZabbixApmDatabaseAuthentication? ApmDatabaseAuthentication { get; set; }

    /// <summary>The user name and password for the ClickHouse database (<c>apm_global_db.username</c> and <c>password</c>, Zabbix 8.0 and later).</summary>
    [Parameter, Credential] public PSCredential? ApmDatabaseCredential { get; set; }

    /// <summary>Whether the certificate of the ClickHouse database's server is verified (<c>apm_global_db.ssl_verify_peer</c>, Zabbix 8.0 and later).</summary>
    [Parameter] public bool? ApmDatabaseVerifyPeer { get; set; }

    /// <summary>Whether that certificate must name the server (<c>apm_global_db.ssl_verify_host</c>, Zabbix 8.0 and later).</summary>
    [Parameter] public bool? ApmDatabaseVerifyHost { get; set; }

    private ulong? _discoveryGroupId;
    private ulong? _alertUserGroupId;

    /// <inheritdoc/>
    private protected override string Subject => "the frontend's global settings";

    /// <inheritdoc/>
    private protected override async Task PrepareRequestAsync(CancellationToken cancellationToken)
    {
        _discoveryGroupId = DiscoveryGroup is null ? null : (await ResolveFieldAsync([DiscoveryGroup], nameof(DiscoveryGroup), cancellationToken).ConfigureAwait(false))[0];
        _alertUserGroupId = AlertUserGroup is null ? null : (await ResolveFieldAsync([AlertUserGroup], nameof(AlertUserGroup), cancellationToken).ConfigureAwait(false))[0];
    }

    /// <inheritdoc/>
    private protected override ZabbixSettingsUpdateRequest BuildRequest() => new()
    {
        DefaultTheme = DefaultTheme,
        SearchLimit = SearchLimit,
        MaxInTable = MaxInTable,
        ServerCheckInterval = ServerCheckInterval,
        WorkPeriod = WorkPeriod,
        ShowTechnicalErrors = ShowTechnicalErrors,
        HistoryPeriod = HistoryPeriod,
        PeriodDefault = PeriodDefault,
        MaxPeriod = MaxPeriod,
        SeverityColor0 = SeverityColorNotClassified,
        SeverityColor1 = SeverityColorInformation,
        SeverityColor2 = SeverityColorWarning,
        SeverityColor3 = SeverityColorAverage,
        SeverityColor4 = SeverityColorHigh,
        SeverityColor5 = SeverityColorDisaster,
        SeverityName0 = SeverityNameNotClassified,
        SeverityName1 = SeverityNameInformation,
        SeverityName2 = SeverityNameWarning,
        SeverityName3 = SeverityNameAverage,
        SeverityName4 = SeverityNameHigh,
        SeverityName5 = SeverityNameDisaster,
        CustomColor = CustomColor,
        OkPeriod = OkPeriod,
        BlinkPeriod = BlinkPeriod,
        ProblemUnacknowledgedColor = ProblemUnacknowledgedColor,
        ProblemAcknowledgedColor = ProblemAcknowledgedColor,
        OkUnacknowledgedColor = OkUnacknowledgedColor,
        OkAcknowledgedColor = OkAcknowledgedColor,
        ProblemUnacknowledgedStyle = ProblemUnacknowledgedStyle,
        ProblemAcknowledgedStyle = ProblemAcknowledgedStyle,
        OkUnacknowledgedStyle = OkUnacknowledgedStyle,
        OkAcknowledgedStyle = OkAcknowledgedStyle,
        DiscoveryGroupId = _discoveryGroupId,
        DefaultInventoryMode = DefaultInventoryMode,
        AlertUserGroupId = _alertUserGroupId,
        SnmpTrapLogging = SnmpTrapLogging,
        DefaultLanguage = DefaultLanguage,
        DefaultTimezone = DefaultTimezone,
        LoginAttempts = LoginAttempts,
        LoginBlock = LoginBlock,
        ValidateUriSchemes = ValidateUriSchemes,
        UriValidSchemes = UriValidSchemes,
        XFrameOptions = XFrameOptions,
        IframeSandboxingEnabled = IframeSandboxingEnabled,
        IframeSandboxingExceptions = IframeSandboxingExceptions,
        MaxOverviewTableSize = MaxOverviewTableSize,
        ConnectTimeout = ConnectTimeout,
        SocketTimeout = SocketTimeout,
        MediaTypeTestTimeout = MediaTypeTestTimeout,
        ScriptTimeout = ScriptTimeout,
        ItemTestTimeout = ItemTestTimeout,
        Url = Url,
        ReportTestTimeout = ReportTestTimeout,
        AuditLogEnabled = AuditLogEnabled,
        AuditLogMode = AuditLogMode,
        GeomapsTileProvider = GeomapsTileProvider,
        GeomapsTileUrl = GeomapsTileUrl,
        GeomapsMaxZoom = GeomapsMaxZoom,
        GeomapsAttribution = GeomapsAttribution,
        VaultProvider = VaultProvider,
        TimeoutZabbixAgent = TimeoutZabbixAgent,
        TimeoutSimpleCheck = TimeoutSimpleCheck,
        TimeoutSnmpAgent = TimeoutSnmpAgent,
        TimeoutExternalCheck = TimeoutExternalCheck,
        TimeoutDbMonitor = TimeoutDbMonitor,
        TimeoutHttpAgent = TimeoutHttpAgent,
        TimeoutSshAgent = TimeoutSshAgent,
        TimeoutTelnetAgent = TimeoutTelnetAgent,
        TimeoutScript = TimeoutScript,
        TimeoutBrowser = TimeoutBrowser,
        ProxySecretsProvider = ProxySecretsProvider,
        TimeoutTelemetryQuery = TimeoutTelemetryQuery,
        DeviceLinkTimeout = DeviceLinkTimeout,
        ApmDatabase = ApmDatabase(),
    };

    private ZabbixSettingsApmDatabaseRequest? ApmDatabase()
        => ApmDatabaseStatus is null && ApmDatabaseUrl is null && ApmDatabaseName is null && ApmDatabaseAuthentication is null && ApmDatabaseCredential is null && ApmDatabaseVerifyPeer is null && ApmDatabaseVerifyHost is null
            ? null
            : new()
            {
                Status = ApmDatabaseStatus,
                Url = ApmDatabaseUrl,
                Db = ApmDatabaseName,
                AuthenticationType = ApmDatabaseAuthentication,
                UserName = ApmDatabaseCredential?.UserName,
                Password = ApmDatabaseCredential?.GetNetworkCredential().Password,
                SslVerifyPeer = ApmDatabaseVerifyPeer,
                SslVerifyHost = ApmDatabaseVerifyHost,
            };

    /// <inheritdoc/>
    private protected override async Task<object?> UpdateAsync(ZabbixClient client, ZabbixSettingsUpdateRequest request, CancellationToken cancellationToken)
        => await client.Settings.UpdateAsync(request, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc/>
    private protected override async Task<object?> GetAsync(CancellationToken cancellationToken)
        => await ZabbixClient.Settings.GetAsync(cancellationToken).ConfigureAwait(false);
}
