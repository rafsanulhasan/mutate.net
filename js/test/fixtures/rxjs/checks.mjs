// Runs streams.mjs on virtual time, so it needs no timers and gives the same answer on every JavaScript engine.
import { TestScheduler } from 'rxjs/testing';
import { streams } from './streams.mjs';

/** What every stream sends and logs, as one line of text per stream. */
export function outcomes() {
  const lines = {};
  for (const [name, stream] of Object.entries(streams)) {
    const seen = [];
    try {
      const scheduler = new TestScheduler(() => {});
      scheduler.run(({ cold }) => {
        const note = (text) => { seen.push(`${scheduler.now()} ${text}`); };
        stream(cold, note).subscribe({
          next: (x) => note(JSON.stringify(x)),
          error: (e) => note(`error ${e?.name ?? e}`),
          complete: () => note('end'),
        });
      });
    } catch (error) {
      seen.push(`threw ${error?.name ?? error}`);
    }

    lines[name] = seen.join(', ');
  }

  return lines;
}

/** The streams each mutant changes, with what they do instead. `runtime` is the object that switches mutants on. */
export function runMutants(runtime, ids) {
  runtime.active = 0;
  const original = outcomes();
  const changed = {};
  for (const id of ids) {
    runtime.active = id;
    changed[id] = Object.fromEntries(Object.entries(outcomes()).filter(([name, line]) => line !== original[name]));
  }

  runtime.active = 0;
  return { original, changed };
}
