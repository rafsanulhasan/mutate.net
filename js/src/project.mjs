// Finds the files to mutate in a JavaScript/TypeScript project and numbers their mutants. The numbering is
// deterministic (files sorted by path, then source order), so the CLI and every Vitest worker agree on ids.
import { execFileSync } from 'node:child_process';
import { readFileSync, globSync, statSync } from 'node:fs';
import path from 'node:path';
import { analyze, place } from './instrument.mjs';

export const DEFAULT_INCLUDE = ['**/*.{js,mjs,cjs,jsx,ts,mts,cts,tsx}'];
export const DEFAULT_EXCLUDE = [
  '**/node_modules/**', '**/dist/**', '**/build/**', '**/coverage/**', '**/.mutate/**',
  '**/*.{test,spec}.*', '**/__tests__/**', '**/test/**', '**/tests/**',
  '**/spec/**', '**/*[_-]{test,spec}.*', '**/*Spec.*', '**/step_definitions/**', '**/features/{support,steps}/**',
  '**/*.d.ts', '**/*.config.*', '**/*.conf.*', '**/.mocharc.*', '**/cucumber.{js,mjs,cjs}', '**/vitest.*', '**/vite.*',
];

function matchesAny(file, patterns) {
  return patterns.some((pattern) => path.matchesGlob(file, pattern));
}

/** Relative, forward-slash paths of the files to mutate under `root`. A pattern starting with ! excludes. */
export function findFiles(root, patterns = []) {
  const include = patterns.filter((p) => !p.startsWith('!'));
  const exclude = [...DEFAULT_EXCLUDE, ...patterns.filter((p) => p.startsWith('!')).map((p) => p.slice(1))];
  const found = new Set();
  for (const pattern of include.length ? include : DEFAULT_INCLUDE) {
    for (const file of globSync(pattern, { cwd: root, exclude: (f) => f === 'node_modules' })) {
      const rel = file.split(path.sep).join('/');
      // src/** matches the folder src too.
      if (!matchesAny(rel, exclude) && !found.has(rel) && statSync(path.join(root, file)).isFile()) found.add(rel);
    }
  }

  return [...found].sort();
}

/**
 * Analyzes every file and assigns ids. Returns { mutants, files } where `files` maps a relative path to its analysis
 * and first id, ready for `instrumentFile`.
 */
export function analyzeProject(root, files, { excludeMutators = [] } = {}) {
  const core = process.env.MUTATE_JS_CORE;
  if (core && core.toLowerCase() !== 'babel') {
    try {
      return analyzeWithCore(core, root, files, excludeMutators);
    } catch (error) {
      // Both engines find the same mutants, so a run can go on with Babel.
      process.stderr.write(`mutate-js: the Rust engine failed (${String(error.message).split('\n')[0]}); using the Babel engine.\n`);
    }
  }

  const enabled = (id) => !excludeMutators.some((p) => p === id || (p.endsWith('.*') && id.startsWith(p.slice(0, -1))) || p === '*');
  const mutants = [];
  const analyses = new Map();
  const errors = [];
  for (const file of files) {
    const absolute = path.resolve(root, file);
    let analysis;
    try {
      analysis = analyze(readFileSync(absolute, 'utf8'), file, { enabled });
    } catch (error) {
      errors.push(`${file}: ${error.message}`);
      continue;
    }

    const ids = new Map();
    for (const m of analysis.mutations) {
      const id = mutants.length + 1;
      ids.set(m, id);
      mutants.push({
        id,
        key: m.key,
        mutatorId: m.id,
        description: m.id,
        filePath: file,
        location: m.location,
        originalText: m.originalText,
        replacementText: m.replacementText,
        status: m.suppressed ? 'Ignored' : 'Pending',
        statusReason: m.suppressed ? 'Disabled by a mutate-disable-next-line comment.' : undefined,
        static: m.runsOnce || undefined,
      });
    }

    analyses.set(absolute, { analysis, ids });
  }

  return { mutants, analyses, errors };
}

/**
 * The same analysis from the Rust engine (rust/mutate-js-core), which also writes every file's instrumented code.
 * Used when MUTATE_JS_CORE names its binary (the .NET tool sets it to the one it ships); "babel" or unset is Babel.
 */
function analyzeWithCore(core, root, files, excludeMutators) {
  const args = ['instrument', '--root', root, '--emit-code', '--files-stdin', ...excludeMutators.flatMap((m) => ['--exclude-mutator', m])];
  const output = JSON.parse(execFileSync(core, args, { input: files.join('\n'), maxBuffer: 1 << 30 }).toString('utf8'));
  const analyses = new Map();
  for (const [file, code] of Object.entries(output.code)) analyses.set(path.resolve(root, file), { code });
  return { mutants: output.mutants, analyses, errors: output.errors };
}

/** Instrumented code for one analyzed file (by absolute path), or undefined when the file is not mutated. */
export function instrumentFile(project, absolutePath) {
  const entry = project.analyses.get(path.resolve(absolutePath));
  if (!entry) return undefined;
  if (entry.code === undefined) entry.code = place(entry.analysis, (m) => entry.ids.get(m));
  return entry.code;
}
