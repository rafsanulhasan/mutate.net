#!/usr/bin/env node
// Starts the mutate program of this platform's package, with this Node.js as the one that runs the tests.
'use strict';

const { spawn } = require('node:child_process');
const path = require('node:path');

const packages = {
  'win32-x64': '@mutate-net/win-x64',
  'win32-arm64': '@mutate-net/win-x64', // Windows on Arm runs x64 programs
  'linux-x64': '@mutate-net/linux-x64',
  'linux-arm64': '@mutate-net/linux-arm64',
  'darwin-x64': '@mutate-net/darwin-x64',
  'darwin-arm64': '@mutate-net/darwin-arm64',
};

const platform = `${process.platform}-${process.arch}`;
const name = packages[platform];
if (!name) {
  console.error(`mutate-net has no program for ${platform}. It runs on Windows, Linux (glibc) and macOS, on x64 and arm64.`);
  process.exit(1);
}

let folder;
try {
  folder = path.dirname(require.resolve(`${name}/package.json`));
} catch {
  console.error(`mutate-net needs the package ${name}, which is not installed. Install again without --omit=optional (or --no-optional); Alpine and other musl systems are not supported.`);
  process.exit(1);
}

const program = path.join(folder, 'app', process.platform === 'win32' ? 'mutate.exe' : 'mutate');
const child = spawn(program, process.argv.slice(2), {
  stdio: 'inherit',
  env: { ...process.env, MUTATE_NODE: process.env.MUTATE_NODE || process.execPath },
});

// Ctrl+C reaches the program itself, which stops the run and cleans up: wait for it.
process.on('SIGINT', () => {});
for (const signal of ['SIGTERM', 'SIGHUP']) {
  process.on(signal, () => child.kill(signal));
}

child.on('error', (error) => {
  console.error(`Could not start ${program}: ${error.message}`);
  process.exit(1);
});
child.on('exit', (code, signal) => {
  if (signal) {
    process.removeAllListeners(signal);
    process.kill(process.pid, signal);
  } else {
    process.exit(code);
  }
});
