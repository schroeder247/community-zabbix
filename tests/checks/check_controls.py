# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
"""Check selected control regressions in a fresh Linux dotnet test TRX directory.

Only read test reports generated locally by this project. Each entry is a method,
including all its reported data rows. Print only the fixed identifiers and totals.
See security-controls.md for scope and the separate plugin ownership run.
"""

import argparse
from collections import defaultdict
from pathlib import Path
import xml.etree.ElementTree as ET


# SDK test methods unless marked PS. Keep explicit names so a removed or renamed
# regression cannot silently disappear from a topic.
CONTROLS = """\
HTTP and login
ApiClientHttpTests.A_proxy_changes_the_clients_own_handler_and_keeps_its_lifetime_redirect_rule_and_connection_cap
SessionCredentialTests.A_user_who_must_complete_multi_factor_authentication_is_refused_once_with_the_reason
SessionCredentialTests.One_credential_shared_by_two_servers_keeps_a_session_for_each
SessionCredentialTests.Disposing_a_server_asynchronously_logs_its_session_out
SessionCredentialTests.An_api_token_the_server_no_longer_knows_is_not_renewed
JsonRpcTransportTests.A_reply_whose_id_does_not_match_the_request_is_refused

Classified data and diagnostics
DesignConformanceTests.Every_classified_log_parameter_stays_out_of_an_unredacted_log
DesignConformanceTests.Every_library_with_a_classified_log_parameter_is_built_by_the_extended_generator
DesignConformanceTests.A_client_shows_its_name_endpoint_and_credential_kind_and_never_its_token
AdversarialSecretTests.A_record_s_text_form_never_carries_a_secret_member
AdversarialSecretTests.An_api_token_never_reaches_a_log_a_span_or_an_exception
JsonRpcTransportTests.Untrusted_error_messages_stay_on_the_exception_and_out_of_log_records
RedactionTests.The_item_key_redactor_keeps_the_name_and_masks_the_parameters
ConfigurationDocumentTests.Redact_replaces_each_secret_value_whole_and_keeps_the_rest_byte_for_byte
ConfigurationDocumentTests.The_secret_fields_are_every_one_an_export_writes_and_no_public_label

Generated model and configuration export
GeneratedApiTests.No_generated_filter_names_a_column_the_filter_cannot_compare
GeneratedApiTests.A_kind_the_generator_does_not_know_is_an_error_at_the_description_s_line_not_a_silent_json_element
GeneratedApiTests.A_write_of_one_object_answers_its_one_id_and_refuses_a_reply_of_another_count
ApiReplyModelTests.Generated_tokens_read_their_ids_and_secrets_which_never_print
ApiReplyModelTests.Device_init_reads_the_bridge_key_object_as_json_text_without_printing_it
PS.ConfigurationCommandsTests.Export_ZbxConfiguration_redacts_plaintext_secrets_by_default
PS.ConfigurationCommandsTests.ZabbixDocumentSecrets_redacts_every_secret_an_export_writes_and_keeps_the_rest
PS.ConfigurationCommandsTests.Export_ZbxConfiguration_writes_nothing_when_it_cannot_find_the_secrets_unless_Unredacted

Wire trust and lifetime
TlsTests.Certificate_mode_offers_tls_1_2_and_1_3_as_upstream_s_minimum_admits
TlsTests.A_peer_signed_by_the_configured_ca_is_trusted_and_its_host_name_is_not_checked
TlsTests.A_peer_from_a_ca_other_than_the_configured_one_is_refused_and_the_refusal_is_logged
TlsTests.A_subject_pin_is_compared_with_the_string_openssl_prints
TlsTests.A_revoked_peer_is_refused_in_the_handshake_when_a_crl_file_is_configured
TlsTests.A_crl_refuses_high_bit_revoked_serials_without_refusing_another_certificate
TlsTests.A_crl_that_lists_a_negative_serial_is_read_and_revokes_no_positive_one
TlsTests.An_expired_crl_refuses_the_chain
TlsTests.Certificate_mode_reads_its_files_once_when_the_exchange_is_built_and_never_per_connection
CertificateTrustOwnershipTests.A_wire_client_releases_the_certificates_and_keys_it_read_when_disposed
ListenerTests.A_psk_listener_answers_each_identity_with_its_own_key_and_refuses_an_unknown_one

Wire routing and limits
RedirectTests.A_second_redirect_in_one_exchange_fails_it_as_sequential_and_nothing_goes_further
RedirectTests.A_redirect_older_than_the_one_followed_is_not_followed
RedirectTests.A_send_s_redirect_leaves_the_server_s_own_requests_on_the_configured_nodes
FramesTests.A_reply_s_cap_is_the_connection_s_or_a_finite_default_for_an_ordinary_and_a_large_frame
FramesTests.A_conversation_s_large_read_has_a_finite_cap
FramesTests.A_deadline_is_a_timeout_exception_and_is_logged

Incoming connections
DesignConformanceTests.An_active_proxy_opens_no_trapper_until_a_listen_verb_asks_for_one
ListenerTests.A_listener_without_allowed_peers_refuses_to_start_not_to_construct
ListenerTests.A_peer_outside_the_allowed_blocks_is_closed_without_a_reply_and_counted
ListenerTests.A_peer_over_its_connection_cap_is_refused_while_the_first_is_served
ListenerTests.A_handler_fault_answers_the_peer_a_fixed_failure_that_names_no_internals
ListenerTests.A_psk_listener_serves_the_same_words_and_refuses_plain_text

Agent and runtime
KeyRulesTests.The_first_rule_that_matches_decides
KeyRulesTests.System_run_is_denied_unless_a_rule_allows_it
AgentFileConfigurationTests.A_certificate_connection_takes_the_certificate_files_and_pins
AgentResilienceTests.An_invalid_initial_check_list_backs_off_and_retries_from_revision_zero
DotNetIpcTests.The_environment_reader_keeps_OTEL_SERVICE_NAME_from_a_block_full_of_other_variables
DotNetIpcTests.A_payload_whose_field_runs_past_its_end_is_refused

Plugins and storage
PluginLoaderTests.A_plugin_whose_files_other_accounts_can_write_is_refused
PluginLoaderTests.A_plugin_under_a_folder_other_accounts_can_write_is_refused
FileStoreTests.Only_the_owner_can_read_the_files_where_the_platform_has_modes
FileStoreTests.A_second_store_on_the_same_directory_is_refused_until_the_first_is_disposed
EfStorageTests.Records_round_trip_through_the_typed_columns_in_order

Proxy admission
ProxyHostConnectionTests.A_value_is_taken_only_over_a_connection_its_host_accepts
ProxyHostConnectionTests.Active_checks_are_answered_only_over_a_connection_the_host_accepts
ProxyHostConnectionTests.A_psk_only_host_s_values_sent_in_the_clear_are_refused_at_the_intake_and_reported
ProxyAdmissionTests.An_empty_trapper_hosts_admits_everyone_on_7_x_and_no_one_from_8_0
ProxyAdmissionTests.Cidr_blocks_and_dns_names_in_trapper_hosts_are_honoured
ProxyAdmissionTests.A_disabled_item_or_an_unmonitored_host_is_refused
ProxyAdmissionTests.An_async_write_refused_by_admission_finishes_once_even_when_the_channel_is_writable

PowerShell credentials and logging
PS.ConnectCredentialTests.New_ZbxToken_Generate_adds_the_secret_as_a_SecureString_and_never_shows_it
PS.CredentialParameterTests.A_credential_beside_either_half_of_its_pair_is_refused_and_nothing_is_sent
PS.AdversarialErrorSurfaceTests.The_secret_given_to_Connect_ZbxServer_appears_in_no_stream_no_error_and_no_object_text
PS.ServerCommandsTests.An_anonymous_item_test_refuses_an_unencrypted_API_discovered_trapper_before_sending_credentials
PS.ServerCommandsTests.An_anonymous_media_test_refuses_an_unencrypted_API_discovered_trapper_before_sending_credentials
PS.WireTlsCommandsTests.An_anonymous_item_test_sends_credentials_to_an_API_discovered_trapper_over_PSK
PS.ModuleRedactionTests.A_session_s_container_renders_the_event_as_the_sdk_s_policy_does
PS.ModuleRedactionTests.A_command_s_loggers_render_the_event_as_the_sdk_s_policy_does
PS.LoggingTests.Sdk_logs_of_two_runspaces_reach_their_own_commands
PS.ProcessTests.Otlp_log_export_starts_at_information_unless_configured

PowerShell command scope
PS.CommandSafetyTests.A_reference_filter_written_with_nothing_is_refused_rather_than_read_as_every_object
PS.ConfirmationTargetTests.A_change_confirms_each_resolved_object_by_name
PS.ImportRuleGateTests.Every_rule_family_that_can_delete_raises_the_second_question
PS.ErrorAndConfirmationTests.WhatIf_removes_nothing_even_with_Force
PS.ErrorAndConfirmationTests.Remove_prompts_by_default_so_a_host_that_cannot_prompt_removes_nothing
PS.SessionPipelineTests.Piping_a_session_preserves_identity_when_another_kind_has_the_same_name

PowerShell agents and proxies
PS.AgentFileCommandsTests.A_passive_agent_takes_its_peers_and_key_rules_from_the_file_and_a_parameter_wins
PS.SessionFamilyCommandsTests.AllowedPsk_admits_each_peer_by_its_own_identity_and_key_and_no_other
PS.WireTlsCommandsTests.Every_listener_takes_TlsAccept_and_no_Tls
PS.WireTrustReleaseTests.An_active_proxy_session_holds_its_certificate_and_key_until_it_stops
PS.PassiveProxyCommandsTests.Register_ZbxPassiveProxyConfigHandler_can_veto_a_pushed_configuration
PS.ZabbixScriptRunspaceTests.DisposeAsync_closes_the_runspace_so_a_further_Invoke_fails

Build and supporting libraries
DesignConformanceTests.The_plugin_loader_takes_the_contracts_and_nothing_else
VersionAnalyzerTests.A_member_that_arrived_after_the_target_is_ZBX2001_naming_both_versions
FakeZabbixApiTests.A_status_faked_for_a_read_is_retried_and_for_a_write_is_sent_once
FakeZabbixServerTests.A_refused_host_s_values_fail_beside_the_others_as_the_trapper_counts_an_unknown_host_s
PS.SourceConformanceTests.Every_lab_image_is_pinned_by_digest_and_every_lab_server_names_its_line_of_the_sources_lock
PS.ProcessTests.A_sibling_refuses_a_Community_Zabbix_of_another_build
"""


def read_suite(path, suite, target):
    root = ET.parse(path).getroot()
    definitions = {}
    for test in root.findall("./{*}TestDefinitions/{*}UnitTest"):
        method = test.find("{*}TestMethod")
        assembly = test.get("storage", "").replace("\\", "/").lower()
        if method is None or not assembly.endswith(f"/{target}/{suite.lower()}.dll"):
            raise ValueError(f"Unexpected assembly or missing method in {suite} on {target}")
        definitions[test.attrib["id"]] = method.attrib["className"] + "." + method.attrib["name"]

    results = root.findall("./{*}Results/{*}UnitTestResult")
    counters = root.find("./{*}ResultSummary/{*}Counters")
    if counters is None or not results or len(results) != int(counters.attrib["total"]):
        raise ValueError(f"Incomplete report for {suite} on {target}")
    for row in results:
        yield definitions[row.attrib["testId"]], row.attrib["outcome"]


def collect(directory, target):
    observed = defaultdict(list)
    for suite in ("Zabbix.Tests", "Zabbix.PowerShell.Tests"):
        paths = list(directory.glob(f"{suite}_{target}_*.trx"))
        if len(paths) != 1:
            raise ValueError(f"Expected one {suite} report for {target}, found {len(paths)}")
        for name, outcome in read_suite(paths[0], suite, target):
            observed[name].append(outcome)
    return observed


def verify(directory):
    runs = {target: collect(directory, target) for target in ("net10.0", "net11.0")}
    checked = set()
    issues = []
    print("Topic | Methods | .NET 10 passes | .NET 11 passes")
    for block in CONTROLS.strip().split("\n\n"):
        title, *tests = block.splitlines()
        if not tests:
            raise ValueError(f"No required methods in {title}")
        counts = []
        for target, run in runs.items():
            count = 0
            for test in tests:
                scope = "Community.Zabbix.PowerShell.Tests." if test.startswith("PS.") else "Community.Zabbix.Tests."
                identifier = scope + test.removeprefix("PS.")
                rows = run.get(identifier, [])
                count += rows.count("Passed")
                if not rows or any(row != "Passed" for row in rows):
                    issues.append(f"{target} {test} missing or not fully passed")
            counts.append(count)
        if any(test in checked for test in tests) or len(tests) != len(set(tests)):
            raise ValueError(f"Repeated control method in {title}")
        checked.update(tests)
        print(title, len(tests), *counts, sep=" | ")
    for issue in issues:
        print(issue)
    print(f"{len(checked)} selected methods, {len(issues)} incomplete method/target pairs")
    return 1 if issues else 0


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path, help="Fresh --results-directory with the four Linux TRX reports")
    try:
        raise SystemExit(verify(parser.parse_args().directory))
    except (ValueError, KeyError, ET.ParseError, OSError) as exc:
        parser.error(str(exc))
