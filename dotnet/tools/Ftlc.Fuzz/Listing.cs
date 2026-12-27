namespace Ftlc.Fuzz;

/// <summary>Disassembly of the port's code beside GCC's, with instruction counts.</summary>
public static class Listing
{
    public static async Task<int> ShowAsync(string file, string? function, CancellationToken ct)
    {
        string dir = Directory.CreateTempSubdirectory("ftlc-asm").FullName;
        try
        {
            Tool[] tools = [new Port(2), new External("gcc-O2", "gcc", ["-w", "-O2", "-march=x86-64-v3", "-ffp-contract=off", "-fcf-protection=none"])];
            var code = new List<Dictionary<string, List<string>>>();
            foreach (Tool t in tools)
            {
                string exe = Path.Combine(dir, t.Name);
                Outcome o = await t.BuildAsync(file, exe, ct);
                if (!o.Ok) { await Console.Error.WriteLineAsync($"{t.Name}: {o.Text}"); return 1; }
                code.Add(Parse((await Proc.RunAsync("objdump", ["-d", "-M", "intel", "--no-show-raw-insn", "--no-addresses", exe], 60, ct)).Text));
            }
            foreach (var (name, left) in code[0])
            {
                if (!code[1].TryGetValue(name, out List<string>? right) || (function != null && name != function) || name is "_start") continue;
                Console.WriteLine($"{name}: {left.Count} instructions, gcc {right.Count}");
                if (function == null) continue;
                for (int k = 0; k < Math.Max(left.Count, right.Count); k++) Console.WriteLine($"  {(k < left.Count ? left[k] : ""),-52} | {(k < right.Count ? right[k] : "")}");
            }
            return 0;
        }
        finally { Directory.Delete(dir, true); }
    }

    private static Dictionary<string, List<string>> Parse(string dump)
    {
        var all = new Dictionary<string, List<string>>();
        List<string>? now = null;
        foreach (string line in dump.Split('\n'))
        {
            if (line.StartsWith('<') && line.EndsWith(">:", StringComparison.Ordinal)) all[line[1..^2]] = now = [];
            else if (line.Length > 1 && char.IsWhiteSpace(line[0]) && line.Trim() is var i && i != "nop" && !i.StartsWith("nop", StringComparison.Ordinal) && !i.StartsWith("cs nop", StringComparison.Ordinal))
                now?.Add(System.Text.RegularExpressions.Regex.Replace(i, @"\s+", " "));
        }
        return all;
    }
}
