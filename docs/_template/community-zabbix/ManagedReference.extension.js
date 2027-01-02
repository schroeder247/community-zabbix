// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
// docfx calls this for each page of the API reference before it writes the page. docfx writes a declaration on one line, however
// long. Here one that doesn't fit is laid out as the samples are: a parameter, a base type or a constraint to a line.

var width = 100;
var indent = '    ';

// Cuts a text at a separator that is outside every bracket and string.
function split(text, separator) {
  var parts = [], depth = 0, quoted = false, start = 0;
  for (var i = 0; i < text.length; i++) {
    var c = text[i];
    if (c === '"' && text[i - 1] !== '\\') quoted = !quoted;
    if (quoted) continue;
    if (depth === 0 && text.substr(i, separator.length) === separator) {
      parts.push(text.substring(start, i));
      i += separator.length - 1;
      start = i + 1;
    } else if ('([{<'.indexOf(c) >= 0) depth++;
    else if (')]}'.indexOf(c) >= 0 || (c === '>' && text[i - 1] !== '=' && depth > 0)) depth--;
  }
  parts.push(text.substring(start));
  return parts;
}

// The parenthesis that opens the parameters: the first one outside the type arguments, and not a tuple's.
function parametersAt(text) {
  var depth = 0;
  for (var i = 0; i < text.length; i++) {
    if (text[i] === '<') depth++;
    else if (text[i] === '>') depth--;
    else if (text[i] === '(' && depth === 0 && i > 0 && text[i - 1] !== ' ') return i;
  }
  return -1;
}

function lay(line) {
  if (line.length <= width || line[0] === '[') return line;
  var constraints = split(line, ' where ');
  var declaration = constraints.shift();
  var tail = constraints.map(function (constraint) { return '\n' + indent + 'where ' + constraint; }).join('');
  if (declaration.length > width) {
    var open = parametersAt(declaration);
    var close = declaration.lastIndexOf(')');
    var bases = / (class|record|struct|interface) /.test(declaration) ? split(declaration, ' : ') : [declaration];
    if (bases.length === 2) {
      declaration = bases[0] + ' :\n' + indent + split(bases[1], ', ').join(',\n' + indent);
    } else if (open > 0 && close > open + 1) {
      declaration = declaration.substring(0, open + 1) + '\n' + indent
        + split(declaration.substring(open + 1, close), ', ').join(',\n' + indent) + declaration.substring(close);
    }
  }
  return declaration + tail;
}

function layAll(item) {
  var content = item.syntax && item.syntax.content;
  if (typeof content === 'string') item.syntax.content = content.split('\n').map(lay).join('\n');
  else if (Array.isArray(content)) {
    content.forEach(function (language) { language.value = language.value.split('\n').map(lay).join('\n'); });
  }
  (item.children || []).forEach(layAll);
}

exports.preTransform = function (model) {
  layAll(model);
  return model;
};

exports.postTransform = function (model) {
  return model;
};
