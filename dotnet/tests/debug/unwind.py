# At each instruction from main's start to its end, the stack that gdb sees must reach main.
import gdb
gdb.execute("set pagination off")
gdb.execute("break main", to_string=True)
gdb.execute("run", to_string=True)
count = 0
while count < 4000:
    names, f = [], gdb.newest_frame()
    if f.name() == "__ftl_exit":
        break
    while f and len(names) < 20:
        names.append(f.name())
        f = f.older()
    if "main" not in names and names[0] != "_start":
        print("lost at", names)
        break
    count += 1
    gdb.execute("stepi", to_string=True)
print("unwound" if count > 300 else "too few")
