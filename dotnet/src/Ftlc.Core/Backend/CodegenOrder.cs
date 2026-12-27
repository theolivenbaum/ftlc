using Ftlc.IR;

namespace Ftlc.Backend;

/// <summary>The order in which the blocks are written.</summary>
public sealed partial class Codegen
{
    private const double Rare = 1.0 / 64;
    private int[] _sequence = [];

    /// <summary>As they are, but what hardly ever runs goes behind the rest.</summary>
    private void Sequence(bool optimize)
    {
        int n = _f.Blocks.Count, hot = 0;
        if (_sequence.Length < n) _sequence = new int[n + n / 4];
        Span<bool> cold = n <= 256 ? stackalloc bool[n] : new bool[n];
        cold.Clear();
        if (optimize)
            for (int k = 1; k < n; k++)
            {
                Block b = _f.Blocks[k];
                bool all = b.Preds.Count > 0;
                foreach (Block p in b.Preds) if (p.Order < k && !cold[p.Order] && b.Freq > p.Freq * Rare) { all = false; break; }
                cold[k] = all;
            }
        for (int k = 0; k < n; k++) if (!cold[k]) _sequence[hot++] = k;
        for (int k = 0; k < n; k++) if (cold[k]) _sequence[hot++] = k;
    }
}
