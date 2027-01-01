#!/usr/bin/env python3
"""Builds open source programs with FTLC and other compilers, compares what they print, and measures them.

No source is kept here: sources.tsv says where each archive comes from and what its SHA-256 is, recipes/NAME.sh how the
project is built, checked and measured. See README.md.
"""
import argparse, hashlib, json, os, platform, re, shutil, signal, subprocess, sys, tarfile, threading, time, urllib.request, zipfile

HERE = os.path.dirname(os.path.abspath(__file__))
AGENT = {"User-Agent": "ftlc-projects/1"}


def sources():
    table = {}
    with open(os.path.join(HERE, "sources.tsv")) as f:
        for line in f:
            if line.strip() and line[0] != "#":
                name, version, url, sha, file = line.rstrip("\n").split("\t")
                table[name] = dict(name=name, version=version, url=url, sha=sha, file=file)
    return table


def recipe(name):
    text = open(os.path.join(HERE, "recipes", name + ".sh")).read()
    need = re.search(r"^# needs: (.*)$", text, re.M)
    lang = re.search(r"^# language: (.*)$", text, re.M)
    return dict(name=name, needs=need.group(1).split() if need else [name], lang=lang.group(1).strip() if lang else "c",
                what=text.split("\n", 1)[0].lstrip("# "))


def digest(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        while part := f.read(1 << 20): h.update(part)
    return h.hexdigest()


def fetch(s, work):
    """Downloads an archive unless it is there, checks it, and unpacks it into an empty directory of its own."""
    os.makedirs(work + "/archives", exist_ok=True)
    path, to = f"{work}/archives/{s['name']}--{s['file']}", f"{work}/src/{s['name']}"
    if not (os.path.exists(path) and digest(path) == s["sha"]):
        print("download", s["name"], s["url"], flush=True)
        for attempt in range(4):
            try:
                with urllib.request.urlopen(urllib.request.Request(s["url"], headers=AGENT), timeout=300) as r, open(path + ".part", "wb") as f:
                    shutil.copyfileobj(r, f)
                break
            except OSError as e:
                if attempt == 3: raise SystemExit(f"{s['name']}: {s['url']}: {e}")
                time.sleep(2 << attempt)
        got = digest(path + ".part")
        if got != s["sha"]: raise SystemExit(f"{s['name']}: the archive has SHA-256 {got}, not {s['sha']}")
        os.replace(path + ".part", path)
    mark = to + "/.unpacked"
    if os.path.exists(mark) and open(mark).read() == s["sha"]: return
    shutil.rmtree(to, ignore_errors=True)
    os.makedirs(to)
    if path.endswith(".zip"):
        with zipfile.ZipFile(path) as z: z.extractall(to)
    else:
        with tarfile.open(path) as t: t.extractall(to, filter="data")
    top = [n for n in os.listdir(to)]
    if len(top) == 1 and os.path.isdir(f"{to}/{top[0]}"):
        os.rename(f"{to}/{top[0]}", to + ".one"); shutil.rmtree(to); os.rename(to + ".one", to)
    open(mark, "w").write(s["sha"])


def execute(cmd, cwd, env, limit, out=None, err=None):
    """Runs a command in a process group of its own; returns status, wall time, processor time, peak memory in MB."""
    with open(out or os.devnull, "wb") as o, open(err or os.devnull, "wb") as e:
        t = time.perf_counter()
        p = subprocess.Popen(cmd, cwd=cwd, env=env, stdin=subprocess.DEVNULL, stdout=o, stderr=e, start_new_session=True)
        def late(*_): os.killpg(p.pid, signal.SIGKILL)
        timer = threading.Timer(limit, late); timer.start()
        try: _, status, use = os.wait4(p.pid, 0)
        finally: timer.cancel()
        wall = time.perf_counter() - t
        p.returncode = os.waitstatus_to_exitcode(status)
    return p.returncode, wall, use.ru_utime + use.ru_stime, use.ru_maxrss // 1024


def shell(r, step, a, comp, level, cwd, log, out=None, limit=None):
    cc, cxx = comp["cc"], comp["cxx"]
    env = dict(os.environ, SRC=a.work + "/src", DATA=a.work + "/data", LC_ALL="C", TZ="UTC", JOBS=str(a.jobs), CC=cc, CXX=cxx, OPT=f"-O{level}", COMPILER=comp["name"])
    script = f'set -eo pipefail; . "{HERE}/common.sh"; . "{HERE}/recipes/{r["name"]}.sh"; {step}'
    return execute(["bash", "-c", script], cwd, env, limit or a.timeout, out, log)


def tail(path, n=3):
    try: lines = [l for l in open(path, errors="replace").read().split("\n") if l.strip()]
    except OSError: return ""
    bad = [l for l in lines if re.search(r"error|fail|FAIL|assert|undefined", l)]
    return " | ".join((bad[:n] or lines[-n:]))[:400]


def one(r, a, comp, level, results):
    """Builds and checks a project with one compiler."""
    key = f"{comp['name']}-O{level}"
    d = f"{a.work}/build/{r['name']}/{key}"
    if not a.keep or not os.path.exists(d + "/.built"):
        shutil.rmtree(d, ignore_errors=True); os.makedirs(d)
        status, wall, cpu, mem = shell(r, "build", a, comp, level, d, d + ".build.log")
        results[key] = dict(build="ok" if status == 0 else "failed", build_wall=round(wall, 2), build_cpu=round(cpu, 2), build_mb=mem)
        if status != 0:
            results[key]["why"] = tail(d + ".build.log"); return
        open(d + "/.built", "w").write(json.dumps(results[key]))
    else: results[key] = json.load(open(d + "/.built"))
    size = f"{d}/main"
    if os.path.exists(size): results[key]["size"] = os.path.getsize(size)
    status, wall, _, _ = shell(r, "check", a, comp, level, d, d + ".check.log", d + ".check.out")
    results[key].update(check="ok" if status == 0 else f"exit {status}", check_wall=round(wall, 2), output=digest(d + ".check.out")[:16])
    if status != 0: results[key]["why"] = tail(d + ".check.log") or tail(d + ".check.out")


def bench(r, a, comps, results):
    """The commands that the recipe names, in turn with each compiler, so that noise meets all of them alike."""
    d0 = f"{a.work}/build/{r['name']}"
    keys = [(c, l) for c in comps for l in a.levels if results.get(f"{c['name']}-O{l}", {}).get("check") == "ok"]
    if not keys: return
    c, l = keys[0]
    if shell(r, "declare -F bench >/dev/null && bench || true", a, c, l, f"{d0}/{c['name']}-O{l}", d0 + "/bench.log", d0 + "/bench.list")[0]: return
    for line in open(d0 + "/bench.list"):
        name, _, cmd = line.rstrip("\n").partition("\t")
        times = {}
        for turn in range(a.runs + 1):
            for c, l in keys:
                key = f"{c['name']}-O{l}"
                status, wall, cpu, _ = shell(r, cmd, a, c, l, f"{d0}/{key}", f"{d0}/{key}.bench.log")
                if status: times[key] = None
                elif turn and times.get(key, []) is not None: times.setdefault(key, []).append(cpu)     # (The first warms the caches.)
        for key, t in times.items(): results[key].setdefault("bench", {})[name] = round(min(t), 4) if t else None


def verdict(results, trusted):
    """The output all trusted compilers agree on, and who differs from it."""
    said = {results[k]["output"] for k in results if k.split("-O")[0] in trusted and results[k].get("check") == "ok"}
    for k, v in results.items():
        if "output" in v: v["same"] = v["output"] in said if said else None
    return "agree" if len(said) == 1 else "none" if not said else "differ"


def report(a, all_results, comps):
    def mean(x):
        p = 1.0
        for v in x: p *= v ** (1 / len(x))
        return p
    base = f"{a.base}-O2"
    keys = [f"{c['name']}-O{l}" for c in comps for l in a.levels]
    o = ["# Open source programs compiled by FTLC", "", f"{time.strftime('%Y-%m-%d')}, {platform.machine()}, {os.cpu_count()} processors. Written by `dotnet/projects/run.py`.", "",
         "## Correctness", "", "`ok`: it builds, its own checks pass, and it prints what the trusted compilers' builds print.", "", "| | " + " | ".join(keys) + " |", "| --- |" + " --- |" * len(keys)]
    for n, r in all_results.items():
        cells = []
        for k in keys:
            v = r.get(k, {})
            cells.append("-" if not v else "does not build" if v["build"] != "ok" else v["check"] if v["check"] != "ok" else "other output" if v.get("same") is False else "ok")
        o.append(f"| {n} | " + " | ".join(cells) + " |")
    o += ["", "## Speed of the programs", "", f"Processor time of the fastest of {a.runs} runs; in parentheses against `{base}`.", "", "| | " + " | ".join(keys) + " |", "| --- |" + " --- |" * len(keys)]
    ratios = {k: [] for k in keys}
    for n, r in all_results.items():
        names = [b for b in next((v["bench"] for v in r.values() if "bench" in v), {})]
        for b in names:
            ref, cells = r.get(base, {}).get("bench", {}).get(b), []
            for k in keys:
                t = r.get(k, {}).get("bench", {}).get(b)
                if t and ref: ratios[k].append((n, t / ref))
                cells.append("-" if not t else f"{t:.2f} s" + (f" ({t / ref:.2f})" if ref else ""))
            o.append(f"| {n}: {b} | " + " | ".join(cells) + " |")
    o.append("| **geometric mean** | " + " | ".join(f"**{mean([x for _, x in ratios[k]]):.2f}** ({len(ratios[k])})" if ratios[k] else "-" for k in keys) + " |")
    every = [(n, b) for n, r in all_results.items() for b in next((v["bench"] for v in r.values() if "bench" in v), {}) if all(r.get(k, {}).get("bench", {}).get(b) for k in keys + [base])]
    if every: o.append("| **mean of those that all have** | " + " | ".join(f"**{mean([all_results[n][k]['bench'][b] / all_results[n][base]['bench'][b] for n, b in every]):.2f}** ({len(every)})" for k in keys) + " |")
    o += ["", "## Building them", "", "Processor time, and the size of the main program.", "", "| | " + " | ".join(keys) + " |", "| --- |" + " --- |" * len(keys)]
    for n, r in all_results.items():
        o.append(f"| {n} | " + " | ".join("-" if r.get(k, {}).get("build") != "ok" else f"{r[k]['build_cpu']:.1f} s" + (f", {r[k]['size'] / 1024:.0f} KB" if "size" in r[k] else "") for k in keys) + " |")
    bad = [(n, k, v["why"].replace(a.work + "/src/", "")) for n, r in all_results.items() for k, v in r.items() if "why" in v]
    if bad: o += ["", "## What failed", ""] + [f"- {n}, {k}: `{w.replace('`', chr(39))}`" for n, k, w in bad]
    return "\n".join(o) + "\n"


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("command", choices=["list", "fetch", "run", "report"])
    p.add_argument("projects", nargs="*", help="all when none is named")
    p.add_argument("--ftlc", default=os.path.join(HERE, "../out/aot/ftlc"), help="the port's compiler (default: out/aot/ftlc)")
    p.add_argument("--ref", help="the original's compiler, compared as well")
    p.add_argument("--compilers", help="of port, original, gcc, clang (default: those that are there)")
    p.add_argument("--levels", default="2", help="optimization levels, such as 0,2,3")
    p.add_argument("--base", default="gcc", help="the compiler that times are compared with")
    p.add_argument("--runs", type=int, default=5, help="timed runs of each benchmark; 0 for none")
    p.add_argument("--jobs", type=int, default=os.cpu_count(), help="files compiled at once")
    p.add_argument("--timeout", type=int, default=900, help="seconds for each step")
    p.add_argument("--keep", action="store_true", help="keep programs that are built already")
    p.add_argument("--work", default=os.path.join(HERE, "work"), help="where archives, sources and programs go")
    p.add_argument("--out", help="where results.json and results.md go (default: the work directory)")
    a = p.parse_args()
    a.work, a.levels = os.path.abspath(a.work), a.levels.split(",")
    a.out = os.path.abspath(a.out or a.work)
    os.makedirs(a.out, exist_ok=True)
    names = a.projects or sorted(f[:-3] for f in os.listdir(HERE + "/recipes") if f.endswith(".sh"))
    recipes, table = [recipe(n) for n in names], sources()
    if a.command == "list":
        for r in recipes: print(f"{r['name']:18} {r['lang']:4} {table[r['needs'][0]]['version']:12} {r['what']}")
        return 0
    every = dict(port=dict(cc=os.path.abspath(a.ftlc), cxx=os.path.abspath(a.ftlc)), original=a.ref and dict(cc=os.path.abspath(a.ref), cxx=os.path.abspath(a.ref)),
                 gcc=dict(cc="gcc", cxx="g++"), clang=dict(cc="clang", cxx="clang++"))
    every["gcc-14"] = dict(cc="gcc-14", cxx="g++-14")
    for n in (a.compilers or "").split(","):
        if n and not (n in every and every[n] and shutil.which(every[n]["cc"])): sys.exit(f"no compiler '{n}'")
    comps = [dict(every[n], name=n) for n in (a.compilers or "port,original,gcc,clang").split(",") if every[n] and shutil.which(every[n]["cc"])]
    store = a.out + "/results.json"
    saved = json.load(open(store)) if os.path.exists(store) else {}
    if a.command != "report":
        for n in sorted({n for r in recipes for n in r["needs"]}): fetch(table[n], a.work)
        if a.command == "fetch": return 0
        subprocess.run([sys.executable, HERE + "/data.py", a.work + "/data"], check=True)
        bad = 0
        for r in recipes:
            results = {}
            for c in comps:
                for l in a.levels: one(r, a, c, l, results)
            agree = verdict(results, [c["name"] for c in comps if c["name"] not in ("port", "original")])
            if a.runs > 0: bench(r, a, comps, results)
            saved[r["name"]] = results
            json.dump(saved, open(store, "w"), indent=1, sort_keys=True)
            line = [f"{k} {'ok' if v.get('check') == 'ok' and v.get('same') is not False else v.get('why') or 'other output'}" for k, v in results.items()]
            print(f"{r['name']}: trusted compilers {agree}; " + "; ".join(line), flush=True)
            bad += any(k.startswith("port") and (v.get("check") != "ok" or v.get("same") is False) for k, v in results.items())
    shown = {n: saved[n] for n in names if n in saved}
    open(a.out + "/results.md", "w").write(report(a, shown, comps))
    print(f"{a.out}/results.md")
    return 1 if a.command == "run" and bad else 0


if __name__ == "__main__": sys.exit(main())
