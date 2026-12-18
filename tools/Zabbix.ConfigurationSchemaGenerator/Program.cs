// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text;
using Community.Zabbix.ConfigurationSchemaGenerator;

// Zabbix.ConfigurationSchemaGenerator <arguments file>: writes a package's ConfigurationSchema.json. Each line of the file
// is a kind and its values, separated by tabs: the compiled assembly, its documentation file, each reference, each section
// (a path of the configuration and the options type bound there, or a key's names, default and description), each member
// whose default depends on the machine, and the output path. A section that names no type it can find fails the step.
if (args.Length != 1)
{
    await Console.Error.WriteLineAsync("usage: Zabbix.ConfigurationSchemaGenerator <arguments file>").ConfigureAwait(false);
    return 2;
}
SchemaArguments arguments = SchemaArguments.Parse(await File.ReadAllLinesAsync(args[0]).ConfigureAwait(false));
string schema;
try
{
    schema = ConfigurationSchemaWriter.Write(arguments);
}
catch (InvalidOperationException exception)
{
    await Console.Error.WriteLineAsync($"{args[0]}: error: {exception.Message}").ConfigureAwait(false);
    return 1;
}
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(arguments.Output))!);
await File.WriteAllTextAsync(arguments.Output, schema, new UTF8Encoding(false)).ConfigureAwait(false);
return 0;
