#!/usr/bin/env node
// mutate-js: the JavaScript/TypeScript engine mutate.net drives.
//   mutate-js instrument --root <dir> [--mutate <glob>]... [--exclude-mutator <id>]...   -> JSON on stdout
//   mutate-js test --root <dir> [--runner vitest|jest] [--mutate <glob>]... [--exclude-mutator <id>]... [--max-workers <n>]
//                                                                                         -> JSON lines (see server.mjs)
//   mutate-js instrument ... --checker typescript [--checker-batch <n>]  -> also type-checks every mutant (ts-checker.mjs)
//   mutate-js list-mutators
// `vitest` and `jest` are kept as shorthands for `test --runner vitest|jest`.
import { existsSync, readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
import { catalog } from './mutators.mjs';
import { analyzeProject, findFiles } from './project.mjs';
import { serve } from './server.mjs';
import { startVitestRunner } from './vitest-runner.mjs';
import { startJestRunner } from './jest-runner.mjs';
import { createTypeScriptChecker } from './ts-checker.mjs';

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
    else if (arg === '--runner') options.runner = value();
    else if (arg === '--checker') options.checker = value();
    else if (arg === '--ts-checker') options.checker = 'typescript';
    else if (arg === '--checker-batch') options.checkerBatch = Number(value());
    else throw new Error(`Unknown option ${arg}`);
  }

  return { command, options };
}

/** The support files sit next to this file in the source tree, and next to the bundle in dist/ or the .NET tool. */
function supportFile(name) {
  const here = path.dirname(fileURLToPath(import.meta.url));
  for (const candidate of [path.join(here, name), path.join(here, '..', 'src', name)]) {
    if (existsSync(candidate)) return candidate;
  }

  throw new Error(`${name} not found next to mutate-js.`);
}

/** Vitest or Jest, from the project's package.json; Vitest wins when it has both. */
export function detectRunner(root) {
  let pkg = {};
  try {
    pkg = JSON.parse(readFileSync(path.join(root, 'package.json'), 'utf8'));
  } catch {
    // No package.json: look at node_modules below.
  }

  const deps = { ...pkg.dependencies, ...pkg.devDependencies };
  if ('vitest' in deps) return 'vitest';
  if ('jest' in deps) return 'jest';
  if (existsSync(path.join(root, 'node_modules', 'vitest'))) return 'vitest';
  if (existsSync(path.join(root, 'node_modules', 'jest'))) return 'jest';
  throw new Error('Neither Vitest nor Jest is installed in this project. Add one, or pass --runner.');
}

function startRunner(options) {
  const runner = options.runner ?? detectRunner(options.root);
  switch (runner) {
    case 'vitest':
      return startVitestRunner({ ...options, setupFile: supportFile('vitest-setup.mjs') });
    case 'jest':
      return startJestRunner({ ...options, environmentFile: supportFile('jest-environment.cjs'), transformerFile: supportFile('jest-transformer.cjs') });
    default:
      throw new Error(`Unknown test runner '${runner}'. Use vitest or jest.`);
  }
}

/** Runs the --checker over the found mutants, marking the ones that do not compile; null without a checker. */
function runChecker(options, mutants) {
  if (!options.checker) return null;
  if (options.checker !== 'typescript') throw new Error(`Unknown checker '${options.checker}'. Use typescript.`);
  const started = performance.now();
  const checker = createTypeScriptChecker(options.root, options.checkerBatch > 0 ? { maxBatch: options.checkerBatch } : {});
  const result = checker.check(mutants);
  return { name: 'typescript', version: checker.ts.version, ...result, checkMs: result.durationMs, durationMs: Math.round(performance.now() - started) };
}

const { command, options } = parseArgs(process.argv.slice(2));
switch (command) {
  case 'instrument': {
    const files = findFiles(options.root, options.mutate);
    const { mutants, errors } = analyzeProject(options.root, files, options);
    const checker = runChecker(options, mutants);
    process.stdout.write(JSON.stringify({ files, mutants, errors, ...(checker ? { checker } : {}) }));
    break;
  }
  case 'test':
    await serve(() => startRunner(options));
    break;
  case 'vitest':
  case 'jest':
    await serve(() => startRunner({ ...options, runner: command }));
    break;
  case 'list-mutators':
    for (const m of catalog) process.stdout.write(`${m.id}\t${m.description}\n`);
    break;
  default:
    process.stderr.write('Usage: mutate-js instrument|test|list-mutators --root <dir> [--runner vitest|jest] [--mutate <glob>]... [--checker typescript]\n');
    process.exit(2);
}
