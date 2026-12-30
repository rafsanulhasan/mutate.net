// Drives a warm test runner over stdin/stdout, one JSON request per line. Answers are lines that start with
// "@@mutate ", so anything else the test framework or the tests print to stdout is ignored by the caller.
//
//   (on start)                                                  -> {"id":0,"ready":true,"runner":"vitest","mutants":28,"errors":[]}
//   {"id":1,"cmd":"coverage"}                                   -> {"id":1,"tests":[...],"staticHits":[...],"errors":[...]}
//   {"id":2,"cmd":"run","mutant":7,"hitLimit":1000,"tests":[{"id":"...","file":"..."}]}
//                                                               -> {"id":2,"killedBy":"<test id>"|null,"ran":3,"hitLimit":false}
//   {"id":3,"cmd":"limits","loopLimits":[0,10000,...]}          -> {"id":3}
//   {"id":4,"cmd":"exit"}
//
// A test in the coverage answer is { id, name, file, line, state, duration, hits, hitCounts } (hitCounts: how often
// each of hits was reached); staticHitCounts goes with staticHits. "hitLimit": true in a run answer means the mutant
// went past its hit limit (an endless loop) and threw, or another place in the code its loop limit ("loopStopped": true); with "busy": true the tests have not ended, and the caller must
// kill this process and its children. "limits" says once per process how often each mutant's place may be passed, by id; a
// run with "watch":{"after":500} then counts them from 500 ms on. "watch":{"patience":1000} is for a second look (runtime.mjs). A runner is
// { name, project, handle(request) } where handle answers "coverage", "run" and "exit".
import { createInterface } from 'node:readline';

const MARK = '@@mutate ';

export function send(message) {
  process.stdout.write(MARK + JSON.stringify(message) + '\n');
}

export async function serve(start) {
  let runner;
  try {
    runner = await start();
    send({ id: 0, ready: true, runner: runner.name, mutants: runner.project.mutants.length, errors: runner.project.errors });
  } catch (error) {
    send({ id: 0, error: String(error?.stack ?? error) });
    process.exit(1);
  }

  let loopLimits;
  const lines = createInterface({ input: process.stdin });
  for await (const line of lines) {
    if (!line.trim()) continue;
    let request;
    let result;
    try {
      request = JSON.parse(line);
      if (request.cmd === 'limits') {
        ({ loopLimits } = request);
        result = {};
      } else {
        if (request.watch) request.watch.loopLimits = loopLimits;
        result = await runner.handle(request);
      }

      send({ id: request.id, ...result });
      if (request.cmd === 'exit') break;
    } catch (error) {
      send({ id: request?.id ?? -1, error: String(error?.stack ?? error) });
    }
  }

  process.exit(0);
}
