#!/usr/bin/env node
// mutate-js: the JavaScript/TypeScript engine mutate.net drives.
//   mutate-js instrument --root <dir> [--mutate <glob>]... [--exclude-mutator <id>]...   -> JSON on stdout
//   mutate-js test --root <dir> [--runner <name>] [--mutate <glob>]... [--exclude-mutator <id>]... [--max-workers <n>]
//                  [--runner-config <file>] [--node-arg <arg>]... [--test-file <glob>]... [--command <command>]
//                                                                                         -> JSON lines (see server.mjs)
//     runners: vitest, jest, mocha, jasmine, karma, cucumber, tap, command (default: from package.json)
//   mutate-js instrument ... --checker typescript [--checker-batch <n>]  -> also type-checks every mutant (ts-checker.mjs)
//   mutate-js coverage --root <dir> --out <file> [the options of "test"]
//                                     -> runs all tests once and writes the lines, branches and functions they ran (coverage.mjs)
//   mutate-js list-mutators
// `vitest` and `jest` are kept as shorthands for `test --runner vitest|jest`.
import { existsSync, writeFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
import { catalog } from './mutators.mjs';
import { analyzeProject, findFiles } from './project.mjs';
import { measureCoverage } from './coverage.mjs';
import { serve } from './server.mjs';
import { startVitestRunner } from './vitest-runner.mjs';
import { startJestRunner } from './jest-runner.mjs';
import { startWorkerRunner } from './worker-runner.mjs';
import { startCommandRunner, startTapRunner } from './process-runner.mjs';
import { detectRunner, RUNNERS } from './detect-runner.mjs';
import { createTypeScriptChecker } from './ts-checker.mjs';

function parseArgs(argv) {
  const options = { mutate: [], excludeMutators: [], nodeArgs: [], testFiles: [] };
  const [command, ...rest] = argv;
  for (let i = 0; i < rest.length; i++) {
    const arg = rest[i];
    const value = () => rest[++i];
    if (arg === '--root') options.root = path.resolve(value());
    else if (arg === '--mutate') options.mutate.push(value());
    else if (arg === '--exclude-mutator') options.excludeMutators.push(value());
    else if (arg === '--max-workers') options.maxWorkers = Number(value());
    else if (arg === '--runner') options.runner = value();
    else if (arg === '--runner-config') options.config = path.resolve(options.root ?? '.', value());
    else if (arg === '--node-arg') options.nodeArgs.push(value());
    else if (arg === '--test-file') options.testFiles.push(value());
    else if (arg === '--out') options.out = path.resolve(value());
    else if (arg === '--command') options.command = value();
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

/** The --runner-config path as the test worker sees it: relative, so it names the file in the project's copy. */
function inSandbox({ root, config }) {
  if (!config) return undefined;
  const relative = path.relative(root, config);
  return relative.startsWith('..') || path.isAbsolute(relative) ? config : relative;
}

function startRunner(options) {
  const runner = options.runner ?? detectRunner(options.root);
  switch (runner) {
    case 'vitest':
      return startVitestRunner({ ...options, setupFile: supportFile('vitest-setup.mjs') });
    case 'jest':
      return startJestRunner({ ...options, environmentFile: supportFile('jest-environment.cjs'), transformerFile: supportFile('jest-transformer.cjs') });
    case 'mocha':
    case 'jasmine':
    case 'cucumber':
    case 'karma':
      // Karma loads its page again for every run; the others keep what they imported.
      return startWorkerRunner({ ...options, config: inSandbox(options), runner, reloads: runner === 'karma', workerFile: supportFile('test-worker.mjs') });
    case 'tap':
      return startTapRunner({ ...options, hookFile: supportFile('tap-hook.mjs') });
    case 'command':
      return startCommandRunner(options);
    default:
      throw new Error(`Unknown test runner '${runner}'. Use ${RUNNERS.join(', ')}.`);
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
  case 'coverage': {
    const files = findFiles(options.root, options.mutate);
    const result = await measureCoverage({ root: options.root, files, start: (project) => startRunner({ ...options, project }) });
    writeFileSync(options.out, JSON.stringify(result));
    // A runner may keep the process alive.
    process.exit(0);
    break;
  }
  case 'vitest':
  case 'jest':
    await serve(() => startRunner({ ...options, runner: command }));
    break;
  case 'list-mutators':
    for (const m of catalog) process.stdout.write(`${m.id}\t${m.description}\n`);
    break;
  default:
    process.stderr.write('Usage: mutate-js instrument|test|coverage|list-mutators --root <dir> [--runner <name>] [--mutate <glob>]... [--checker typescript]\n');
    process.exit(2);
}
