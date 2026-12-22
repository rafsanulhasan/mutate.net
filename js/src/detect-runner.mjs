// Which test runner a project uses, from its package.json.
import { existsSync, readFileSync } from 'node:fs';
import path from 'node:path';

/** Runner -> the package that shows a project uses it, in the order they are looked for. */
const PACKAGES = [
  ['vitest', ['vitest']],
  ['jest', ['jest']],
  // Before Mocha and Jasmine, which a Karma project also has for its browser tests.
  ['karma', ['karma']],
  ['mocha', ['mocha']],
  ['jasmine', ['jasmine']],
  // After the unit test frameworks: next to one, Cucumber usually drives the slower end-to-end tests.
  ['cucumber', ['@cucumber/cucumber']],
  ['tap', ['tap', 'tape']],
];

export const RUNNERS = [...PACKAGES.map(([name]) => name), 'command'];

/**
 * The runner whose package the project depends on (or has installed); else tap for a "node --test" script, and the
 * command runner for any other test script.
 */
export function detectRunner(root) {
  let pkg = {};
  try {
    pkg = JSON.parse(readFileSync(path.join(root, 'package.json'), 'utf8'));
  } catch {
    // No package.json: look at node_modules below.
  }

  const deps = { ...pkg.dependencies, ...pkg.devDependencies };
  const byDependency = PACKAGES.find(([, names]) => names.some((name) => name in deps));
  if (byDependency) return byDependency[0];
  const script = pkg.scripts?.test ?? '';
  if (/\bnode\b.*\s--test\b/.test(script)) return 'tap';
  const installed = PACKAGES.find(([, names]) => names.some((name) => existsSync(path.join(root, 'node_modules', name))));
  if (installed) return installed[0];
  if (script && !script.includes('no test specified')) return 'command';
  throw new Error(`No test runner found: package.json names none of ${PACKAGES.flatMap(([, names]) => names).join(', ')} and has no test script. Add one, or pass --test-runner.`);
}
