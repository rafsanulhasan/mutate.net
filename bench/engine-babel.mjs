// Runs the Babel engine's analysis and placement on a folder, phase by phase, the way `mutate-js-core instrument
// --emit-code` does, and prints one `mutate-stats` line per phase to stdout. Run it under `node --trace-gc-nvp` and
// the GC lines between two markers give that phase's allocations (bench/Run-Benchmarks.ps1 sums them). With
// --expose-gc a full GC at the end of each phase (outside the timed span) flushes the phase's allocations into the trace.
//   node --trace-gc-nvp --expose-gc bench/engine-babel.mjs <root>
import { performance } from 'node:perf_hooks';
import { findFiles, analyzeProject, instrumentFile } from '../js/src/project.mjs';
import path from 'node:path';

const root = path.resolve(process.argv[2]);
let started = performance.now();
let cpu = process.cpuUsage();
const begin = started;
function phase(name) {
  const now = performance.now();
  const used = process.cpuUsage(cpu);
  globalThis.gc?.();
  process.stdout.write(`\nmutate-stats phase=${name} ms=${(now - started).toFixed(1)} cpu_ms=${((used.user + used.system) / 1000).toFixed(1)}\n`);
  started = performance.now();
  cpu = process.cpuUsage();
}

const files = findFiles(root, []);
phase('find-files');
const project = analyzeProject(root, files, {});
phase('analyze');
const code = {};
for (const file of files) code[file] = instrumentFile(project, path.join(root, file));
phase('place');
const json = JSON.stringify({ files, mutants: project.mutants, errors: project.errors, code });
phase('write-json');
const usage = process.resourceUsage();
process.stdout.write(`\nmutate-stats phase=total ms=${(performance.now() - begin).toFixed(1)} mutants=${project.mutants.length} json_bytes=${json.length} max_rss_kb=${usage.maxRSS}\n`);
