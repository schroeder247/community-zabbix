# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
<#
.SYNOPSIS
Tests the connection to an LDAP directory and a user's login through it.
.DESCRIPTION
The Test-ZbxUserDirectory cmdlet sends the settings of an LDAP user directory with userdirectory.test, as the Test
button of the frontend's directory form does: the server connects, binds, searches for the test user and checks the
password of -Credential. -UserDirectory tests a directory that Zabbix has, with its stored settings; without it, the
settings given are tested before a directory is made of them. A failed test is an error that names what went wrong, so use -ErrorAction Stop
to catch it.
#>
#region Test a directory's settings before saving them
# The test logs in as jdoe through the directory; the error says which step failed.
try {
    $login = [pscredential]::new('jdoe', (ConvertTo-SecureString 'Chang3-me' -AsPlainText -Force))
    Test-ZbxUserDirectory -LdapHost 'ldap.example.com' -Port 389 -BaseDN 'ou=people,dc=example,dc=com' -SearchAttribute 'uid' -Credential $login -ErrorAction Stop
    'The directory accepted the test login.'
}
catch {
    "The directory test failed: $($_.Exception.Message)"
}
#endregion
