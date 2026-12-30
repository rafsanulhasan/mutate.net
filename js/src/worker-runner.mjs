// Runs Mocha, Jasmine, Cucumber and Karma in a warm worker process (test-worker.mjs) on an instrumented copy of the
// project. The worker loads the project's tests once and runs them again for every mutant. Code that runs on import
// ran before the mutant was switched on, so a run that needs it ("fresh") gets a new worker that loads everything
// with the mutant active, and that worker is thrown away afterwards. Karma loads its page again for every run.
import { fork } from 'node:child_process';
import { analyzeProject, findFiles } from './project.mjs';
import { createSandbox } from './sandbox.mjs';

const OUTPUT_TAIL = 4000;
/** How long a process that has ended may still have output on its way. */
const LAST_WORDS_MS = 500;

class WorkerExit extends Error {}

/** One worker process: sends requests over IPC and keeps the end of what it prints, for error messages. */
class Worker {
  constructor(script, cwd, execArgv, env) {
    this.output = '';
    this.pending = null;
    this.child = fork(script, [], { cwd, execArgv, env, stdio: ['ignore', 'pipe', 'pipe', 'ipc'] });
    const keep = (chunk) => {
      this.output = (this.output + chunk).slice(-OUTPUT_TAIL);
    };
    this.child.stdout.setEncoding('utf8').on('data', keep);
    this.child.stderr.setEncoding('utf8').on('data', keep);
    this.child.on('message', (message) => this.settle(message));
    this.child.on('error', (error) => this.fail(error));
    const ended = (code, signal) => {
      clearTimeout(this.lastWords);
      this.closed = true;
      if (!this.failure) this.fail(new WorkerExit(`The test process ended with ${signal ? `signal ${signal}` : `exit code ${code}`}. ${this.output.trim()}`.trim()));
    };
    this.child.on('close', ended);
    // "close" also waits for whatever the process started and gave its output to (a browser, a server), which may live on.
    this.child.on('exit', (code, signal) => {
      if (!this.closed) this.lastWords = setTimeout(ended, LAST_WORDS_MS, code, signal);
    });
  }

  settle(message) {
    const pending = this.pending;
    this.pending = null;
    if (!pending) return;
    if (message.error) pending.reject(new Error(`${message.error}\n${this.output.trim()}`.trim()));
    else pending.resolve(message);
  }

  fail(error) {
    this.failure = error;
    const pending = this.pending;
    this.pending = null;
    pending?.reject(error);
  }

  request(message) {
    if (this.failure) return Promise.reject(this.failure);
    return new Promise((resolve, reject) => {
      this.pending = { resolve, reject };
      this.child.send(message, (error) => {
        if (error) this.fail(error);
      });
    });
  }

  /** Ends the process. With `gently` it may close what it started (a browser) first. */
  kill(gently) {
    this.child.removeAllListeners('close').removeAllListeners('exit');
    clearTimeout(this.lastWords);
    if (this.closed) return;
    if (gently && this.child.connected) this.child.disconnect();
    else this.child.kill('SIGKILL');
  }
}

export async function startWorkerRunner({ runner, root, mutate = [], excludeMutators = [], workerFile, config, nodeArgs = [], reloads = false, project = analyzeProject(root, findFiles(root, mutate), { excludeMutators }) }) {
  const sandbox = createSandbox(root, project);
  let worker = null;
  let execArgv = nodeArgs;
  const env = { ...process.env, NODE_ENV: process.env.NODE_ENV ?? 'test' };
  process.on('exit', () => {
    worker?.kill(reloads);
    sandbox.remove();
  });

  /** A worker with the project's tests loaded, with `mutant` active while they load. */
  async function load(mutant = 0, hitLimit = 0, watch = {}) {
    for (;;) {
      worker = new Worker(workerFile, sandbox.directory, execArgv, env);
      const answer = await worker.request({ cmd: 'load', runner, config, mutant, hitLimit, watch });
      if (!answer.nodeArgs) return answer;
      // The framework's own configuration asks for Node.js options (Mocha's "import" or "node-option").
      worker.kill();
      execArgv = [...nodeArgs, ...answer.nodeArgs];
      env.MUTATE_NODE_ARGS_APPLIED = '1';
    }
  }

  function discard() {
    worker?.kill(reloads);
    worker = null;
  }

  async function ready() {
    if (worker && !worker.failure) return;
    discard();
    try {
      await load();
    } catch (error) {
      discard();
      throw error;
    }
  }

  async function coverage() {
    await ready();
    const result = await worker.request({ cmd: 'coverage' });
    return {
      ...result,
      tests: result.tests.map((test) => ({
        ...test,
        file: test.file ? sandbox.original(test.file) : null,
        // A scenario's or a browser test's file does not say which code it runs.
        ...(runner === 'cucumber' || !test.file ? { fingerprint: sandbox.fingerprint() } : {}),
      })),
      mutants: project.mutants.length,
    };
  }

  async function run({ mutant, tests, hitLimit = 0, fresh = false, watch = {} }) {
    const ids = tests.map((test) => (typeof test === 'string' ? test : test.id));
    const restart = fresh && !reloads;
    if (restart) discard();
    else await ready();
    try {
      if (restart) {
        const loaded = await load(mutant, hitLimit, watch);
        if (loaded.loadError) return { killedBy: loaded.hitLimit ? null : loaded.loadError, ran: 1, hitLimit: loaded.hitLimit, ...(loaded.loopStopped && { loopStopped: true }) };
      }

      return await worker.request({ cmd: 'run', mutant, tests: ids, hitLimit, watch });
    } catch (error) {
      // The tests end normally without the mutant, so a mutant that ends the process is found by them.
      if (error instanceof WorkerExit) return { killedBy: error.message.slice(0, 500), ran: 1, hitLimit: false };
      throw error;
    } finally {
      if (restart || worker?.failure) discard();
    }
  }

  try {
    await ready();
  } catch (error) {
    sandbox.remove();
    throw error;
  }

  return {
    name: runner,
    project,
    async handle(request) {
      switch (request.cmd) {
        case 'coverage':
          return coverage();
        case 'run':
          return run(request);
        case 'exit':
          discard();
          return { closed: true };
        default:
          throw new Error(`Unknown command ${request.cmd}`);
      }
    },
  };
}
