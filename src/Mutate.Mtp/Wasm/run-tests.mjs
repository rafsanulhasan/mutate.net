// Runs a .NET test application compiled to WebAssembly once, under Node.js, for mutate.net.
// Usage: node run-tests.mjs <request.json> <outcome.json>. The request names the application's dotnet.js, the assemblies
// to load in place of the published ones, the environment and the arguments.
import { readFileSync, writeFileSync } from 'node:fs';
import { pathToFileURL } from 'node:url';
import { setFlagsFromString } from 'node:v8';

// The .NET 11 runtime needs WebAssembly exception handling with exnref, which some versions of Node.js 24 have but
// leave off.
if (process.version.startsWith('v24.')) {
    setFlagsFromString('--experimental-wasm-exnref');
}

const pagePrefix = '##mutate-page ';
const request = JSON.parse(readFileSync(process.argv[2], 'utf8'));
const pages = [];
const running = [];
const failed = [];
const lines = [];

for (const name of ['log', 'info', 'warn', 'error', 'debug']) {
    console[name] = (...parts) => {
        for (const line of parts.join(' ').split('\n')) {
            let match;
            if (line.startsWith(pagePrefix)) {
                const [address, slots] = line.slice(pagePrefix.length).split(' ').map(Number);
                pages.push({ address, slots });
            } else if ((match = /^\s*running (.+?)\s*$/.exec(line))) {
                running.push(match[1]);
            } else {
                if ((match = /^\s*failed (.+?)(?: \([^()]*\))?\s*$/.exec(line))) {
                    failed.push(match[1]);
                }

                lines.push(line);
            }
        }
    };
}

let runtime;
let exitCode = null;
let crash = null;
const start = performance.now();
let started = start;

function finish() {
    const outcome = { exitCode, crash, running, failed, output: lines.slice(-200).join('\n'), startMs: started - start, runMs: performance.now() - started, hits: {}, stopped: 0 };
    try {
        for (const { address, slots } of pages) {
            const page = runtime.localHeapViewI32();
            const first = address / 4;
            outcome.stopped ||= page[first + 6];
            for (let id = 1; id < slots; id++) {
                if (page[first + 8 + id] !== 0) {
                    outcome.hits[id] = page[first + 8 + id];
                }
            }
        }
    } catch (error) {
        outcome.crash ??= String(error);
    }

    writeFileSync(process.argv[3], JSON.stringify(outcome));
    process.exit(0);
}

// The runtime ends the process itself when the program calls Environment.Exit or aborts.
const exit = process.exit.bind(process);
process.exit = code => {
    process.exit = exit;
    exitCode ??= code ?? 0;
    finish();
};

function describe(error) {
    const text = String(error?.stack ?? error);
    return text.includes('WASM exception handling')
        ? `Node.js ${process.version} can't run this .NET version's WebAssembly runtime: install a newer one, or name one with MUTATE_NODE.\n${text}`
        : text;
}

// What the runtime throws from a callback of its own ends the run too.
process.on('uncaughtException', error => {
    process.exit = exit;
    crash ??= describe(error);
    finish();
});

try {
    const { dotnet } = await import(pathToFileURL(request.dotnet).href);
    let builder = dotnet
        .withApplicationArguments(...request.arguments)
        .withEnvironmentVariables(request.environment)
        .withResourceLoader((type, name, uri) => {
            const replaced = request.assemblies[name];
            return replaced ? pathToFileURL(replaced).href : uri;
        });
    runtime = await builder.create();
    started = performance.now();
    exitCode = await runtime.runMain();
} catch (error) {
    crash = describe(error);
}

process.exit = exit;
finish();
