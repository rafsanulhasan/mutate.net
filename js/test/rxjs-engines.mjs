// Runs every RxJS mutant of fixtures/rxjs on the JavaScript engines of this machine and compares what they do:
//   node test/rxjs-engines.mjs [name=command ...]
// A command gets the path of a script as its last argument; `browser:<path>` starts a Chromium at that path. Without
// arguments it uses the engines it finds. The script is plain ECMAScript with everything bundled, and says its answer
// with print or console.log, so a bare engine without Node's or a browser's API can run it.
import { execFileSync } from 'node:child_process';
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { build } from 'esbuild';
import { analyzeProject, instrumentFile } from '../src/project.mjs';
import { RUNTIME_NAME } from '../src/instrument.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));
const fixture = path.join(here, 'fixtures/rxjs');

/** Mutates streams.mjs with the given mutate.net engine ("babel" or the path of the Rust one): { code, mutants }. */
export function mutateFixture(engine) {
  const saved = process.env.MUTATE_JS_CORE;
  process.env.MUTATE_JS_CORE = engine;
  try {
    const project = analyzeProject(fixture, ['streams.mjs']);
    if (project.errors.length) throw new Error(project.errors.join('\n'));
    const code = instrumentFile(project, path.join(fixture, 'streams.mjs'));
    return { code, mutants: project.mutants.filter((m) => m.mutatorId.startsWith('rx.')) };
  } finally {
    if (saved === undefined) delete process.env.MUTATE_JS_CORE;
    else process.env.MUTATE_JS_CORE = saved;
  }
}

/** One script with RxJS, the mutated streams and the checks. `last` is what it does with the answer (`answer`). */
async function bundle({ code, mutants }, { last, format = 'iife', target = 'es2020' }) {
  const runtime = '{ active: 0, capture: false, hits: new Set(), is(id) { return id === this.active; } }';
  const result = await build({
    stdin: {
      contents: `import { runMutants } from './checks.mjs';\nconst answer = runMutants(globalThis.${RUNTIME_NAME}, ${JSON.stringify(mutants.map((m) => m.id))});\n${last}`,
      resolveDir: fixture,
    },
    banner: { js: `globalThis.${RUNTIME_NAME} = ${runtime};` },
    bundle: true,
    write: false,
    // Boa does not parse RxJS's function called `using` under its own name.
    minifyIdentifiers: true,
    format,
    target,
    // RxJS's ES5 build, for engines without classes.
    mainFields: ['module', 'main'],
    conditions: ['node'],
    plugins: [{ name: 'mutated', setup: (b) => b.onLoad({ filter: /streams\.mjs$/ }, () => ({ contents: code, loader: 'js', resolveDir: fixture })) }],
  });
  return result.outputFiles[0].text;
}

function inFolder(text, name, run) {
  const folder = mkdtempSync(path.join(tmpdir(), 'mutate-rxjs-'));
  try {
    const file = path.join(folder, name);
    writeFileSync(file, text);
    return run(file);
  } finally {
    rmSync(folder, { recursive: true, force: true });
  }
}

/** The answer of the Node that runs this. */
export async function checkOnNode(mutated) {
  const script = await bundle(mutated, { last: 'console.log(JSON.stringify(answer));' });
  return inFolder(script, 'check.js', (file) => JSON.parse(execFileSync(process.execPath, [file], { maxBuffer: 1 << 28 }).toString()));
}

/** Engines without classes or arrow functions get ES5, with the few parts of ES2015's library that RxJS and the checks need. */
async function es5(script) {
  const { default: ts } = await import('typescript');
  const { outputText } = ts.transpileModule(script, { compilerOptions: { target: ts.ScriptTarget.ES5, downlevelIteration: true, ignoreDeprecations: '5.0' } });
  return readFileSync(path.join(fixture, 'es5-library.js'), 'utf8') + outputText;
}

function runBrowser(executable, script) {
  const page = `<!doctype html><title>checks</title><pre></pre><script>${script.replaceAll('</script', '<\\/script')}</script>`;
  return inFolder(page, 'check.html', (file) => {
    const args = ['--headless', '--no-sandbox', '--disable-gpu', '--virtual-time-budget=60000', '--dump-dom', pathToFileURL(file).href];
    const dom = execFileSync(executable, args, { maxBuffer: 1 << 28, stdio: ['ignore', 'pipe', 'ignore'], timeout: 120_000 }).toString();
    return /<pre>(.*)<\/pre>/s.exec(dom)[1];
  });
}

/** Runs the checks on one engine. A name that starts with "es5:" gets the ES5 script. */
async function runOn(name, command, mutated) {
  const last = "const text = encodeURIComponent(JSON.stringify(answer));\nif (typeof document !== 'undefined') document.querySelector('pre').textContent = text;\nelse if (typeof print === 'function') print(text);\nelse console.log(text);";
  let script = await bundle(mutated, { last });
  if (name.startsWith('es5:')) script = await es5(script);
  let output;
  if (command.startsWith('browser:')) output = runBrowser(command.slice(8), script);
  else {
    const [program, ...args] = command.split(' ');
    output = inFolder(script, 'check.js', (file) => execFileSync(program, [...args, file], { maxBuffer: 1 << 28, stdio: ['ignore', 'pipe', 'pipe'], timeout: 600_000 }).toString());
  }

  return JSON.parse(decodeURIComponent(output.trim().split('\n').at(-1).trim()));
}

/** Says where two answers part, or undefined when they are the same. */
function firstDifference(actual, wanted) {
  for (const name of Object.keys(wanted.original)) {
    if (actual.original[name] !== wanted.original[name]) return `${name} gives "${actual.original[name]}", not "${wanted.original[name]}"`;
  }

  const id = Object.keys(wanted.changed).find((i) => JSON.stringify(actual.changed[i]) !== JSON.stringify(wanted.changed[i]));
  return id && `mutant ${id} gives ${JSON.stringify(actual.changed[id])}, not ${JSON.stringify(wanted.changed[id])}`;
}

const usual = ['node', 'deno run', 'bun', 'jsc', 'gjs', 'js', 'qjs', 'hermes'];

function found() {
  return usual.filter((command) => {
    try {
      execFileSync(process.platform === 'win32' ? 'where' : 'which', [command.split(' ')[0]], { stdio: 'ignore' });
      return true;
    } catch {
      return false;
    }
  }).map((command) => `${command.split(' ')[0]}=${command}`);
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const core = path.resolve(here, '../../rust/mutate-js-core/target/release', process.platform === 'win32' ? 'mutate-js-core.exe' : 'mutate-js-core');
  const engines = process.argv.length > 2 ? process.argv.slice(2) : found();
  const list = [['Rust', mutateFixture(core)], ['Babel', mutateFixture('babel')]];
  const expected = JSON.stringify(await checkOnNode(list[0][1]));
  const count = JSON.parse(expected).changed;
  console.log(`${Object.keys(count).length} mutants, ${Object.values(count).filter((c) => Object.keys(c).length > 0).length} change what a stream does on Node ${process.version}.`);
  for (const engine of engines) {
    const at = engine.indexOf('=');
    const name = engine.slice(0, at);
    for (const [by, mutated] of list) {
      let verdict;
      try {
        const difference = firstDifference(await runOn(name, engine.slice(at + 1), mutated), JSON.parse(expected));
        verdict = difference ? `DIFFERENT answer than Node: ${difference}` : 'same answer as Node';
      } catch (error) {
        verdict = `FAILED: ${String(error.stderr || error.message).trim().split('\n').slice(0, 3).join(' | ')}`;
      }

      if (!verdict.startsWith('same')) process.exitCode = 1;
      console.log(`${name.replace('es5:', '').padEnd(24)} ${by.padEnd(6)} ${verdict}`);
    }
  }
}
