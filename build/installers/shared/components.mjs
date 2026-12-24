// The tree of the CLI's parts in components.tsv, for the installers that Node.js scripts build (.msi and .pkg).
import { readFileSync } from 'node:fs';

/** The parts in the order of the file: { id, requires (or null), group (an array of titles), title, description }. */
export function readComponents(file) {
  return readFileSync(file, 'utf8').split('\n').filter(line => line && !line.startsWith('#')).map(line => {
    const [id, requires, group, title, description] = line.split('|');
    return { id, requires: requires === '-' ? null : requires, group: group.split('/'), title, description };
  });
}

/** Text for XML content and attributes. */
export const xml = text => String(text).replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c]);

/** The --name value pairs of a command line. */
export function readOptions(names) {
  const options = {};
  for (let i = 2; i < process.argv.length; i += 2) {
    const name = process.argv[i].replace(/^--/, '');
    if (!names.includes(name) || i + 1 === process.argv.length) throw new Error(`Unknown option or no value: ${process.argv[i]}`);
    options[name] = process.argv[i + 1];
  }
  for (const name of names) if (options[name] === undefined) throw new Error(`--${name} is missing`);
  return options;
}
