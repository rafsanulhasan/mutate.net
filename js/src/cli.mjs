#!/usr/bin/env node
// mutate-js: the JavaScript/TypeScript engine mutate.net drives.
//   mutate-js instrument --root <dir> [--mutate <glob>]... [--exclude-mutator <id>]...   -> JSON on stdout
//   mutate-js vitest --root <dir> [--mutate <glob>]... [--exclude-mutator <id>]... [--max-workers <n>]  -> JSON lines (see vitest-runner)
//   mutate-js list-mutators
import { existsSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
import { catalog } from './mutators.mjs';
import { analyzeProject, findFiles } from './project.mjs';
import { serve } from './vitest-runner.mjs';

function parseArgs(argv) {
  const options = { mutate: [], excludeMutators: [] };
  const [command, ...rest] = argv;
  for (let i = 0; i < rest.length; i++) {
    const arg = rest[i];
    const value = () => rest[++i];
    if (arg === '--root') options.root = path.resolve(value());
    else if (arg === '--mutate') options.mutate.push(value());
    else if (arg === '--exclude-mutator') options.excludeMutators.push(value());
    else if (arg === '--max-workers') options.maxWorkers = Number(value());
    else throw new Error(`Unknown option ${arg}`);
  }

  return { command, options };
}

/** The setup file sits next to this file in the source tree and next to the bundle in dist/. */
function setupFile() {
  const here = path.dirname(fileURLToPath(import.meta.url));
  for (const candidate of [path.join(here, 'vitest-setup.mjs'), path.join(here, '..', 'src', 'vitest-setup.mjs')]) {
    if (existsSync(candidate)) return candidate;
  }

  throw new Error('vitest-setup.mjs not found next to mutate-js.');
}

const { command, options } = parseArgs(process.argv.slice(2));
switch (command) {
  case 'instrument': {
    const files = findFiles(options.root, options.mutate);
    const { mutants, errors } = analyzeProject(options.root, files, options);
    process.stdout.write(JSON.stringify({ files, mutants, errors }));
    break;
  }
  case 'vitest':
    await serve({ ...options, setupFile: setupFile() });
    break;
  case 'list-mutators':
    for (const m of catalog) process.stdout.write(`${m.id}\t${m.description}\n`);
    break;
  default:
    process.stderr.write('Usage: mutate-js instrument|vitest|list-mutators --root <dir> [--mutate <glob>]...\n');
    process.exit(2);
}
