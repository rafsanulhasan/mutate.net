// Builds a macOS installer package of the CLI, with the parts and the dashboard as choices, or of the dashboard alone:
//
//   node pkg.mjs --product mutate-net|mutate-dashboard --version 1.0.0 --rid osx-arm64 --stage <folder> --script install.sh
//                --out <file.pkg>
//
// <stage>/parts/<component> and <stage>/dashboard hold the files; build/installers/build.sh calls this. The package installs in
// the user's home folder, where install.sh does, so no administrator is needed and either can upgrade the other. It is
// not signed: that takes an Apple Developer ID.
import { readFileSync, writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { readComponents, readOptions, xml } from './components.mjs';
import { component, xar } from './flat-package.mjs';

const { product, version, rid, stage, script, out } = readOptions(['product', 'version', 'rid', 'stage', 'script', 'out']);
const installScript = readFileSync(script, 'utf8');
const packages = {}; // file name in the archive -> what component() made
const choices = [];

function add(id, identifier, folder, payload, scripts) {
  packages[`${id}.pkg`] = { identifier, ...component({ identifier, version, location: `/.local/lib/${folder}`, payload, scripts }) };
}

// The Installer runs these as the user, with the program's folder in $2. It keeps their output in a log that others can
// read, so the upload key goes to a file.
const register = (folder, options) => `#!/bin/sh
export HOME="\${2%/.local/lib/${folder}}"
SHELL="$(dscl . -read "/Users/$(id -un)" UserShell 2>/dev/null | awk '{ print $2 }')"
export SHELL
sh "$(dirname "$0")/install.sh" --finish-package ${options}`;

function addDashboard(selected) {
  add('dashboard', 'io.github.rafsanulhasan.mutate-dashboard', 'mutate-dashboard', join(stage, 'dashboard'), {
    preinstall: '#!/bin/sh\nif [ -x "$2/mutate-dashboard" ]; then "$2/mutate-dashboard" service stop --user || true; fi\n',
    postinstall: `${register('mutate-dashboard', '--dashboard')} || true\n`,
    'install.sh': installScript,
  });
  choices.push({
    id: 'dashboard', title: 'Dashboard', selected,
    description: 'A web page on this Mac that keeps and compares your reports. It starts when you log in, and stops when you log out.',
  });
}

const outline = [];
if (product === 'mutate-net') {
  // The parts that an earlier version had and this time are not chosen would stay on otherwise.
  add('core', 'io.github.rafsanulhasan.mutate-net', 'mutate-net', join(stage, 'parts/core'), {
    preinstall: '#!/bin/sh\nrm -rf "${2:?}/components"\n',
    postinstall: `${register('mutate-net', '')} || true\n`,
    'install.sh': installScript,
  });
  choices.push({ id: 'core', title: 'mutate.net', description: 'The program, the JSON report and the .NET runtime it runs on. Always installed.', required: true });
  outline.push('core');
  const branches = new Map([['', outline]]);
  // The list of a group's lines; a group is a choice without files that ticks everything below it.
  const branch = path => {
    const key = path.join('/');
    if (!branches.has(key)) {
      const parent = branch(path.slice(0, -1)), id = `group-${branches.size}`, lines = [];
      parent.push({ id, lines });
      choices.push({ id, title: path.at(-1), description: '' });
      branches.set(key, lines);
    }
    return branches.get(key);
  };
  for (const part of readComponents(join(dirname(fileURLToPath(import.meta.url)), '../mutate-net/components.tsv'))) {
    add(part.id, `io.github.rafsanulhasan.mutate-net.${part.id}`, 'mutate-net', join(stage, 'parts', part.id));
    choices.push(part);
    branch(part.group).push(part.id);
  }
  addDashboard(false);
  outline.push('dashboard');
} else {
  addDashboard(true);
  outline.push('dashboard');
}

const lines = (entries, indent) => entries.map(entry => typeof entry === 'string' ? `${indent}<line choice="${entry}"/>\n`
  : `${indent}<line choice="${entry.id}">\n${lines(entry.lines, indent + '    ')}${indent}</line>\n`).join('');
const choice = ({ id, title, description, requires, selected = true, required = false }) => {
  const parent = requires && `choices['${requires}'].selected`;
  const state = required ? ' start_enabled="false"'
    : (selected ? '' : ' start_selected="false"') + (parent ? ` enabled="${parent}" selected="my.choice.selected &amp;&amp; ${parent}"` : '');
  const file = packages[`${id}.pkg`];
  return `    <choice id="${id}" title="${xml(title)}" description="${xml(description)}"${state}${file ? `>\n        <pkg-ref id="${file.identifier}"/>\n    </choice>` : '/>'}\n`;
};
const title = product === 'mutate-net' ? 'mutate.net' : 'mutate.net dashboard';
const dashboardText = `The dashboard is at http://localhost:5080 while you are logged in. Its upload key is in
~/Library/Application Support/mutate-dashboard/first-install.txt: store it somewhere safe and delete the file.
If the page does not open, run "mutate-dashboard service install --user" in Terminal to see why.
`;
const distribution = `<?xml version="1.0" encoding="utf-8"?>
<installer-gui-script minSpecVersion="2">
    <title>${title} ${version}</title>
    <license file="license.txt" mime-type="text/plain"/>
    <conclusion file="conclusion.txt" mime-type="text/plain"/>
    <options customize="${product === 'mutate-net' ? 'always' : 'never'}" require-scripts="false" hostArchitectures="${rid === 'osx-arm64' ? 'arm64' : 'x86_64'}"/>
    <domains enable_anywhere="false" enable_currentUserHome="true" enable_localSystem="false"/>
    <volume-check>
        <allowed-os-versions>
            <os-version min="15.0"/>
        </allowed-os-versions>
    </volume-check>
    <choices-outline>
${lines(outline, '        ')}    </choices-outline>
${choices.map(choice).join('')}${Object.entries(packages).map(([name, { identifier, kilobytes }]) =>
    `    <pkg-ref id="${identifier}" version="${version}" onConclusion="none" installKBytes="${kilobytes}">#${name}</pkg-ref>\n`).join('')}</installer-gui-script>
`;

writeFileSync(out, xar({
  Distribution: Buffer.from(distribution),
  Resources: {
    'license.txt': readFileSync(join(stage, product === 'mutate-net' ? 'parts/core/LICENSE' : 'dashboard/LICENSE')),
    'conclusion.txt': Buffer.from(product === 'mutate-net'
      ? `Open a new Terminal window, go to a test project and run "mutate".\n\nIf you chose the dashboard: ${dashboardText}` : dashboardText),
  },
  ...Object.fromEntries(Object.entries(packages).map(([name, { files }]) => [name, files])),
}));
