// The TypeScript checker: type-checks each mutant with the project's own TypeScript and marks the ones that do not
// compile as CompileError, so they are not tested and do not count in the score (StrykerJS's typescript-checker).
//
// One long-lived LanguageService holds the project's program. A check swaps the text of one file for a mutated copy
// of its original source (never the instrumented code), asks for that file's syntactic and semantic diagnostics and
// puts the original back. Only the mutated file's diagnostics are read: the checker does not look for errors a
// mutant causes in other files.
//
// Mutants are checked in batches: the non-overlapping mutants of a file are applied together and checked once. A
// clean batch passes every mutant in it. A batch with errors is split: the mutants the errors point at (whose
// mutated span holds an error, or the nearest span to it) are checked alone, and the rest are checked again as a
// batch; when the errors point at every mutant in the batch it is halved instead. A mutant is only ever rejected by a check of that mutant alone, so batching never rejects a
// mutant that compiles. (Two mutants that hide each other's errors in one batch would both pass; that is rare.)
import { existsSync, readFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import path from 'node:path';

/** The largest batch checked at once; bigger batches split more often when they hold errors. */
export const MAX_BATCH = 64;

const TS_FILE = /\.(c|m)?tsx?$/i;

/**
 * Loads the project's own TypeScript: the typescript package in a node_modules folder of `root` or one above it
 * (not a global install), or throws with what to do about it.
 */
export function loadTypeScript(root) {
  for (let dir = path.resolve(root); ; dir = path.dirname(dir)) {
    const candidate = path.join(dir, 'node_modules', 'typescript', 'package.json');
    if (existsSync(candidate)) return createRequire(candidate)('./');
    if (path.dirname(dir) === dir) break;
  }

  throw new Error(`The TypeScript checker uses the project's own TypeScript, but 'typescript' is not installed in ${root}. Run npm install --save-dev typescript there, or turn the checker off.`);
}

/** The text a mutant puts in place of its original text. A removed block stays a block, as the instrumented code keeps it. */
export function mutatedText(mutant) {
  if (mutant.replacementText === ';' && mutant.originalText.startsWith('{')) return '{}';
  return mutant.replacementText;
}

/**
 * Applies `mutants` (non-overlapping) to `source`. Returns the new text and each mutant's span in it, as
 * [start, end) pairs in the same order as `mutants`.
 */
export function applyMutants(source, mutants) {
  const order = mutants.map((m, i) => i).sort((a, b) => mutants[a].location.spanStart - mutants[b].location.spanStart);
  const spans = new Array(mutants.length);
  let text = '';
  let cursor = 0;
  for (const i of order) {
    const m = mutants[i];
    const start = m.location.spanStart;
    text += source.slice(cursor, start);
    const replacement = mutatedText(m);
    spans[i] = [text.length, text.length + replacement.length];
    text += replacement;
    cursor = start + m.location.spanLength;
  }

  return { text: text + source.slice(cursor), spans };
}

/** Splits a file's mutants into batches whose spans do not overlap, each at most `max` long, in source order. */
export function batches(mutants, max = MAX_BATCH) {
  const sorted = [...mutants].sort((a, b) => a.location.spanStart - b.location.spanStart || b.location.spanLength - a.location.spanLength);
  const result = [];
  for (const m of sorted) {
    const start = m.location.spanStart;
    const end = start + m.location.spanLength;
    let batch = result.find((b) => b.mutants.length < max && b.end <= start);
    if (!batch) result.push(batch = { mutants: [], end: 0 });
    batch.mutants.push(m);
    batch.end = Math.max(batch.end, end);
  }

  return result.map((b) => b.mutants);
}

/**
 * The mutants (by index into `spans`) an error most likely comes from: those whose span holds an error, else, for an
 * error outside every span (such as a missing return reported at the return type), the nearest span. Only a guess
 * for splitting a failing batch; every rejection is confirmed by a check of the mutant alone.
 */
export function suspects(errors, spans) {
  const result = spans.map(() => false);
  for (const e of errors) {
    let nearest = -1;
    let distance = Infinity;
    spans.forEach(([start, end], i) => {
      const d = e.start < start ? start - e.start : e.start > end ? e.start - end : 0;
      if (d === 0) result[i] = true;
      if (d < distance) [nearest, distance] = [i, d];
    });
    if (distance > 0 && nearest >= 0) result[nearest] = true;
  }

  return result;
}

/**
 * Creates a checker for the project in `root`, which needs a tsconfig.json there. `ts` is the TypeScript module
 * (default: the project's own); `maxBatch` 1 checks every mutant alone. Call `check(mutants)` with the run's mutants.
 */
export function createTypeScriptChecker(projectRoot, { ts = loadTypeScript(projectRoot), tsconfig = 'tsconfig.json', maxBatch = MAX_BATCH } = {}) {
  const root = path.resolve(projectRoot);
  const configPath = path.resolve(root, tsconfig);
  if (!existsSync(configPath)) {
    throw new Error(`The TypeScript checker needs a ${tsconfig} in ${root}.`);
  }

  const config = ts.readConfigFile(configPath, ts.sys.readFile);
  if (config.error) throw new Error(`${tsconfig}: ${ts.flattenDiagnosticMessageText(config.error.messageText, ' ')}`);
  const parsed = ts.parseJsonConfigFileContent(config.config, ts.sys, path.dirname(configPath), undefined, configPath);
  const options = { ...parsed.options, noEmit: true, incremental: false, composite: false, tsBuildInfoFile: undefined };
  const rootNames = new Set(parsed.fileNames.map((f) => path.resolve(f)));
  const versions = new Map();
  const overrides = new Map();
  const originals = new Map();

  const readOriginal = (file) => {
    if (!originals.has(file)) originals.set(file, ts.sys.readFile(file));
    return originals.get(file);
  };

  const host = {
    getScriptFileNames: () => [...rootNames],
    getScriptVersion: (file) => String(versions.get(path.resolve(file)) ?? 0),
    getScriptSnapshot: (file) => {
      const absolute = path.resolve(file);
      const text = overrides.get(absolute) ?? readOriginal(absolute);
      return text === undefined ? undefined : ts.ScriptSnapshot.fromString(text);
    },
    getCompilationSettings: () => options,
    getProjectReferences: () => parsed.projectReferences,
    getCurrentDirectory: () => root,
    getDefaultLibFileName: (o) => ts.getDefaultLibFilePath(o),
    fileExists: (file) => overrides.has(path.resolve(file)) || ts.sys.fileExists(file),
    readFile: (file, encoding) => overrides.get(path.resolve(file)) ?? ts.sys.readFile(file, encoding),
    readDirectory: ts.sys.readDirectory,
    directoryExists: ts.sys.directoryExists,
    getDirectories: ts.sys.getDirectories,
    realpath: ts.sys.realpath,
    useCaseSensitiveFileNames: () => ts.sys.useCaseSensitiveFileNames,
  };
  const service = ts.createLanguageService(host, ts.createDocumentRegistry());
  const stats = { checks: 0 };

  const errorsOf = (file) => {
    stats.checks++;
    return [...service.getSyntacticDiagnostics(file), ...service.getSemanticDiagnostics(file)]
      .filter((d) => d.category === ts.DiagnosticCategory.Error)
      .map((d) => ({ start: d.start ?? 0, code: d.code, message: ts.flattenDiagnosticMessageText(d.messageText, ' ') }));
  };

  const setText = (file, text) => {
    if (text === undefined) overrides.delete(file);
    else overrides.set(file, text);
    versions.set(file, (versions.get(file) ?? 0) + 1);
  };

  /** The errors of `file` with `mutants` applied that the original file does not have (by code and message). */
  const newErrors = (file, source, baseline, mutants) => {
    const { text, spans } = applyMutants(source, mutants);
    setText(file, text);
    let errors;
    try {
      errors = errorsOf(file);
    } finally {
      setText(file, undefined);
    }

    const left = new Map(baseline);
    const fresh = errors.filter((e) => {
      const key = `${e.code}:${e.message}`;
      const count = left.get(key) ?? 0;
      if (count > 0) {
        left.set(key, count - 1);
        return false;
      }

      return true;
    });
    return { errors: fresh, spans };
  };

  /** Checks one batch of a file's mutants, splitting it on errors; calls reject(mutant, error) for each that fails. */
  const checkBatch = (file, source, baseline, mutants, reject) => {
    const { errors, spans } = newErrors(file, source, baseline, mutants);
    if (errors.length === 0) return;
    if (mutants.length === 1) {
      reject(mutants[0], errors[0]);
      return;
    }

    const suspect = suspects(errors, spans);
    if (suspect.some(Boolean) && !suspect.every(Boolean)) {
      mutants.forEach((m, i) => suspect[i] && checkBatch(file, source, baseline, [m], reject));
      const rest = mutants.filter((m, i) => !suspect[i]);
      if (rest.length) checkBatch(file, source, baseline, rest, reject);
    } else {
      const half = Math.ceil(mutants.length / 2);
      checkBatch(file, source, baseline, mutants.slice(0, half), reject);
      checkBatch(file, source, baseline, mutants.slice(half), reject);
    }
  };

  /**
   * Type-checks every Pending mutant of a TypeScript file in `mutants` (as the engine numbers them, with filePath
   * relative to root) and marks those with errors CompileError, with the first error as the reason. Returns
   * { checked, rejected, skipped, checks, files, durationMs }.
   */
  const check = (mutants) => {
    const started = performance.now();
    const byFile = new Map();
    let skipped = 0;
    for (const m of mutants) {
      if (m.status !== 'Pending') continue;
      if (!TS_FILE.test(m.filePath)) {
        skipped++;
        continue;
      }

      const file = path.resolve(root, m.filePath);
      if (!byFile.has(file)) byFile.set(file, []);
      byFile.get(file).push(m);
    }

    let checked = 0;
    let rejected = 0;
    const checksBefore = stats.checks;
    for (const [file, list] of byFile) {
      // A mutated file the tsconfig leaves out is checked with the tsconfig's options all the same.
      rootNames.add(file);
      const source = readOriginal(file);
      if (source === undefined) {
        skipped += list.length;
        continue;
      }

      const baseline = new Map();
      for (const e of errorsOf(file)) baseline.set(`${e.code}:${e.message}`, (baseline.get(`${e.code}:${e.message}`) ?? 0) + 1);
      for (const batch of batches(list, maxBatch)) {
        checkBatch(file, source, baseline, batch, (mutant, error) => {
          mutant.status = 'CompileError';
          mutant.statusReason = `TS${error.code}: ${error.message}`;
          rejected++;
        });
      }

      checked += list.length;
    }

    return { checked, rejected, skipped, checks: stats.checks - checksBefore, files: byFile.size, durationMs: Math.round(performance.now() - started) };
  };

  return { check, ts, options };
}
