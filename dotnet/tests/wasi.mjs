// Runs a WASI program: node wasi.mjs PROGRAM.wasm
import { WASI } from 'node:wasi';
import fs from 'node:fs';
import os from 'node:os';
const wasi = new WASI({ version: 'preview1', args: ['p'], env: {}, preopens: { '/': process.cwd(), '/tmp': os.tmpdir() }, returnOnExit: true });
const program = await WebAssembly.compile(fs.readFileSync(process.argv[2]));
const instance = await WebAssembly.instantiate(program, wasi.getImportObject());
try { process.exitCode = wasi.start(instance); } catch (e) { console.error('trap: ' + e.message); process.exitCode = 134; }
