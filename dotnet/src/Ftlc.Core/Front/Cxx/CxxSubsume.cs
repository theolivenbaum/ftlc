namespace Ftlc.Front;

// [temp.constr.order]: which of two constraints says more. By definition every clause of the one's disjunctive normal form shares
// an atom with every clause of the other's conjunctive one. The forms are large for the concepts of <ranges>, so they are
// not made: this looks for a proof of the one from the other, which exists in just these cases.

public sealed partial class Parser
{
    /// <summary>The normal form of a concept with these arguments. One object for each, so that equal parts are the same.</summary>
    private readonly Dictionary<(Template, string), Constraint> _ofConcept = [];

    private sealed record Chain(Constraint C, Chain? Next)
    {
        public static bool Has(Chain? l, Constraint x)
        {
            for (; l != null; l = l.Next) if (Same(l.C, x)) return true;
            return false;
        }

        private static bool Same(Constraint x, Constraint y) => ReferenceEquals(x, y) || (x.Kind == 0 && y.Kind == 0 && x.At == y.At && ReferenceEquals(x.T, y.T) && x.Map == y.Map);
    }

    private static bool Subsumes(Constraint p, Constraint q) => Proves(new Chain(p, null), new Chain(q, null), null, null, null, null);

    /// <summary>Does one of the goals follow when all of the facts hold? <paramref name="known"/> and <paramref name="wanted"/>
    /// are those looked at, <paramref name="either"/> the facts and <paramref name="both"/> the goals that make two cases.</summary>
    private static bool Proves(Chain? facts, Chain? goals, Chain? known, Chain? wanted, Chain? either, Chain? both)
    {
        while (true)
        {
            if (facts != null)
            {
                Constraint c = facts.C;
                facts = facts.Next;
                if (Chain.Has(wanted, c)) return true;
                known = new Chain(c, known);
                if (c.Kind == 1) facts = new Chain(c.L!, new Chain(c.R!, facts));
                else if (c.Kind == 2) either = new Chain(c, either);
            }
            else if (goals != null)
            {
                Constraint c = goals.C;
                goals = goals.Next;
                if (Chain.Has(known, c)) return true;
                wanted = new Chain(c, wanted);
                if (c.Kind == 2) goals = new Chain(c.L!, new Chain(c.R!, goals));
                else if (c.Kind == 1) both = new Chain(c, both);
            }
            else if (both != null)
            {
                Constraint c = both.C;
                both = both.Next;
                if (!Proves(null, new Chain(c.L!, null), known, wanted, either, both)) return false;
                goals = new Chain(c.R!, null);
            }
            else if (either != null)
            {
                Constraint c = either.C;
                either = either.Next;
                if (!Proves(new Chain(c.L!, null), null, known, wanted, either, both)) return false;
                facts = new Chain(c.R!, null);
            }
            else return false;
        }
    }
}
