// Turns a bench/results/<date>.json file into the Markdown tables of docs/benchmarks.md.
//   node bench/format-results.mjs bench/results/2026-12-19.json > tables.md
import { readFileSync } from 'node:fs';

const results = JSON.parse(readFileSync(process.argv[2], 'utf8'));
const s = results.scenarios;
const out = [];
const ms = (v) => (v == null ? '–' : v >= 10000 ? `${(v / 1000).toFixed(1)} s` : `${Math.round(v).toLocaleString('en-US')} ms`);
const mb = (v) => (v == null ? '–' : v >= 1024 ? `${(v / 1024).toFixed(2)} GB` : `${v >= 100 ? Math.round(v) : v.toFixed(1)} MB`);
const n = (v) => (v == null ? '–' : Math.round(v).toLocaleString('en-US'));
const table = (head, rows) => {
  out.push(`| ${head.join(' | ')} |`, `| ${head.map((h, i) => (i ? '---:' : '---')).join(' | ')} |`);
  for (const r of rows) out.push(`| ${r.join(' | ')} |`);
  out.push('');
};

out.push(`Measured ${results.date} on ${results.machine.cpu} (${results.machine.cores}), ${results.machine.ramGb} GB RAM, ${results.machine.os}; .NET SDK ${results.machine.dotnet}, Node.js ${results.machine.node}, ${results.machine.rustc}. Median of ${results.runs} runs after one warm-up run.`, '');

const whole = [
  ['C#, Calculator sample, first run (MSBuild load)', 'csharp-calculator-msbuild'],
  ['C#, Calculator sample, cached compiler inputs', 'csharp-calculator-cached'],
  ['C#, Calculator sample, incremental (results reused)', 'csharp-calculator-incremental'],
  ['C#, Mutate.Core, no tests', 'csharp-mutate.core-notest'],
  ['C#, Mutate.CSharp, no tests', 'csharp-mutate.csharp-notest'],
];
out.push('### Whole runs', '');
table(
  ['Run', 'Front end', 'Mutants', 'Wall time', 'CPU time (all processes)', 'Peak memory (all processes)', 'Tool peak memory', 'Processes'],
  [
    ...whole.flatMap(([label, key]) => ['tool', 'app'].filter((f) => s[`${key}-${f}`]).map((f) => {
      const r = s[`${key}-${f}`];
      return [label, f === 'tool' ? '`dotnet mutate`' : '`mutate.exe`', n(r.mutants), ms(r.wallMs), ms(r.cpuMs), mb(r.peakWorkingSetMb), mb(r.toolPeakWorkingSetMb), n(r.processes)];
    })),
    ...['js-calculator', 'jest-calculator'].flatMap((sample) => ['babel', 'rust'].filter((e) => s[`js-${sample}-${e}`]).map((e) => {
      const r = s[`js-${sample}-${e}`];
      const label = `${sample === 'js-calculator' ? 'TypeScript on Vitest' : 'TypeScript on Jest'}, ${e === 'babel' ? 'Babel engine' : 'Rust engine'}`;
      return [label, '`dotnet mutate`', n(r.mutants), ms(r.wallMs), ms(r.cpuMs), mb(r.peakWorkingSetMb), mb(r.toolPeakWorkingSetMb), n(r.processes)];
    })),
  ],
);

const phaseTable = (title, keys) => {
  const present = keys.filter(([, k]) => s[k]);
  if (!present.length) return;
  out.push(`### ${title}`, '');
  const names = [...new Set(present.flatMap(([, k]) => Object.keys(s[k].phases)))];
  table(
    ['Phase', ...present.map(([label]) => label)],
    names.map((p) => [p, ...present.map(([, k]) => {
      const v = s[k].phases[p];
      if (!v) return '–';
      return [ms(v.ms), v.cpuMs != null ? `CPU ${ms(v.cpuMs)}` : null, v.allocMb != null ? `alloc ${mb(v.allocMb)}` : null].filter(Boolean).join('<br>');
    })]),
  );
};

phaseTable('C# phases (`dotnet mutate`, in-process CPU and allocations)', [
  ['Calculator, MSBuild load', 'csharp-calculator-msbuild-tool'],
  ['Calculator, cached inputs', 'csharp-calculator-cached-tool'],
  ['Mutate.Core', 'csharp-mutate.core-notest-tool'],
  ['Mutate.CSharp', 'csharp-mutate.csharp-notest-tool'],
]);
phaseTable('C# phases (`mutate.exe`, ReadyToRun)', [
  ['Calculator, MSBuild load', 'csharp-calculator-msbuild-app'],
  ['Calculator, cached inputs', 'csharp-calculator-cached-app'],
  ['Mutate.Core', 'csharp-mutate.core-notest-app'],
  ['Mutate.CSharp', 'csharp-mutate.csharp-notest-app'],
]);
phaseTable('JavaScript/TypeScript phases (`dotnet mutate`, in-process CPU and allocations)', [
  ['Vitest, Babel', 'js-js-calculator-babel'],
  ['Vitest, Rust', 'js-js-calculator-rust'],
  ['Jest, Babel', 'js-jest-calculator-babel'],
  ['Jest, Rust', 'js-jest-calculator-rust'],
]);

out.push('### The engines alone: find, analyze and place every mutant', '');
const engines = [['Vitest 5 `dist/` (65 files)', 'vitest-dist'], ['Calculator sample (1 file)', 'js-calculator']];
const engineRows = [];
for (const [label, key] of engines) {
  for (const e of ['babel', 'rust']) {
    const r = s[`engine-${key}-${e}`];
    if (!r) continue;
    const p = r.phases;
    const alloc = Object.values(p).reduce((a, v) => a + (v.allocMb ?? 0), 0);
    const mutants = r.engineTotal?.mutants ?? s[`engine-${key}-babel`]?.engineTotal?.mutants;
    engineRows.push([label, e === 'babel' ? 'Babel (Node.js)' : 'Rust (oxc)', n(mutants), ms(p.analyze?.ms), ms(p.place?.ms), ms(r.wallMs), r.cpuMs ? ms(r.cpuMs) : '< 16 ms', mb(alloc), e === 'rust' ? n(r.engineTotal?.allocations) : '–', r.peakWorkingSetMb ? mb(r.peakWorkingSetMb) : 'ended before the first sample', mb(r.peakCommitMb)]);
  }
}
table(['Corpus', 'Engine', 'Mutants', 'Identify mutants', 'Place mutants', 'Wall time (process)', 'CPU time', 'Allocated', 'Allocations', 'Peak working set', 'Peak committed'], engineRows);

if (Object.keys(results.builds ?? {}).length) {
  out.push('### Build times', '');
  const labels = {
    'dotnet-solution-clean': '.NET solution, clean (`dotnet build -c Release`)',
    'dotnet-solution-noop': '.NET solution, nothing changed',
    'rust-engine-clean': 'Rust engine, clean (`cargo build --release`)',
    'rust-engine-noop': 'Rust engine, nothing changed',
    'js-bundle': 'Node engine bundle (`npm run build`, esbuild)',
    'standalone-app-publish': 'Standalone `mutate.exe` (`dotnet publish`, ReadyToRun, single file)',
  };
  table(['Build', 'Wall time', 'CPU time', 'Peak memory', 'Processes'],
    Object.entries(results.builds).map(([k, r]) => [labels[k] ?? k, ms(r.wallMs), ms(r.cpuMs), mb(r.peakWorkingSetMb), n(r.processes)]));
}

process.stdout.write(out.join('\n'));
