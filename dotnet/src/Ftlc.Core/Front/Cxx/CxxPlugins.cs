using Ftlc.Support;

namespace Ftlc.Front;

// What plugins add to C++: words that the preprocessor leaves for the parser.
public sealed partial class Parser
{
    /// <summary>What the preprocessor puts where an <c>__import</c> was, in front of a ';'.</summary>
    internal const string ImportMark = "__ftl_import";

    /// <summary>The error for a name that nothing declares: for some there is more to say.</summary>
    private CompileError Undeclared(string n, int pos) => Err(pos, n switch
    {
        ImportMark => "'__import' can only appear at namespace scope",
        "__load" or "__load_lax" => $"'{n}' can only initialize a variable (as the whole initializer)",
        _ => $"'{n}' was not declared in this scope",
    });

    private bool AtImportMark => K == Tok.Ident && Peek() == Tok.Semi && _names.Name(_t[_i].Sym) == ImportMark;
}
