// An instrumented copy of the project, for the test runners that load source files themselves (Mocha, Jasmine,
// Cucumber, Tap, Karma, a command) and so have no place to serve instrumented code from. The copy lies in
// <root>/.mutate/sandbox/<pid>, so packages still resolve from the folders above it; node_modules is linked, not
// copied. Each mutate-js process has its own copy, so tests that write files do not meet.
import { createHash } from 'node:crypto';
import { constants, copyFileSync, existsSync, mkdirSync, readFileSync, readdirSync, rmSync, rmdirSync, statSync, symlinkSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { instrumentFile } from './project.mjs';

/** Folders that are never copied: version control, caches and reports. */
const SKIPPED = new Set(['.git', '.hg', '.svn', '.mutate', '.stryker-tmp', '.angular', '.cache', '.nx', '.turbo', '.nyc_output', 'coverage']);
const TYPESCRIPT = /\.[cm]?tsx?$/i;
const DECLARATION = /\.d\.[cm]?ts$/i;
const TSCONFIG = /^[jt]sconfig.*\.json$/i;
/** Files whose content can change what a test does; the fingerprint covers those that are not mutated. */
const FINGERPRINTED = /\.([cm]?[jt]sx?|json|feature|html|css|ya?ml|vue|svelte)$/i;

export function createSandbox(root, project, { directory = path.join(root, '.mutate', 'sandbox', String(process.pid)) } = {}) {
  rmSync(directory, { recursive: true, force: true });
  removeAbandoned(path.dirname(directory));
  mkdirSync(directory, { recursive: true });
  const unmutated = [];

  const copy = (from, to, relative) => {
    for (const entry of readdirSync(from, { withFileTypes: true })) {
      const source = path.join(from, entry.name);
      const target = path.join(to, entry.name);
      const name = relative ? `${relative}/${entry.name}` : entry.name;
      let kind = entry;
      if (entry.isSymbolicLink()) {
        try {
          kind = statSync(source);
        } catch {
          continue; // A dangling link.
        }
      }

      if (kind.isDirectory()) {
        if (entry.name === 'node_modules' || entry.isSymbolicLink()) {
          // A junction needs no special rights on Windows; other systems ignore the type.
          symlinkSync(path.resolve(source), target, 'junction');
        } else if (!SKIPPED.has(entry.name)) {
          mkdirSync(target);
          copy(source, target, name);
        }
      } else if (kind.isFile()) {
        const code = instrumentFile(project, source);
        if (code === undefined && FINGERPRINTED.test(entry.name)) unmutated.push(name);
        if (TYPESCRIPT.test(entry.name) && !DECLARATION.test(entry.name)) {
          // Instrumented code need not type-check, nor what uses it, so ts-node and tsc must not look.
          writeFileSync(target, `// @ts-nocheck\n${code ?? readFileSync(source, 'utf8')}`);
        } else if (code !== undefined) {
          writeFileSync(target, code);
        } else if (TSCONFIG.test(entry.name)) {
          writeFileSync(target, anchorOutsidePaths(readFileSync(source, 'utf8'), root, from));
        } else {
          copyFileSync(source, target, constants.COPYFILE_FICLONE);
        }
      }
    }
  };
  copy(root, directory, '');

  let fingerprint;
  return {
    directory,
    /** The project's own path of a file in the copy; other paths come back unchanged. */
    original(file) {
      const relative = path.relative(directory, file);
      return relative.startsWith('..') || path.isAbsolute(relative) ? file : path.join(root, relative);
    },
    /**
     * A hash of every file that is not mutated: for a test whose own file says little about what it runs (a
     * scenario's step definitions, a browser bundle, a command).
     */
    fingerprint() {
      if (fingerprint === undefined) {
        const hash = createHash('sha256');
        for (const name of unmutated.sort()) {
          hash.update(`${name}\0`);
          hash.update(existsSync(path.join(root, name)) ? readFileSync(path.join(root, name)) : '');
        }

        fingerprint = hash.digest('hex').slice(0, 32);
      }

      return fingerprint;
    },
    remove() {
      // rmSync removes links without following them. A file still held open on Windows is left for the .NET side.
      try {
        rmSync(directory, { recursive: true, force: true, maxRetries: 3 });
        rmdirSync(path.dirname(directory));
        rmdirSync(path.join(root, '.mutate'));
      } catch {
        // Another process still has its copy next to this one, a file is in use, or .mutate holds reports.
      }
    },
  };
}

/** Removes the copies of processes that are gone without having cleaned up. */
function removeAbandoned(parent) {
  if (!existsSync(parent)) return;
  for (const name of readdirSync(parent)) {
    if (!/^\d+$/.test(name)) continue;
    try {
      process.kill(Number(name), 0);
    } catch (error) {
      if (error.code !== 'ESRCH') continue;
      try {
        rmSync(path.join(parent, name), { recursive: true, force: true, maxRetries: 3 });
      } catch {
        // Windows: something that its tests started still works in there. A later run removes it.
      }
    }
  }
}

/** Relative paths in a tsconfig that leave the project would point into .mutate from the copy: makes them absolute. */
export function anchorOutsidePaths(text, root, directory) {
  return text.replace(/"(\.\.\/[^"*]*)((?:\*[^"]*)?)"/g, (whole, relative, rest) => {
    const target = path.resolve(directory, relative);
    const inside = path.relative(root, target);
    if (!inside.startsWith('..') && !path.isAbsolute(inside)) return whole;
    const slash = relative.endsWith('/') ? '/' : '';
    return JSON.stringify(target.split(path.sep).join('/') + slash + rest);
  });
}
