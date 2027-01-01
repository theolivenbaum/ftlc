#!/usr/bin/env python3
"""Writes the input files of the benchmarks: the same bytes every time."""
import json, os, random, sys

to = sys.argv[1]
os.makedirs(to, exist_ok=True)
if not os.path.exists(to + "/done-1"):
    r = random.Random(1)
    words = ["".join(r.choice("etaoinshrdlucmfwypvbgkjqxz"[: 8 + r.randrange(18)]) for _ in range(r.randint(1, 10))) for _ in range(6000)]
    pick = lambda: words[min(int(r.paretovariate(0.6)) - 1, len(words) - 1)]
    with open(to + "/text", "w") as f:
        n = 0
        while n < 8_000_000:
            line = " ".join(pick() for _ in range(r.randint(4, 14))) + r.choice([".\n", ",\n", "\n", ";\n"])
            f.write(line); n += len(line)
    with open(to + "/binary", "wb") as f:       # records: counters, small numbers, noise
        for k in range(200_000): f.write(k.to_bytes(4, "little") + r.randrange(200).to_bytes(2, "little") + bytes([r.randrange(8), 0]) + (r.randbytes(8) if k % 5 == 0 else bytes(8)))
    def value(d):
        k = r.randrange(7 if d < 4 else 5)
        if k == 0: return r.randrange(-10**r.randint(1, 15), 10**r.randint(1, 15))
        if k == 1: return r.uniform(-1, 1) * 10**r.randint(-8, 12)
        if k == 2: return " ".join(pick() for _ in range(r.randint(1, 8))) + r.choice(["", "\n", "\"", "\u00e9", "\u4e2d\u6587", "\\"])
        if k == 3: return r.choice([True, False, None])
        if k == 4: return pick()
        if k == 5: return [value(d + 1) for _ in range(r.randrange(8))]
        return {pick() + str(i): value(d + 1) for i in range(r.randrange(8))}
    with open(to + "/json", "w") as f: json.dump([{"id": i, "name": pick(), "value": value(0), "at": [r.uniform(-180, 180), r.uniform(-90, 90)]} for i in range(25_000)], f, ensure_ascii=False)
    def xml(d): return "<%s id=\"%d\">%s</%s>" % ((t := r.choice(["item", "list", "name", "p"])), r.randrange(10**6), pick() + " &amp; " + pick() if d > 3 else "".join(xml(d + 1) for _ in range(r.randint(1, 6))), t)
    with open(to + "/xml", "w") as f: f.write("<?xml version=\"1.0\"?>\n<root>\n" + "\n".join(xml(0) for _ in range(900)) + "\n</root>\n")
    with open(to + "/ppm", "wb") as f:          # 1200 x 800: gradients, edges and noise
        f.write(b"P6\n1200 800\n255\n")
        for y in range(800): f.write(bytes(v & 255 for x in range(1200) for v in (x * 255 // 1200, (y * 2 if (x // 60 + y // 40) & 1 else 255 - y // 4), (x * y >> 9) + r.randrange(6))))
    open(to + "/done-1", "w").close()
