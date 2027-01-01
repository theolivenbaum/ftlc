namespace Ftlc.IR;

/// <summary>The order of the passes (src/ir/pipeline.cpp).</summary>
public static class Optimizer
{
    private static bool Verify(Function f, string after, bool changed = true) { if (Verifier.Enabled) Verifier.Check(f, after); return changed; }

    /// <summary>The clean-up that runs before and after inlining.</summary>
    public static void Clean(Function f)
    {
        Passes.Cfg(f); Verify(f, "cfg");
        Simplify.Run(f); Verify(f, "simplify");
        for (int round = 0; round < 3; round++)
        {
            bool any = Verify(f, "promote", Promote.Run(f));
            any |= Verify(f, "simplify", Simplify.Run(f));
            // (Nearly always the second round finds nothing. What is dead or empty by then gives this pass nothing new.)
            if (round == 0 || any) any |= Verify(f, "gvn", Gvn.Run(f));
            any |= Verify(f, "dce", Passes.Dce(f));
            any |= Verify(f, "cfg", Passes.Cfg(f));
            if (!any) break;
        }
    }

    /// <summary>After a pass that left something behind.</summary>
    private static void Tidy(Function f, string after)
    {
        Verify(f, after);
        Simplify.Run(f); Verify(f, "simplify after " + after);
        Gvn.Run(f); Verify(f, "gvn after " + after);
        Passes.Dce(f); Verify(f, "dce after " + after);
        Passes.Cfg(f); Verify(f, "cfg after " + after);
    }

    public static void Early(Function f)
    {
        if (Calls.Run(f)) Verify(f, "calls");
        Clean(f);
        if (Passes.TailRecursion(f)) { Verify(f, "tailrec"); Clean(f); }
        if (TailCalls.Accumulate(f)) { Verify(f, "tail sums"); Clean(f); }
    }

    public static void Late(Function f, int level, bool small)
    {
        if (Calls.Run(f)) { Verify(f, "calls"); Promote.Run(f); Tidy(f, "promote"); }
        if (Threading.Decided(f)) Tidy(f, "decided");
        if (Threading.Run(f)) { Verify(f, "threading"); if (Threading.Decided(f)) Verify(f, "decided"); Tidy(f, "threading"); }
        if (Chains.Run(f)) Tidy(f, "chains");
        if (Bytes.Run(f)) Tidy(f, "bytes");
        if (Narrow.Run(f)) Tidy(f, "narrow");
        if (LoopPasses.Licm(f)) { Verify(f, "licm"); Gvn.Run(f); Verify(f, "gvn"); }
        if (level > 1) { f.Dominators(); if (SinkStores.Run(f)) Verify(f, "sink stores"); }
        if (Passes.IfConvert(f)) { Verify(f, "ifconvert"); Passes.Cfg(f); Verify(f, "cfg"); }
        if (!small && Unswitch.Run(f)) Tidy(f, "unswitch");
        if (!small && Unroll.Full(f)) Tidy(f, "unroll");
        if (LoopPasses.Registers(f)) { Verify(f, "registers"); Promote.Run(f); Tidy(f, "promote"); }
        bool wide = Target.Current.PtrSize == 8;     // (These know 64-bit addresses only.)
        if (wide && Widen.Run(f)) Tidy(f, "widen");
        if (level > 1) Vectors(f, small);
        if (!small && Unroll.Rounds(f)) Tidy(f, "unroll");
        f.Dominators(); f.CountUses();
        if (Reassoc.Run(f)) Verify(f, "reassociate");
        if (Memory.DeadStores(f)) { Passes.Dce(f); Verify(f, "dead stores"); }
        if (wide && Addresses.Run(f)) { Verify(f, "addresses"); Passes.Dce(f); }
        Simplify.Run(f, late: true); Verify(f, "late simplify");
        Gvn.Run(f); Verify(f, "gvn");
        LoopPasses.Licm(f); Verify(f, "licm");
        Simplify.Run(f, late: true); Verify(f, "late simplify");
        if (!small && Threading.Dispatch(f)) { Verify(f, "dispatch"); Simplify.Run(f, late: true); }
        if (Memory.Merge(f)) Verify(f, "merge stores");
        if (wide && Advance.Run(f)) Verify(f, "advance");
        Passes.Tests(f);
        Passes.Dce(f); Verify(f, "dce");
        Passes.Cfg(f); Verify(f, "cfg");
    }

    private static void Vectors(Function f, bool small)
    {
        bool any = !small && LoopVectorizer.Run(f);
        if (any) Verify(f, "vectorize");
        if (!small && VectorSearch.Run(f)) { any = true; Verify(f, "vector search"); }
        if (Slp.Run(f)) { any = true; Verify(f, "slp"); }
        if (!any) return;
        Simplify.Run(f, late: true); Verify(f, "late simplify");
        Tidy(f, "vectors");
    }

    /// <summary>What the back end needs, at every level.</summary>
    public static void Prepare(Function f)
    {
        Passes.Switches(f); Verify(f, "switches");
        Passes.DemoteLabelPhis(f); Verify(f, "label phis");
        Passes.SplitCriticalEdges(f); Verify(f, "critical edges");
    }
}
