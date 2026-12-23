# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#region Build the choices of a list
# -Value is what the macro gets and -Text what the list shows.
New-ZbxMacroConfigOption 'prod' 'Production'
New-ZbxMacroConfigOption 'test' 'Test'
#endregion

#region Build the two values of a checkbox
# A checkbox has one option that says what checked and unchecked mean.
New-ZbxMacroConfigOption -Checked 'yes' -Unchecked 'no'
#endregion
