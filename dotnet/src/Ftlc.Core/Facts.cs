using System.Text;
using Ftlc.Backend;
using Ftlc.Front;
using Ftlc.IR;
using Ftlc.Support;

namespace Ftlc;

/// <summary>What the optimizer did to one function; kept only for --facts.</summary>
public sealed class FunctionFacts
{
    public int Before;
    public readonly List<(string Callee, int Pos)> Inlined = [];
}

/// <summary>--facts: the JSON object that docs/command-line.md describes (src/driver/facts.cpp).</summary>
public sealed partial class Compiler
{
    private const string Allocates = "allocates", Syscalls = "syscall";

    private readonly record struct Witness(int Pos, string? Callee, string What);

    private static int SizeOf(Function f) => f.Blocks.Sum(b => b.Insts.Count);

    private static bool IsAllocator(Func f) => f.Runtime && f.Name is "malloc" or "calloc" or "realloc" or "aligned_alloc" or "__ftl_malloc_slow" or "__ftl_malloc";

    private string FactsText(List<Function> functions, FuncCode[] code)
    {
        var by = new Dictionary<Func, int>();
        for (int k = 0; k < functions.Count; k++) by[functions[k].Source] = k;
        var allocates = new Witness?[functions.Count];
        var syscalls = new Witness?[functions.Count];
        var calls = new List<Inst>[functions.Count];
        for (int k = 0; k < functions.Count; k++)
        {
            Function f = functions[k];
            calls[k] = [];
            if (IsAllocator(f.Source)) allocates[k] = new Witness(f.Pos, null, "an allocation function");
            foreach (Block b in f.Blocks)
                foreach (Inst i in b.Insts)
                    if (i.Op == Op.Call)
                    {
                        calls[k].Add(i);
                        if (i.Fn is { } g && IsAllocator(g)) allocates[k] ??= new Witness(i.Pos, g.Name, "");
                    }
                    else if (i.Op == Op.Syscall) syscalls[k] ??= new Witness(i.Pos, null, i.Args is [{ IsConst: true } n, ..] ? $"syscall {n.Imm}" : i.A is { IsConst: true } a ? $"syscall {a.Imm}" : "syscall");
        }
        foreach (Witness?[] w in (Witness?[][])[allocates, syscalls])
            for (bool more = true; more;)
            {
                more = false;
                for (int k = 0; k < functions.Count; k++)
                    if (w[k] == null && calls[k].Find(c => c.Fn != null && by.TryGetValue(c.Fn, out int g) && w[g] != null) is { } via)
                    {
                        w[k] = new Witness(via.Pos, via.Fn!.Name, "");
                        more = true;
                    }
            }

        var o = new StringBuilder();
        void Str(string s) => DiagnosticEngine.JsonString(o, s);
        void At(int pos)
        {
            if (pos <= 0 || _map.Find(pos) == null || _map.At(pos) is not { Line: > 0 } p) return;
            o.Append(", \"at\": ");
            Str($"{p.File}:{p.Line}");
        }
        void Effect(string name, Witness? w)
        {
            o.Append(",\n  \"").Append(name).Append("\": ");
            if (w is not { } x) { o.Append("null"); return; }
            o.Append(x.Callee != null ? "{\"callee\": " : "{\"what\": ");
            Str(x.Callee ?? x.What);
            At(x.Pos);
            o.Append('}');
        }
        o.Append("{\"ftlc_facts\": 1, \"opt\": ").Append(_o.Level).Append(", \"functions\": [");
        for (int k = 0; k < functions.Count; k++)
        {
            Function f = functions[k];
            o.Append(k > 0 ? ",\n{\"name\": " : "\n{\"name\": ");
            Str(f.Name);
            o.Append(", \"shown\": ");
            Str(f.Source.Name);
            At(f.Pos);
            o.Append($", \"runtime\": {(f.Source.Runtime ? "true" : "false")}, \"ir_before\": {f.Facts!.Before}, \"ir_after\": {SizeOf(f)}, \"code_bytes\": {code[k].Code.Length}, \"frame_bytes\": {code[k].Frame}, \"spill_slots\": {code[k].Spills},\n  \"inlined\": [");
            bool first = true;
            foreach (var (callee, pos) in f.Facts.Inlined)
            {
                o.Append(first ? "{\"callee\": " : ", {\"callee\": ");
                first = false;
                Str(callee);
                At(pos);
                o.Append('}');
            }
            o.Append("],\n  \"calls\": [");
            first = true;
            foreach (Inst c in calls[k])
            {
                o.Append(first ? "{\"callee\": " : ", {\"callee\": ");
                first = false;
                Str(c.Fn?.Name ?? "");
                At(c.Pos);
                o.Append(", \"why\": ");
                Str(NotInlined(f, c, c.Fn != null && by.TryGetValue(c.Fn, out int g) ? functions[g] : null));
                o.Append('}');
            }
            o.Append("],\n  \"loops\": [");
            Loops(f, o, Str, At);
            o.Append("],\n  \"may_throw\": null");
            Effect(Allocates, allocates[k]);
            Effect(Syscalls, syscalls[k]);
            o.Append('}');
        }
        return o.Append("\n]}\n").ToString();
    }

    private string NotInlined(Function f, Inst call, Function? g)
    {
        if (call.Fn is not { } fn) return "indirect call";
        if (BackEnd.Current.Provides(fn)) return fn.Name[0] == 'm' ? "a block copy or fill in machine code" : "machine code";
        if (g == null) return "no definition in the program";
        if (fn == f.Source) return "recursive (calls itself)";
        if (fn.NoInline) return "declared noinline";
        if (g.NoPromote) return "calls setjmp";
        if (_o.Level < 2) return $"-O{_o.Level} does not inline";
        if (g.HasLabels) return "takes the address of a label";
        List<Inst> after = call.Block.Insts;
        if (fn.NoReturn || (after.Count >= 2 && after[^1].Op == Op.Unreachable && after[^2] == call)) return "never returns (its call is the cold path's cost)";
        return $"callee too large ({g.Facts!.Before} IR instructions before optimization)";
    }

    private static void Loops(Function f, StringBuilder o, Action<string> str, Action<int> at)
    {
        f.Dominators();
        bool first = true;
        foreach (Block h in f.Blocks)
        {
            var body = new HashSet<Block> { h };
            var work = new Stack<Block>(h.Preds.Where(h.Dominates));
            if (work.Count == 0) continue;
            while (work.TryPop(out Block? b)) if (body.Add(b)) foreach (Block p in b.Preds) work.Push(p);
            Inst? call = f.Blocks.Where(body.Contains).SelectMany(b => b.Insts).FirstOrDefault(i => i.Op == Op.Call);
            o.Append(first ? "{" : ", {").Append(h.Vector ? "\"vectorized\": true, \"how\": " : "\"vectorized\": false, \"why\": ");
            first = false;
            str(h.Vector ? "loop vectorizer" : call != null ? $"calls '{call.Fn?.Name ?? "?"}' in its body" : body.Count > 2 ? $"control flow in its body ({body.Count} blocks)"
                : "no vectorizer takes its operations, types or dependences");
            at(f.Blocks.Where(body.Contains).SelectMany(b => b.Insts).FirstOrDefault(i => i.Op != Op.Phi && i.Pos > 0)?.Pos ?? 0);
            o.Append('}');
        }
    }
}
