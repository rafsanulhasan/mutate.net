// Runners that start a new process for every run, on an instrumented copy of the project:
//
//   tap      one Node.js process per test file, for node-tap, node:test, tape and anything else whose test files
//            run with plain "node file" and end with a non-zero exit code when a test fails. A test is a file.
//   command  any shell command ("npm test"); a zero exit code means the tests passed. The whole command is the one
//            test, and as what it reaches cannot be known for sure, it runs for every mutant. The switch in the
//            instrumented code itself (RUNTIME_PRELUDE) counts hits, as the command may start any runner.
//
// The mutant is passed in environment variables, which processes the tests start inherit.
import { spawn } from 'node:child_process';
import { existsSync, globSync, mkdtempSync, readFileSync, readdirSync, rmSync } from 'node:fs';
import { availableParallelism, tmpdir } from 'node:os';
import path from 'node:path';
import { pathToFileURL } from 'node:url';
import { analyzeProject, findFiles } from './project.mjs';
import { addHits } from './recorder.mjs';
import { createSandbox } from './sandbox.mjs';

export const DEFAULT_TAP_FILES = [
  '**/{test,tests,__tests__}/**/*.{js,mjs,cjs,jsx,ts,mts,cts,tsx}',
  '**/*.{test,tests,spec}.{js,mjs,cjs,jsx,ts,mts,cts,tsx}',
  '**/{test,tests}.{js,mjs,cjs,jsx,ts,mts,cts,tsx}',
];
const OUTPUT_TAIL = 4000;
/** How long a command may take to end by itself after the hit limit was reached, in ms. */
const LIMIT_GRACE = 1000;
/** A failed assertion in TAP output; "# TODO" and "# SKIP" ones do not fail the file. */
const NOT_OK = /^\s*not ok\b(?!.*#\s*(?:TODO|SKIP))/im;

function setUp({ root, mutate = [], excludeMutators = [] }) {
  const project = analyzeProject(root, findFiles(root, mutate), { excludeMutators });
  const sandbox = createSandbox(root, project);
  const children = new Set();
  process.on('exit', () => {
    for (const child of children) child.kill('SIGKILL');
    sandbox.remove();
  });

  /** Runs a process to its end: { code, output }. `watch` sees the output so far and may ask to stop it. */
  function execute(command, args, options, watch) {
    return new Promise((resolve, reject) => {
      const child = spawn(command, args, { cwd: sandbox.directory, stdio: ['ignore', 'pipe', 'pipe'], ...options });
      children.add(child);
      let output = '';
      let stopped = false;
      const read = (chunk) => {
        output = (output + chunk).slice(-OUTPUT_TAIL);
        if (!stopped && watch?.(output)) {
          stopped = true;
          child.kill('SIGKILL');
        }
      };
      child.stdout.setEncoding('utf8').on('data', read);
      child.stderr.setEncoding('utf8').on('data', read);
      child.on('error', reject);
      child.on('close', (code) => {
        children.delete(child);
        resolve({ code: stopped ? 1 : code, output: output.trim() });
      });
      // A process the tests left running can hold the pipes open after the test process itself has ended.
      child.on('exit', () => setTimeout(() => {
        child.stdout.destroy();
        child.stderr.destroy();
      }, 1000).unref());
    });
  }

  return { project, sandbox, execute };
}

function runner(name, project, coverage, run) {
  return {
    name,
    project,
    async handle(request) {
      switch (request.cmd) {
        case 'coverage':
          return { staticHits: [], staticHitCounts: [], mutants: project.mutants.length, ...(await coverage()) };
        case 'run':
          return run(request);
        case 'exit':
          return { closed: true };
        default:
          throw new Error(`Unknown command ${request.cmd}`);
      }
    },
  };
}

export async function startCommandRunner({ command = 'npm test', ...options }) {
  const { project, sandbox, execute } = setUp(options);
  const bin = path.join(sandbox.directory, 'node_modules', '.bin');

  /** Runs the command: { code, output, counts, limitReached, busy }. `count` turns counting on when there is no limit. */
  async function start({ mutant = 0, hitLimit = 0, count = false }) {
    const folder = count || hitLimit > 0 ? mkdtempSync(path.join(tmpdir(), 'mutate-command-')) : '';
    const env = { ...process.env, MUTATE_ACTIVE_MUTANT: String(mutant), MUTATE_HIT_LIMIT: String(hitLimit), MUTATE_COUNTS: folder };
    // Like npx, find the project's own tools. Windows spells the variable "Path".
    const pathName = Object.keys(env).find((key) => key.toUpperCase() === 'PATH') ?? 'PATH';
    env[pathName] = `${bin}${path.delimiter}${env[pathName] ?? ''}`;
    const limitFile = path.join(folder, 'limit');
    let timer;
    try {
      const ended = execute(command, [], { shell: true, env });
      // The rest of the tests may take long, or never end: once the limit is reached the verdict is known.
      const stuck = new Promise((resolve) => {
        if (hitLimit > 0) timer = setInterval(() => existsSync(limitFile) && setTimeout(resolve, LIMIT_GRACE, { busy: true }), 100);
      });
      const result = await Promise.race([ended, stuck]);
      return { ...result, limitReached: hitLimit > 0 && existsSync(limitFile), counts: count ? readCounts(folder) : new Map() };
    } finally {
      clearInterval(timer);
      if (folder) rmSync(folder, { recursive: true, force: true, maxRetries: 3 });
    }
  }

  return runner(
    'command',
    project,
    async () => {
      const started = performance.now();
      const { code, output, counts } = await start({ count: true });
      const hits = project.mutants.filter((m) => m.status === 'Pending').map((m) => m.id);
      return {
        tests: [{
          id: command,
          name: command,
          file: null,
          line: null,
          state: code === 0 ? 'passed' : 'failed',
          duration: performance.now() - started,
          hits,
          hitCounts: hits.map((id) => counts.get(id) ?? 0),
          fingerprint: sandbox.fingerprint(),
        }],
        errors: code === 0 ? [] : [`'${command}' ended with exit code ${code}. ${output}`],
      };
    },
    async ({ mutant, hitLimit = 0 }) => {
      const { code, limitReached, busy = false } = await start({ mutant, hitLimit });
      return { killedBy: limitReached || code === 0 ? null : command, ran: 1, hitLimit: limitReached, busy };
    },
  );
}

/**
 * Adds up what the switches counted: each process (and each test file's own global scope) has a file with "id count "
 * entries. The real count is less than twice the last one written, so that is doubled.
 */
function readCounts(folder) {
  const totals = new Map();
  for (const name of readdirSync(folder)) {
    const numbers = readFileSync(path.join(folder, name), 'utf8').trim().split(' ').map(Number);
    const highest = new Map();
    for (let i = 0; i + 1 < numbers.length; i += 2) highest.set(numbers[i], numbers[i + 1]);
    for (const [id, count] of highest) totals.set(id, Math.min((totals.get(id) ?? 0) + count * 2, 2 ** 31 - 1));
  }

  return totals;
}

export async function startTapRunner({ testFiles = [], nodeArgs = [], hookFile, ...options }) {
  const { project, sandbox, execute } = setUp(options);
  const cwd = sandbox.directory;
  const patterns = testFiles.length > 0 ? testFiles : DEFAULT_TAP_FILES;
  const files = [...new Set(patterns.flatMap((pattern) => globSync(pattern, { cwd, exclude: (f) => (f.name ?? f) === 'node_modules' })))]
    .map((file) => file.split(path.sep).join('/'))
    .filter((file) => !/\.d\.[cm]?ts$/.test(file) && !project.analyses.has(path.join(options.root, file)))
    .sort();
  if (files.length === 0) {
    sandbox.remove();
    throw new Error(`No test files match ${patterns.join(', ')}. Name them with --test-files.`);
  }

  const args = [...nodeArgs];
  // TypeScript tests need a loader; take tsx when the project has it and nothing else was asked for.
  const loads = args.some((arg) => /^(--import|--loader|--experimental-loader|--require|-r)(=|$)/.test(arg));
  if (!loads && files.some((file) => /\.[cm]?tsx?$/.test(file)) && existsSync(path.join(cwd, 'node_modules', 'tsx'))) args.push('--import', 'tsx');
  if (!args.some((arg) => arg.startsWith('--test-reporter'))) args.push('--test-reporter=tap');

  async function runFile(file, { mutant = 0, hitLimit = 0, capture = false }) {
    const reports = mkdtempSync(path.join(tmpdir(), 'mutate-tap-'));
    const env = {
      ...process.env,
      // Through NODE_OPTIONS the hook also loads in the Node.js processes and workers a test starts.
      NODE_OPTIONS: `${process.env.NODE_OPTIONS ?? ''} --import=${pathToFileURL(hookFile).href}`.trim(),
      MUTATE_ACTIVE_MUTANT: String(mutant),
      MUTATE_HIT_LIMIT: String(hitLimit),
      MUTATE_CAPTURE: capture ? '1' : '',
      MUTATE_REPORTS: reports,
    };
    try {
      const started = performance.now();
      const result = await execute(process.execPath, [...args, file], { env }, capture ? undefined : (output) => NOT_OK.test(output));
      const hits = new Map();
      let limitReached = false;
      for (const name of readdirSync(reports)) {
        const report = JSON.parse(readFileSync(path.join(reports, name), 'utf8'));
        limitReached ||= report.limitReached === true;
        addHits(hits, report.hits ?? []);
      }

      return { ...result, duration: performance.now() - started, hits, limitReached };
    } finally {
      rmSync(reports, { recursive: true, force: true, maxRetries: 3 });
    }
  }

  async function coverage() {
    const tests = [];
    const queue = [...files.entries()];
    const next = async () => {
      for (let entry = queue.shift(); entry; entry = queue.shift()) {
        const [index, file] = entry;
        const { code, output, duration, hits } = await runFile(file, { capture: true });
        if (code !== 0) process.stderr.write(`${file} ended with exit code ${code}:\n${output}\n`);
        tests[index] = {
          id: file,
          name: path.posix.basename(file),
          file: path.join(options.root, file),
          line: null,
          state: code === 0 ? 'passed' : 'failed',
          duration,
          hits: [...hits.keys()],
          hitCounts: [...hits.values()],
        };
      }
    };
    await Promise.all(Array.from({ length: Math.max(1, Math.floor(availableParallelism() / 2)) }, next));
    return { tests, errors: [] };
  }

  async function run({ mutant, tests, hitLimit = 0 }) {
    let ran = 0;
    for (const test of tests) {
      const file = typeof test === 'string' ? test : test.id;
      const { code, limitReached } = await runFile(file, { mutant, hitLimit });
      ran++;
      if (limitReached) return { killedBy: null, ran, hitLimit: true };
      if (code !== 0) return { killedBy: file, ran, hitLimit: false };
    }

    return { killedBy: null, ran, hitLimit: false };
  }

  return runner('tap', project, coverage, run);
}
