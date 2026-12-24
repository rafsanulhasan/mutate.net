// Writes the WiX source of a Windows Installer package (.msi) of the CLI, with the parts and the dashboard as features,
// or of the dashboard alone, for wixl (msitools), which builds packages on Linux:
//
//   node msi.mjs --product mutate-net|mutate-dashboard --version 1.0.0-preview7 --stage <folder> --out <file.wxs>
//
// <stage>/parts/<component> and <stage>/dashboard hold the files; build/installers/build.sh calls this. Like the .exe
// installers it installs for the current user, in the same folders, so it needs no administrator.
import { createHash } from 'node:crypto';
import { readFileSync, readdirSync, statSync, writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { readComponents, readOptions, xml } from './components.mjs';

const { product, version, stage, out } = readOptions(['product', 'version', 'stage', 'out']);
const here = dirname(fileURLToPath(import.meta.url));
const cli = product === 'mutate-net';
// These never change: Windows finds the version to replace by them.
const upgradeCode = cli ? '6b0f0a51-6a51-4a0e-9d7a-4c1f5f6e7a10' : '0f4bd1a6-1d3a-4a43-8f4f-6d5cf0f6b2c7';

const hash = text => createHash('sha1').update(text).digest('hex');
const id = (prefix, text) => `${prefix}_${hash(text).slice(0, 24)}`;
/** The same GUID for the same path in every version, as Windows Installer wants it. */
const guid = text => {
  const digits = hash(`mutate.net installer: ${text}`).slice(0, 32).split('');
  digits[12] = '5';
  digits[16] = '89ab'[parseInt(digits[16], 16) & 3];
  return digits.join('').replace(/^(.{8})(.{4})(.{4})(.{4})(.{12})$/, '$1-$2-$3-$4-$5');
};

/** The files of a folder as folders: { files: [{ name, path }], folders: { name: the same } }. */
const newFolder = () => ({ components: [], folders: new Map() });
const cliFolder = newFolder(), dashboardFolder = newFolder();
const features = new Map(); // feature -> the ids of its components

function addComponent(folder, feature, component, content) {
  features.set(feature, [...(features.get(feature) ?? []), id('c', component)]);
  folder.components.push(`<Component Id="${id('c', component)}" Guid="${guid(component)}" Win64="yes">${content}</Component>`);
}

function addFiles(root, target, where, feature) {
  for (const name of readdirSync(root).sort()) {
    const path = join(root, name), key = `${where}/${name}`;
    if (statSync(path).isDirectory()) {
      if (!target.folders.has(name)) target.folders.set(name, newFolder());
      addFiles(path, target.folders.get(name), key, feature);
    } else {
      addComponent(target, feature, key, `<File Id="${id('f', key)}" Name="${xml(name)}" Source="${xml(path)}" KeyPath="yes"/>`);
    }
  }
}

const directory = (folder, where) => [...folder.components, ...[...folder.folders].map(([name, child]) =>
  `<Directory Id="${id('d', `${where}/${name}`)}" Name="${xml(name)}">${directory(child, `${where}/${name}`)}</Directory>`)].join('\n');

const marker = (key, value) => `<RegistryValue Root="HKCU" Key="Software\\${key}" Name="Msi" Type="string" Value="${value}" KeyPath="yes"/>`;

// --- the features

// What wixl does not write of a feature: its place in the tree (an odd number opens it) and that nobody can leave the
// required one out (16) or advertise any (8).
const rows = [];
const feature = ({ name, title, description = '', level = 1, required = false, open = false }, children = '') => {
  rows.push(`UPDATE \`Feature\` SET \`Display\` = ${2 * rows.length + (open ? 3 : 2)}, \`Attributes\` = ${required ? 24 : 8} WHERE \`Feature\` = '${name}'`);
  return `<Feature Id="${name}" Title="${xml(title)}" Description="${xml(description)}" Level="${level}">
${(features.get(name) ?? []).map(component => `<ComponentRef Id="${component}"/>`).join('')}
${children}</Feature>
`;
};

/** Feature names cannot have a hyphen. */
const featureName = part => part.replaceAll('-', '_');

function cliFeatures() {
  const parts = readComponents(join(here, '../mutate-net/components.tsv'));
  // Windows installs a feature's parent with it and removes its children with it, so a part hangs below the one it needs.
  const tree = { children: [] };
  const nodes = new Map();
  const group = (parent, title) => {
    let found = parent.children.find(child => child.title === title);
    if (!found) {
      found = { name: `group_${nodes.size}`, title, children: [] };
      nodes.set(found.name, found);
      parent.children.push(found);
    }
    return found;
  };
  for (const part of parts) {
    const parent = part.requires && nodes.get(featureName(part.requires));
    const node = { name: featureName(part.id), title: part.title, description: part.description, group: part.group, children: [] };
    let place = tree;
    if (parent) {
      place = part.group.slice(0, parent.group.length).join() === parent.group.join()
        ? part.group.slice(parent.group.length).reduce(group, parent) : parent;
    } else if (part.group[0] === 'Languages') {
      const language = part.group[1];
      node.title = part.title.startsWith(language) ? language : `${language}: ${part.title}`;
      place = group(tree, 'Languages');
    } else {
      place = part.group.reduce(group, tree);
    }
    nodes.set(node.name, node);
    place.children.push(node);
  }
  const write = node => feature({ ...node, open: node.title === 'Languages' }, node.children.map(write).join(''));
  return feature({ name: 'core', title: 'mutate.net (required)', description: 'The program, the JSON report and the .NET runtime it runs on.', required: true })
    + tree.children.map(write).join('')
    + feature({ name: 'path', title: 'Add to PATH', description: "Lets you run 'mutate' in any terminal." })
    // Off unless chosen, and (the Condition table below) not offered when an installer of its own has put it there.
    + feature({
      name: 'dashboard', title: 'Dashboard', level: 1000,
      description: 'A web page on this computer that keeps and compares your reports. It starts when you sign in, and stops when you sign out.',
    });
}

// --- the content

if (cli) {
  addFiles(join(stage, 'parts/core'), cliFolder, 'mutate.net', 'core');
  for (const { id: part } of readComponents(join(here, '../mutate-net/components.tsv'))) addFiles(join(stage, 'parts', part), cliFolder, 'mutate.net', featureName(part));
  addComponent(cliFolder, 'core', 'mutate.net marker', marker('mutate.net', '1') + '<RemoveFolder Id="RemoveInstallFolder" On="uninstall"/>');
  addComponent(cliFolder, 'path', 'mutate.net path',
    '<RegistryValue Root="HKCU" Key="Software\\mutate.net" Name="MsiPath" Type="string" Value="1" KeyPath="yes"/>');
}
addFiles(join(stage, 'dashboard'), dashboardFolder, 'dashboard', 'dashboard');
addComponent(dashboardFolder, 'dashboard', `${product} dashboard marker`, marker('mutate-dashboard', product)
  + '<RemoveFolder Id="RemoveDashboardFolder" On="uninstall"/>');

const search = (property, root, key, name) =>
  `<Property Id="${property}" Secure="yes"><RegistrySearch Id="${property}Search" Root="${root}" Key="${key}" Name="${name}" Type="raw" Win64="yes"/></Property>`;
const uninstallKey = 'Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall';
const remove = what => `${what} was installed with its .exe installer. Remove it in Settings &gt; Apps first, or use the .exe installer to upgrade it. Its settings and reports stay.`;
const dashboardText = 'The dashboard is at http://localhost:5080 while you are signed in. Its upload key is in [LocalAppDataFolder]mutate-dashboard\\first-install.txt: store it safely and delete the file.';

writeFileSync(out, `<?xml version="1.0" encoding="utf-8"?>
<Wix xmlns="http://schemas.microsoft.com/wix/2006/wi">
<Product Id="*" Name="${cli ? 'mutate.net' : 'mutate.net dashboard'} ${version}" UpgradeCode="${upgradeCode}" Language="1033" Codepage="1252" Version="${version.split('-')[0]}" Manufacturer="Rafsanul Hasan">
<Package InstallerVersion="500" Compressed="yes" InstallScope="perUser" Description="${cli ? 'mutate.net' : 'mutate.net dashboard'} ${version}" Manufacturer="Rafsanul Hasan"/>
<!-- To Windows Installer every preview of a version is that version. -->
<MajorUpgrade AllowSameVersionUpgrades="yes" DowngradeErrorMessage="A newer version is installed already."/>
<Media Id="1" Cabinet="files.cab" EmbedCab="yes"/>
<Property Id="ARPURLINFOABOUT" Value="https://github.com/rafsanulhasan/mutate.net"/>
<Property Id="ARPHELPLINK" Value="https://github.com/rafsanulhasan/mutate.net/blob/main/docs/installation.md"/>
<!-- The folder is this package's alone: always write its files, whatever version they have. -->
<Property Id="REINSTALLMODE" Value="amus"/>
<Property Id="MSIRESTARTMANAGERCONTROL" Value="Disable"/>
${search('DASHBOARDUSERSETUP', 'HKCU', `${uninstallKey}\\mutate-dashboard`, 'InstallLocation')}
${search('DASHBOARDMACHINESETUP', 'HKLM', `${uninstallKey}\\mutate-dashboard`, 'InstallLocation')}
${search('DASHBOARDMSI', 'HKCU', 'Software\\mutate-dashboard', 'Msi')}
${cli ? `${search('MUTATESETUP', 'HKCU', `${uninstallKey}\\mutate.net`, 'InstallLocation')}
<Condition Message="${remove('mutate.net')}">Installed OR NOT MUTATESETUP</Condition>`
    : `<Condition Message="${remove('The dashboard')}">Installed OR NOT (DASHBOARDUSERSETUP OR DASHBOARDMACHINESETUP)</Condition>
<Condition Message="The dashboard was installed with the .msi of mutate.net. Upgrade or remove it with that one.">Installed OR NOT (DASHBOARDMSI = &quot;mutate-net&quot;)</Condition>`}
<Directory Id="TARGETDIR" Name="SourceDir"><Directory Id="LocalAppDataFolder"><Directory Id="ProgramsFolder" Name="Programs">
${cli ? `<Directory Id="InstallFolder" Name="mutate.net">${directory(cliFolder, 'mutate.net')}</Directory>` : ''}
<Directory Id="DashboardFolder" Name="mutate-dashboard">${directory(dashboardFolder, 'dashboard')}</Directory>
</Directory></Directory></Directory>
${cli ? cliFeatures() : feature({ name: 'dashboard', title: 'mutate.net dashboard', required: true })}
<Property Id="WIXUI_EXITDIALOGOPTIONALTEXT" Value="${cli ? `Open a new terminal, go to a test project and run 'mutate'.` : dashboardText}"/>
${cli ? `<CustomAction Id="SetDashboardText" Property="WIXUI_EXITDIALOGOPTIONALTEXT" Value="Run 'mutate' in a new terminal. ${dashboardText}"/>
<InstallUISequence><Custom Action="SetDashboardText" After="ExecuteAction">&amp;dashboard = 3</Custom></InstallUISequence>` : ''}
<UIRef Id="Common"/>
<UIRef Id="Pages"/>
${cli ? '' : '<Property Id="ARPNOMODIFY" Value="1"/>'}
</Product>
<Fragment>
<UI Id="Pages">
${(cli ? [
    ['LicenseDlg', 'Next', 'CustomizeDlg', '1'],
    ['MaintenanceTypeDlg', 'ChangeButton', 'CustomizeDlg', '1'],
    ['VerifyReadyDlg', 'Back', 'CustomizeDlg', 'NOT Installed OR WixUI_InstallMode = "Change"'],
    ['VerifyReadyDlg', 'Back', 'MaintenanceTypeDlg', 'Installed AND NOT WixUI_InstallMode = "Change"'],
  ] : [
    ['LicenseDlg', 'Next', 'VerifyReadyDlg', '1'],
    ['VerifyReadyDlg', 'Back', 'LicenseDlg', 'NOT Installed'],
    ['VerifyReadyDlg', 'Back', 'MaintenanceTypeDlg', 'Installed'],
  ]).map(([dialog, control, next, condition], i) =>
    `<Publish Dialog="${dialog}" Control="${control}" Event="NewDialog" Value="${next}" Order="${2000 + i}" Condition="${xml(condition)}"/>`).join('\n')}
</UI>
</Fragment>
</Wix>
`);

// The license as the installer shows it.
const license = readFileSync(join(stage, cli ? 'parts/core/LICENSE' : 'dashboard/LICENSE'), 'utf8');
writeFileSync(join(dirname(out), 'License.rtf'), `{\\rtf1\\ansi\\deff0{\\fonttbl{\\f0 Tahoma;}}\\f0\\fs16 ${
  license.trim().replace(/[\\{}]/g, '\\$&').split(/\n\s*\n/).map(paragraph => paragraph.replace(/\s*\n\s*/g, ' ')).join('\\par\\par ')}}`);

// wixl knows no Environment, no conditions of features, and no custom actions that run as the user, so msibuild adds these
// rows to its package, one statement a line. Level 0 hides a feature, level 1 installs it unless told not to. "=-" sets the user's variable and takes the entry
// out again on uninstall; "[~];" puts the folder behind what is there.
const environment = [...(cli ? [['mutate.net path', 'InstallFolder']] : []), [`${product} dashboard marker`, 'DashboardFolder']];
const windowless = id('f', 'dashboard/mutate-dashboardw.exe');
// Custom actions with the dashboard's program without a console: no window flashes up. Their exit code is ignored (64),
// because a dashboard that does not start, for example because its port is in use, is installed all the same.
const immediate = 34 + 64; // a command line
const deferred = 18 + 64 + 1024; // a program of the package, while its files are changed
const installed = `DASHBOARDMSI = "${product}"`; // by this product, before
const actions = [
  // An earlier dashboard would lock its files, and Windows looks for that in InstallValidate, at 1400.
  ['StopDashboard', immediate, 'DashboardFolder', '"[DashboardFolder]mutate-dashboardw.exe" service stop --user', installed, 1390],
  ['RemoveDashboard', deferred, windowless, 'service uninstall --user', `&dashboard = 2 AND ${installed} AND NOT UPGRADINGPRODUCTCODE`, 1700],
  ['StartDashboard', deferred, windowless, 'service install --user --key-file "[LocalAppDataFolder]mutate-dashboard\\first-install.txt"',
    `&dashboard = 3 OR (${installed} AND NOT &dashboard = 2)`, 6500],
];
const insert = (table, row) => `INSERT INTO \`${table}\` (${Object.keys(row).map(name => `\`${name}\``).join(', ')}) VALUES (${
  Object.values(row).map(value => typeof value === 'number' ? value : `'${value}'`).join(', ')})`;
writeFileSync(out.replace(/\.wxs$/, '.sql'), [
  'CREATE TABLE `Environment` (`Environment` CHAR(72) NOT NULL, `Name` CHAR(255) NOT NULL LOCALIZABLE, `Value` CHAR(255) LOCALIZABLE, `Component_` CHAR(72) NOT NULL PRIMARY KEY `Environment`)',
  ...environment.map(([component, folder]) =>
    insert('Environment', { Environment: folder, Name: '=-PATH', Value: `[~];[${folder}]`, Component_: id('c', component) })),
  ...(cli ? [
    'CREATE TABLE `Condition` (`Feature_` CHAR(38) NOT NULL, `Level` INT NOT NULL, `Condition` CHAR(255) PRIMARY KEY `Feature_`, `Level`)',
    insert('Condition', { Feature_: 'dashboard', Level: 0, Condition: 'DASHBOARDUSERSETUP OR DASHBOARDMACHINESETUP OR DASHBOARDMSI = "mutate-dashboard"' }),
    // An upgrade keeps it: MigrateFeatureStates does that too, but not everywhere (Wine).
    insert('Condition', { Feature_: 'dashboard', Level: 1, Condition: 'DASHBOARDMSI = "mutate-net"' }),
  ] : []),
  ...actions.map(([Action, Type, Source, Target]) => insert('CustomAction', { Action, Type, Source, Target })),
  ...actions.map(([Action, , , , Condition, Sequence]) => insert('InstallExecuteSequence', { Action, Condition, Sequence })),
  // Where Windows Installer's documentation puts them.
  insert('InstallExecuteSequence', { Action: 'RemoveEnvironmentStrings', Sequence: 3300 }),
  insert('InstallExecuteSequence', { Action: 'WriteEnvironmentStrings', Sequence: 5200 }),
  // The first page of each way in, after the features are known (MigrateFeatureStates, 1200): wixl does not always place them.
  ...Object.entries({ MaintenanceWelcomeDlg: 1295, ResumeDlg: 1296, LicenseDlg: 1297, ProgressDlg: 1299 }).map(([page, sequence]) =>
    `UPDATE \`InstallUISequence\` SET \`Sequence\` = ${sequence} WHERE \`Action\` = '${page}'`),
  ...rows,
  "UPDATE `Property` SET `Value` = 'WIX_DOWNGRADE_DETECTED;WIX_SAME_VERSION_UPGRADE_DETECTED;WIX_UPGRADE_DETECTED;MUTATESETUP;DASHBOARDUSERSETUP;DASHBOARDMACHINESETUP;DASHBOARDMSI' WHERE `Property` = 'SecureCustomProperties'",
  '',
].join('\n'));
