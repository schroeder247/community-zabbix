// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
// docfx's modern template reads this module's default export: a GitHub link in the header, and what runs before it renders the page.

// A comparison is a <div class="czb-compare"> whose panes each start with a paragraph that is only a bold name. Without this script,
// and on GitHub, the panes follow each other. Here the first stays on the left, and buttons choose the one on the right, for
// every comparison of the page with the same names, and for the next page.
const storageKey = 'czb-compare'

function remembered() {
  try { return localStorage.getItem(storageKey) } catch { return null }
}

function remember(name) {
  try { localStorage.setItem(storageKey, name) } catch { /* storage is off: the choice lasts for the page */ }
}

function paneName(element) {
  const only = element.children.length === 1 ? element.firstElementChild : null
  return element.matches('p') && only?.matches('strong') && element.textContent.trim() === only.textContent.trim()
    ? only.textContent.trim()
    : null
}

function choose(name) {
  for (const box of document.querySelectorAll('.czb-compare')) {
    const buttons = [...box.querySelectorAll('.czb-choices button')]
    if (!buttons.some(button => button.textContent === name)) continue
    for (const button of buttons) button.setAttribute('aria-pressed', String(button.textContent === name))
    for (const pane of box.querySelectorAll('.czb-pane[data-choice]')) pane.hidden = pane.dataset.choice !== name
  }
}

function buildComparison(box) {
  const panes = []
  for (const child of [...box.children]) {
    const name = paneName(child)
    if (name) {
      const pane = document.createElement('div')
      pane.className = 'czb-pane'
      pane.append(child)
      panes.push({ name, pane, label: child })
    } else {
      panes.at(-1)?.pane.append(child)
    }
  }
  if (panes.length < 2) return
  for (const { label } of panes) label.classList.add('czb-label')
  box.append(...panes.map(({ pane }) => pane))
  if (panes.length > 2) {
    for (const { name, pane, label } of panes.slice(1)) {
      pane.dataset.choice = name
      const choices = document.createElement('div')
      choices.className = 'czb-label czb-choices'
      choices.setAttribute('role', 'group')
      choices.setAttribute('aria-label', `Compare ${panes[0].name} with`)
      for (const other of panes.slice(1)) {
        const button = document.createElement('button')
        button.type = 'button'
        button.textContent = other.name
        button.addEventListener('click', () => {
          const top = box.getBoundingClientRect().top
          choose(other.name)
          remember(other.name)
          // The comparisons above changed height too: keep the one the reader clicked where it was.
          window.scrollBy({ top: box.getBoundingClientRect().top - top, behavior: 'instant' })
          box.querySelector('.czb-pane:not([hidden]) .czb-choices button[aria-pressed="true"]')?.focus({ preventScroll: true })
        })
        choices.append(button)
      }
      label.replaceWith(choices)
    }
  }
  box.classList.add('czb-ready')
}

// The languages whose long lines go on below. Output and tables keep their columns, and scroll.
const wrapped = ['csharp', 'powershell', 'python', 'bash', 'shell', 'json', 'xml', 'yaml', 'dockerfile', 'sql']
  .map(language => `pre code.lang-${language}`).join()

// Puts each line of a highlighted sample in an element of its own, which main.css indents where it wraps. The line breaks stay
// between them, so the text that is copied is the sample.
function splitLines(code) {
  const open = []
  const lines = code.innerHTML.replace(/\n$/, '').split('\n').map(html => {
    const before = open.join('')
    for (const [tag] of html.matchAll(/<\/?span[^>]*>/g)) {
      if (tag.startsWith('</')) open.pop()
      else open.push(tag)
    }
    const indent = html.replace(/<[^>]+>/g, '').match(/^ */)[0].length
    return html && `<span class="czb-line" style="--czb-indent: ${indent}ch">${before}${html}${'</span>'.repeat(open.length)}</span>`
  })
  code.innerHTML = lines.join('\n')
  code.classList.add('czb-lines')
}

// docfx highlights the samples after it calls start, which replaces what they hold: wait for each.
function keepIndentation() {
  const observer = new MutationObserver(changes => {
    for (const { target } of changes) if (!target.classList.contains('czb-lines')) splitLines(target)
  })
  for (const code of document.querySelectorAll(wrapped)) {
    if (code.dataset.highlighted) splitLines(code)
    else observer.observe(code, { attributeFilter: ['data-highlighted'] })
  }
}

function start() {
  keepIndentation()
  const boxes = document.querySelectorAll('.czb-compare')
  if (!boxes.length) return
  boxes.forEach(buildComparison)
  if (boxes.length > 5) document.body.classList.add('czb-wide')
  const names = new Set([...document.querySelectorAll('.czb-compare .czb-pane[data-choice]')].map(pane => pane.dataset.choice))
  for (const name of names) {
    // Each group of names starts on its first choice; a remembered one wins below.
    for (const box of boxes) {
      const first = box.querySelector('.czb-pane[data-choice]')
      if (first?.dataset.choice === name) choose(name)
    }
  }
  if (names.has(remembered())) choose(remembered())
}

export default {
  start,
  iconLinks: [
    {
      icon: 'github',
      href: 'https://github.com/schroeder247/community-zabbix',
      title: 'Source on GitHub'
    }
  ]
}
