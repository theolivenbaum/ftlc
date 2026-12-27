import { WASI } from 'node:wasi'; import fs from 'node:fs';
const wasi = new WASI({ version: 'preview1', args: ['x'], env: {} });
let inst; const mem = () => new Uint8Array(inst.exports.memory.buffer);
const imports = { ...wasi.getImportObject(), host: { add: (a, b) => a + b | 0 }, env: { log_it: (p, n) => console.log('log', Buffer.from(mem().slice(Number(p), Number(p) + n)).toString()) } };
inst = (await WebAssembly.instantiate(fs.readFileSync(process.argv[2]), imports)).instance;
console.log(Object.keys(inst.exports).join(' '));
if (inst.exports._start) wasi.start(inst); else { wasi.initialize(inst); const e = inst.exports; console.log(e.twice(21), e.total(1, 2, 3), e.plain ? e.plain(1) : '-', e.useit()); }
