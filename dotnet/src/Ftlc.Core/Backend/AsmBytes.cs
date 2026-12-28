using Ftlc.Front;
using Ftlc.Support;

namespace Ftlc.Backend;

/// <summary>Instruction sequences that the runtime asks for by number, on fixed registers: rax, rdi, rsi, rdx; the result
/// is in rax.</summary>
public static class AsmBytes
{
    public static void Emit(Assembler a, int kind, int size, string where)
    {
        switch (kind)
        {
            case AsmKind.Syscall: a.Bytes([0x0F, 0x05]); return;
            case AsmKind.CpuidAB or AsmKind.CpuidCD:
                a.MovRR(R.Rcx, R.Rdi);
                a.MovRR(R.R11, R.Rbx);
                a.Bytes([0x0F, 0xA2]);
                if (kind == AsmKind.CpuidAB) Combine(a, R.Rbx, R.Rax); else Combine(a, R.Rdx, R.Rcx);
                a.MovRR(R.Rbx, R.R11);
                return;
            case AsmKind.Xgetbv:
                a.MovRR(R.Rcx, R.Rax);
                a.Bytes([0x0F, 0x01, 0xD0]);
                Combine(a, R.Rdx, R.Rax);
                return;
            case AsmKind.Rdtsc: a.Bytes([0x0F, 0x31]); Combine(a, R.Rdx, R.Rax); return;
            case AsmKind.Pause: a.Bytes([0xF3, 0x90]); break;
            case AsmKind.Mfence: a.Bytes([0x0F, 0xAE, 0xF0]); break;
            case AsmKind.Lfence: a.Bytes([0x0F, 0xAE, 0xE8]); break;
            case AsmKind.Sfence: a.Bytes([0x0F, 0xAE, 0xF8]); break;
            case AsmKind.Trap: a.Bytes([0x0F, 0x0B]); return;
            case AsmKind.AtomicLoad: Fetch(a, size); return;
            case AsmKind.And or AsmKind.Or or AsmKind.Xor or AsmKind.Nand:
            {
                Fetch(a, size);
                int loop = a.Pos;
                a.Bytes([0x48, 0x89, 0xC1, 0x48, (byte)(kind == AsmKind.Or ? 0x09 : kind == AsmKind.Xor ? 0x31 : 0x21), 0xF1]);
                if (kind == AsmKind.Nand) a.Bytes([0x48, 0xF7, 0xD1]);
                Memory(a, size, true, true, 0xB1, 1);
                a.Byte(0x75);
                a.Byte(loop - (a.Pos + 1));
                return;
            }
            case AsmKind.AtomicStore: Memory(a, size, false, false, 0x89, 6); break;
            case AsmKind.Xchg: a.MovRR(R.Rax, R.Rsi); Memory(a, size, false, false, 0x87, 0); return;
            case AsmKind.Xadd: a.MovRR(R.Rax, R.Rsi); Memory(a, size, true, true, 0xC1, 0); return;
            case AsmKind.Cas: Memory(a, size, true, true, 0xB1, 6); return;
            case AsmKind.Cas16:
                a.MovRR(R.R11, R.Rbx);
                a.MovRR(R.R8, R.Rdx);
                a.Bytes([0x48, 0x8B, 0x06, 0x48, 0x8B, 0x56, 0x08, 0x49, 0x8B, 0x18, 0x49, 0x8B, 0x48, 0x08, 0xF0, 0x48, 0x0F, 0xC7, 0x0F,
                    0x48, 0x89, 0x06, 0x48, 0x89, 0x56, 0x08, 0x0F, 0x94, 0xC0, 0x0F, 0xB6, 0xC0]);
                a.MovRR(R.Rbx, R.R11);
                return;
            case AsmKind.ThreadPtr: a.RM(0x8B, R.Rax, Windows.Win64.ThreadPointer, true); return;
            case AsmKind.DivQ:
                // rax:rdx = rax + rdi * 2^64, divided by rsi
                a.MovRR(R.Rdx, R.Rdi);
                a.RR(0xF7, 6, R.Rsi, true);
                return;
            case AsmKind.Fenv:
                a.Bytes(size switch
                {
                    8 => [0xDB, 0xE3, 0x90],
                    0 => [0x0F, 0xAE, 0x1F], 1 => [0x0F, 0xAE, 0x17], 2 => [0xD9, 0x3F, 0x90], 3 => [0xD9, 0x2F, 0x90],
                    4 => [0xDD, 0x3F, 0x90], 5 => [0xDB, 0xE2, 0x90], 6 => [0xD9, 0x37, 0x90], 7 => [0xD9, 0x27, 0x90],
                    _ => throw new CompileError($"error: FTLC does not support machine operation {kind}, {size} (in '{where}')"),
                });
                break;
            case AsmKind.X87:
                Float(a, size);
                if (size is Cmp or CmpSig) return;
                break;
            default: throw new CompileError($"error: FTLC does not support machine operation {kind} (in '{where}')");
        }
        a.RR(0x33, R.Rax, R.Rax, false);
    }

    // The operations of the runtime's x87 helpers: [rdi] and [rsi] in, [rdx] out.
    private const int Cmp = 5, CmpSig = 26;

    private static void Float(Assembler a, int op)
    {
        ReadOnlySpan<byte> tail = [0xD9, 0xC0, 0xD9, 0xFC, 0xDC, 0xE9, 0xD9, 0xC9, 0xD9, 0xF0, 0xD9, 0xE8, 0xDE, 0xC1, 0xD9, 0xFD, 0xDD, 0xD9, 0xDB, 0x3A];
        switch (op)
        {
            case <= 3: a.Bytes([0xDB, 0x2F, 0xDB, 0x2E, 0xDE, op switch { 0 => 0xC1, 1 => 0xE9, 2 => 0xC9, _ => 0xF9 }, 0xDB, 0x3A]); break;
            case 4: a.Bytes([0xDB, 0x2F, 0xD9, 0xE0, 0xDB, 0x3A]); break;                          // neg
            case Cmp or CmpSig:
                a.Bytes([0x31, 0xC0, 0x31, 0xC9, 0xDB, 0x2E, 0xDB, 0x2F, 0x31, 0xD2, 0xDF, (byte)(op == CmpSig ? 0xF1 : 0xE9), 0xDD, 0xD8,
                    0x0F, 0x97, 0xC0, 0x0F, 0x92, 0xC1, 0x0F, 0x9A, 0xC2, 0x8D, 0x04, 0x48, 0x8D, 0x04, 0x90]);
                break;
            case 6: a.Bytes([0xDF, 0x2F, 0xDB, 0x3A]); break;                                      // from i64
            case 7: a.Bytes([0xDD, 0x07, 0xDB, 0x3A]); break;                                      // from f64
            case 8: a.Bytes([0xDB, 0x2F, 0xDD, 0x1A]); break;                                      // to f64
            case 9: a.Bytes([0xDB, 0x2F, 0xDD, 0x0A]); break;                                      // to i64
            case 10: a.Bytes([0xD9, 0x07, 0xDB, 0x3A]); break;                                     // from f32
            case 11: a.Bytes([0xDB, 0x2F, 0xD9, 0x1A]); break;                                     // to f32
            case 12: a.Bytes([0xDB, 0x2F, 0xD9, 0xFA, 0xDB, 0x3A]); break;                          // sqrt
            case 13: a.Bytes([0xD9, 0xED, 0xDB, 0x2F, 0xD9, 0xF1, 0xDB, 0x3A]); break;              // ln
            case 14: a.Bytes([0xD9, 0xE8, 0xDB, 0x2F, 0xD9, 0xF1, 0xDB, 0x3A]); break;              // log2
            case 15: a.Bytes([0xD9, 0xEC, 0xDB, 0x2F, 0xD9, 0xF1, 0xDB, 0x3A]); break;              // log10
            case 16: a.Bytes([0xD9, 0xEA, 0xDB, 0x2F, 0xDE, 0xC9]); a.Bytes(tail); break;           // exp
            case 17: a.Bytes([0xDB, 0x2F]); a.Bytes(tail); break;                                  // exp2
            case 18: a.Bytes([0xDB, 0x2E, 0xDB, 0x2F, 0xD9, 0xF1]); a.Bytes(tail); break;           // pow
            case 19: a.Bytes([0xDB, 0x2F, 0xD9, 0xFE, 0xDB, 0x3A]); break;                          // sin
            case 20: a.Bytes([0xDB, 0x2F, 0xD9, 0xFF, 0xDB, 0x3A]); break;                          // cos
            case 21: a.Bytes([0xDB, 0x2F, 0xD9, 0xF2, 0xDD, 0xD8, 0xDB, 0x3A]); break;              // tan
            case 22: a.Bytes([0xDB, 0x2F, 0xDB, 0x2E, 0xD9, 0xF3, 0xDB, 0x3A]); break;              // atan2
            case 23:                                                                              // fmod
                a.Bytes([0xDB, 0x2E, 0xDB, 0x2F, 0xD9, 0xF8, 0xDF, 0xE0, 0xF6, 0xC4, 0x04, 0x75, 0xF7, 0xDD, 0xD9, 0xDB, 0x3A]);
                break;
            case 24: a.Bytes([0xD9, 0xED, 0xDB, 0x2F, 0xD9, 0xF9, 0xDB, 0x3A]); break;              // log1p
            case 25: a.Bytes([0xDB, 0x2F, 0xD9, 0xF0, 0xDB, 0x3A]); break;                          // exp2m1
            default: throw new CompileError($"error: FTLC does not support x87 operation {op}");
        }
    }

    private static void Combine(Assembler a, int hi, int lo)
    {
        a.MovRR(lo, lo, false);
        a.ShiftI(4, hi, 32, true);
        a.AluRR(1, lo, hi, true);
        a.MovRR(R.Rax, lo);
    }

    private static void Fetch(Assembler a, int size)
    {
        if (size == 1) a.Bytes([0x0F, 0xB6, 0x07]);
        else if (size == 2) a.Bytes([0x0F, 0xB7, 0x07]);
        else Memory(a, size, false, false, 0x8B, 0);
    }

    private static void Memory(Assembler a, int size, bool locked, bool two, int op, int reg)
    {
        if (locked) a.Byte(0xF0);
        if (size == 2) a.Byte(0x66);
        if (size == 8) a.Byte(0x48); else if (size == 1 && reg >= 4) a.Byte(0x40);
        if (two) a.Byte(0x0F);
        a.Byte(size == 1 ? op - 1 : op);
        a.Byte(reg << 3 | 7);
    }
}
