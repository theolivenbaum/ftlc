#!/usr/bin/env python3
"""Compares two compilers' diagnostics over C files: accepted or not, and the lines of errors and warnings.

usage: compare-diagnostics.py PORT ORIGINAL DIR_OR_FILE... [--grep REGEX] [--limit N] [--show KIND] [--jobs N]

KIND: reject (only the port rejects), accept (only the port accepts), missing (a warning the port lacks), extra (one it
adds). Options come from the files' dg-options. Made for GCC's gcc.dg, which is not part of this repository."""
import argparse, collections, concurrent.futures, json, os, re, subprocess, sys

def options(text):
    m = re.search(r'dg-options\s+(?:"([^"]*)"|\{([^}]*)\})', text)
    words = (m.group(1) or m.group(2) or '').split() if m else []
    keep = [w for w in words if re.match(r'-(W|std|D|U|ansi|w$|f(no-)?(wrapv|strict|gnu89|unsigned-char|signed-char|common))', w) and not w.startswith('-Wp')]
    return keep

def run(cc, args, path):
    try:
        p = subprocess.run([cc, '-fsyntax-only', '-ferror-limit=0', '--diagnostics-format=json', *args, path], capture_output=True, timeout=20)
    except subprocess.TimeoutExpired:
        return 124, []
    out = []
    for l in p.stderr.decode(errors='replace').splitlines():
        if l.startswith('{'):
            d = json.loads(l)
            out.append((d['severity'], d['line'], d['col'], d.get('flag', ''), d['message'], d['file'] or ''))
    return p.returncode, out

def main():
    a = argparse.ArgumentParser()
    a.add_argument('port'); a.add_argument('original'); a.add_argument('paths', nargs='+')
    a.add_argument('--grep', default='dg-(warning|error)'); a.add_argument('--limit', type=int, default=0)
    a.add_argument('--show', default=''); a.add_argument('--jobs', type=int, default=2); a.add_argument('--flag', default='')
    o = a.parse_args()
    files = []
    for p in o.paths:
        if os.path.isdir(p): files += [os.path.join(p, f) for f in sorted(os.listdir(p)) if f.endswith('.c')]
        else: files.append(p)
    todo = []
    for f in files:
        text = open(f, errors='replace').read()
        if re.search(o.grep, text): todo.append((f, options(text)))
    if o.limit: todo = todo[:o.limit]
    n = collections.Counter(); flags = collections.defaultdict(collections.Counter)
    def one(t): return t, run(o.port, t[1], t[0]), run(o.original, t[1], t[0])
    with concurrent.futures.ThreadPoolExecutor(o.jobs) as ex:
        for (f, args), (pc, pd), (oc, od) in ex.map(one, todo):
            name = os.path.basename(f)
            n['files'] += 1
            if oc == 2: n['original: bad option'] += 1; continue
            if pc not in (0, 1): n['port: crash or bad option'] += 1; print('crash', pc, name, *args); continue
            n['verdict ' + ('same' if pc == oc else 'port rejects' if pc else 'port accepts')] += 1
            if pc != oc and o.show == ('reject' if pc else 'accept'):
                m = [d for d in (pd if pc else od) if d[0] == 'error'][:1]
                print(name, *args, m[0][1:3] + m[0][4:5] if m else '')
            if pc and oc:
                x, y = ({d[1] for d in l if d[0] == 'error'} for l in (pd, od))
                n['error lines both'] += len(x & y); n['error lines only port'] += len(x - y); n['error lines only original'] += len(y - x)
                n['first error same line'] += bool(x and y and min(x) == min(y)); n['both reject'] += 1
                if o.show == 'errors' and x != y:
                    for d in pd:
                        if d[0] == 'error' and d[1] in x - y: print('+', name, d[1:3], d[4])
                    for d in od:
                        if d[0] == 'error' and d[1] in y - x: print('-', name, d[1:3], d[4])
            if pc == oc:
                x, y = ({(d[1], d[3]): d for d in l if d[0] == 'warning'} for l in (pd, od))
                for k in x.keys() | y.keys():
                    kind = 'both' if k in x and k in y else 'extra' if k in x else 'missing'
                    flags[k[1]][kind] += 1; n['warnings ' + kind] += 1
                    if kind == o.show and o.flag in k[1]: print(name, *args, (x.get(k) or y.get(k))[1:5])
                    if kind == 'both' and x[k][2] != y[k][2]:
                        n['warnings on another column'] += 1
                        if o.show == 'column' and o.flag in k[1]: print(name, x[k][1:5], y[k][2])
    for k in sorted(n): print(f'{n[k]:6} {k}')
    for k in sorted(flags, key=lambda k: -flags[k]['missing']): print(f"{k or '(no flag)':36} both {flags[k]['both']:5} missing {flags[k]['missing']:5} extra {flags[k]['extra']:5}")

main()
