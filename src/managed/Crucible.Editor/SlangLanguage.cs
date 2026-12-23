using System.Globalization;
using System.Numerics;
using System.Text;

namespace Crucible.Editor;

/// <summary>
/// A <c>.slang</c> shader's language (ADR 0177): Slang colored as code
/// (keywords, types, functions, members, numbers, strings, comments,
/// preprocessor lines); a square before each <c>float3</c>/<c>float4</c>
/// of plain numbers from 0 to 1, a click picking it as a linear color; and
/// completions: keywords, built-in types and functions, material
/// attributes, module names after <c>import</c>, the file's names and the
/// public ones of the modules it imports, and after a <c>.</c> the members
/// of the type the name before it was declared as.
/// </summary>
/// <param name="libraryFolder">Crucible's shader library (<c>crucible.*</c>); null for none.</param>
/// <param name="assetsFolders">The Assets folders where imports are found too: the project's, and its plugins'.</param>
/// <param name="sourcePath">The file's full path: modules beside it are found by their bare name; null for none.</param>
internal sealed class SlangLanguage(string? libraryFolder, IReadOnlyList<string> assetsFolders, string? sourcePath) : ICodeLanguage
{
    private static readonly HashSet<string> Keywords =
    [
        "if", "else", "for", "while", "do", "switch", "case", "default", "break", "continue", "return", "discard",
        "struct", "interface", "extension", "enum", "namespace", "import", "module", "implementing", "__include",
        "__exported", "public", "private", "internal", "static", "const", "in", "out", "inout", "uniform",
        "groupshared", "typealias", "typedef", "let", "var", "func", "this", "This", "true", "false", "where",
        "associatedtype", "__generic", "__init", "__subscript", "property", "get", "set", "mutating", "throws", "try",
        "static_assert", "cbuffer", "register", "nointerpolation", "linear", "centroid", "sample", "precise", "inline",
        "export", "extern", "none",
    ];

    // Words a type or an expression follows: a name typed after them isn't a new one being declared.
    private static readonly HashSet<string> LeadIns =
    [
        "return", "else", "case", "in", "out", "inout", "const", "static", "public", "private", "internal", "uniform",
        "groupshared", "inline", "export", "extern", "do", "mutating", "precise", "nointerpolation", "throw", "try",
        "implementing",
    ];

    private static readonly string[] Scalars = ["bool", "int", "uint", "float", "half", "double", "int16_t", "uint16_t", "int64_t", "uint64_t"];

    private static readonly string[] Objects =
    [
        "void", "Texture1D", "Texture2D", "Texture2DArray", "Texture3D", "TextureCube", "TextureCubeArray", "Texture2DMS",
        "RWTexture1D", "RWTexture2D", "RWTexture2DArray", "RWTexture3D", "SamplerState", "SamplerComparisonState",
        "Buffer", "RWBuffer", "StructuredBuffer", "RWStructuredBuffer", "ByteAddressBuffer", "RWByteAddressBuffer",
        "ConstantBuffer", "ParameterBlock", "Ptr", "Optional", "Tuple", "Array", "String",
    ];

    private static readonly HashSet<string> BuiltInTypes = BuildTypes();

    private static readonly string[] Intrinsics =
    [
        "abs", "acos", "all", "any", "asin", "atan", "atan2", "ceil", "clamp", "clip", "cos", "cosh", "cross", "ddx",
        "ddy", "ddx_fine", "ddy_fine", "degrees", "determinant", "distance", "dot", "exp", "exp2", "faceforward", "floor",
        "fmod", "frac", "fwidth", "isinf", "isnan", "ldexp", "length", "lerp", "log", "log2", "log10", "mad", "max", "min",
        "modf", "mul", "normalize", "pow", "radians", "rcp", "reflect", "refract", "round", "rsqrt", "saturate", "sign",
        "sin", "sincos", "smoothstep", "sqrt", "step", "tan", "tanh", "transpose", "trunc", "asfloat", "asint", "asuint",
        "f16tof32", "f32tof16", "countbits", "firstbithigh", "firstbitlow", "reversebits", "NonUniformResourceIndex",
        "WaveActiveSum", "WaveActiveMax", "WaveActiveMin", "WaveReadLaneFirst", "WaveIsFirstLane", "GroupMemoryBarrierWithGroupSync",
        "InterlockedAdd", "InterlockedMax", "InterlockedMin", "InterlockedOr", "InterlockedAnd", "InterlockedExchange",
        "InterlockedCompareExchange",
    ];

    // Crucible's material hints (ADR 0170) and Slang's own shader attributes.
    private static readonly string[] Attributes =
    [
        "Color", "Range", "Limits", "Tooltip", "Header", "Label", "ShownWhen", "shader", "numthreads", "mutating",
        "ForceInline", "unroll", "loop", "branch", "flatten", "vk::binding", "vk::push_constant",
    ];

    private static readonly Dictionary<string, (DateTime Written, Declarations Read)> Modules = [];
    private static readonly Lock ModulesLock = new();

    // -----------------------------------------------------------------------
    // Reading: tokens and colors' squares
    // -----------------------------------------------------------------------

    public CodeReading Read(string text)
    {
        List<Lexeme> lexemes = Lex(text);
        Declarations own = Declare(text, lexemes);
        HashSet<string> types = [.. own.Types.Keys];
        foreach (Declarations module in Imported(own))
        {
            types.UnionWith(module.Types.Where(each => each.Value.IsPublic || !module.UsesAccess).Select(each => each.Key));
        }
        return new CodeReading(Tokens(text, lexemes, types), Inlays(text, lexemes), []);
    }

    private static List<CodeToken> Tokens(string text, List<Lexeme> lexemes, HashSet<string> types)
    {
        List<CodeToken> tokens = [];
        for (int i = 0; i < lexemes.Count; ++i)
        {
            Lexeme lexeme = lexemes[i];
            CodeTokenKind? kind = lexeme.Kind switch
            {
                LexemeKind.Comment => CodeTokenKind.Comment,
                LexemeKind.String => CodeTokenKind.String,
                LexemeKind.Number => CodeTokenKind.Number,
                LexemeKind.Preprocessor => CodeTokenKind.Preprocessor,
                LexemeKind.Identifier => Identifier(text, lexemes, i, types),
                _ => null,
            };
            if (kind is { } found)
            {
                tokens.Add(new CodeToken(lexeme.Start, lexeme.Length, found));
            }
        }
        return tokens;
    }

    private static CodeTokenKind? Identifier(string text, List<Lexeme> lexemes, int i, HashSet<string> types)
    {
        string name = lexemes[i].Text(text);
        bool called = Next(lexemes, i) is { } next && next.Is(text, "(");
        if (Keywords.Contains(name))
        {
            return CodeTokenKind.Keyword;
        }
        if (InImport(text, lexemes, i))
        {
            return null; // a module's name, dotted or not, isn't a member
        }
        if (Previous(lexemes, i) is { } previous && previous.Is(text, "."))
        {
            return called ? CodeTokenKind.Function : CodeTokenKind.Property;
        }
        if (BuiltInTypes.Contains(name) || types.Contains(name) || IsAttribute(text, lexemes, i))
        {
            return CodeTokenKind.Type;
        }
        return called ? CodeTokenKind.Function : null;
    }

    // A name in an import's module name: back over names and dots to "import".
    private static bool InImport(string text, List<Lexeme> lexemes, int i)
    {
        for (int at = i - 1; at >= 0; --at)
        {
            Lexeme lexeme = lexemes[at];
            if (lexeme.Kind == LexemeKind.Identifier && lexeme.Text(text) == "import")
            {
                return true;
            }
            if (lexeme.Kind != LexemeKind.Identifier && !lexeme.Is(text, "."))
            {
                return false;
            }
        }
        return false;
    }

    // A name just inside an attribute's '[' ("[Color]", "[Range(0, 1)]"), not an index ("a[i]").
    private static bool IsAttribute(string text, List<Lexeme> lexemes, int i)
    {
        int open = i - 1;
        while (open >= 0 && lexemes[open].Kind == LexemeKind.Comment)
        {
            --open;
        }
        return open >= 0 && lexemes[open].Is(text, "[") && OpensAttribute(text, lexemes, open);
    }

    private static bool OpensAttribute(string text, List<Lexeme> lexemes, int bracket)
    {
        if (Previous(lexemes, bracket) is not { } before)
        {
            return true;
        }
        return before.Kind == LexemeKind.Punctuation && before.Text(text) is ";" or "{" or "}" or "]";
    }

    // A square before each float3(r, g, b) or float4(r, g, b, a) of plain numbers from 0 to 1: a linear color.
    private static List<CodeInlay> Inlays(string text, List<Lexeme> lexemes)
    {
        List<CodeInlay> inlays = [];
        for (int i = 0; i + 1 < lexemes.Count; ++i)
        {
            if (lexemes[i].Kind != LexemeKind.Identifier || lexemes[i].Text(text) is not ("float3" or "float4") ||
                !lexemes[i + 1].Is(text, "("))
            {
                continue;
            }
            int count = lexemes[i].Text(text)[^1] - '0';
            List<float> values = [];
            bool suffixed = true;
            int at = i + 2;
            while (at < lexemes.Count && lexemes[at].Kind == LexemeKind.Number && values.Count < count)
            {
                string written = lexemes[at].Text(text);
                suffixed &= written.EndsWith('f') || written.EndsWith('F');
                if (!float.TryParse(written.TrimEnd('f', 'F', 'h', 'H'), NumberStyles.Float, CultureInfo.InvariantCulture, out float value) ||
                    value is < 0 or > 1)
                {
                    break;
                }
                values.Add(value);
                ++at;
                if (at < lexemes.Count && lexemes[at].Is(text, ",") && values.Count < count)
                {
                    ++at;
                }
            }
            if (values.Count != count || at >= lexemes.Count || !lexemes[at].Is(text, ")"))
            {
                continue;
            }
            int start = lexemes[i].Start, length = lexemes[at].Start + 1 - start;
            Vector4 linear = new(values[0], values[1], values[2], count == 4 ? values[3] : 1);
            Vector4 srgba = PropertyFields.Srgb(linear);
            bool alpha = count == 4, f = suffixed;
            inlays.Add(new CodeInlay(start, srgba, $"{text.Substring(start, length)}: a linear color (click to pick)",
                (editor, rect) => editor.PickColor(start, length, srgba, rect, color => Written(color, alpha, f), alpha)));
        }
        return inlays;
    }

    // A picked color as the text writes it: linear numbers, with an 'f' after each if they had one.
    private static string Written(Vector4 srgba, bool alpha, bool suffixed)
    {
        Vector4 linear = PropertyFields.Linear(srgba);
        string Number(float value) => value.ToString("0.###", CultureInfo.InvariantCulture) + (suffixed ? "f" : "");
        return alpha
            ? $"float4({Number(linear.X)}, {Number(linear.Y)}, {Number(linear.Z)}, {Number(linear.W)})"
            : $"float3({Number(linear.X)}, {Number(linear.Y)}, {Number(linear.Z)})";
    }

    // -----------------------------------------------------------------------
    // Completion
    // -----------------------------------------------------------------------

    public CodeCompletion? Complete(string text, int caret, bool asked)
    {
        List<Lexeme> lexemes = Lex(text);
        if (lexemes.Any(lexeme => Encloses(text, lexeme, caret)))
        {
            return null; // in a comment, a string, or a preprocessor line
        }
        int start = caret, end = caret;
        while (start > 0 && IsWord(text[start - 1]))
        {
            --start;
        }
        while (end < text.Length && IsWord(text[end]))
        {
            ++end;
        }
        if (start < caret && char.IsAsciiDigit(text[start]))
        {
            return null; // a number
        }
        if (ImportAt(text, caret) is { } import)
        {
            return import;
        }
        int before = start - 1;
        while (before >= 0 && text[before] is ' ' or '\t')
        {
            --before;
        }
        Declarations own = Declare(text, lexemes);
        if (before >= 0 && text[before] == '.')
        {
            return before > 0 && (IsWord(text[before - 1]) || text[before - 1] is ')' or ']') &&
                   !char.IsAsciiDigit(text[ExpressionStart(text, before)]) &&
                   MembersOf(text, lexemes, own, before, caret) is { Count: > 0 } members
                ? new CodeCompletion(start, end - start, members)
                : null;
        }
        if (before >= 0 && text[before] == '[' && AttributeOpensAt(text, lexemes, before))
        {
            return new CodeCompletion(start, end - start, [.. Attributes.Select(name => new CodeChoice(name, name, "attribute"))]);
        }
        if (!asked && (caret - start < 2 || Declaring(text, lexemes, start)))
        {
            return null;
        }
        return new CodeCompletion(start, end - start, Everything(own, caret));
    }

    // Whether the caret is inside a lexeme that takes no completion.
    private static bool Encloses(string text, Lexeme lexeme, int caret)
    {
        if (lexeme.Kind is not (LexemeKind.Comment or LexemeKind.String or LexemeKind.Preprocessor) ||
            caret <= lexeme.Start || caret > lexeme.End)
        {
            return false;
        }
        if (caret < lexeme.End)
        {
            return true;
        }
        // At its end: inside unless it's closed there.
        string written = lexeme.Text(text);
        return lexeme.Kind switch
        {
            LexemeKind.String => written.Length < 2 || written[^1] != written[0],
            LexemeKind.Comment => !written.StartsWith("/*", StringComparison.Ordinal) || written.Length < 4 || !written.EndsWith("*/", StringComparison.Ordinal),
            _ => true,
        };
    }

    // After "import": the modules there are, the dotted name being written replaced.
    private CodeCompletion? ImportAt(string text, int caret)
    {
        int line = text.LastIndexOf('\n', Math.Max(caret - 1, 0)) + 1;
        if (caret > 0 && text[caret - 1] == '\n')
        {
            line = caret;
        }
        string head = text[line..caret].TrimStart();
        string? rest = head.StartsWith("import ", StringComparison.Ordinal) ? head["import ".Length..]
            : head.StartsWith("__exported import ", StringComparison.Ordinal) ? head["__exported import ".Length..]
            : null;
        if (rest is null || rest.Any(c => !IsWord(c) && c is not ('.' or ' ')))
        {
            return null;
        }
        int start = caret, end = caret;
        while (start > line && (IsWord(text[start - 1]) || text[start - 1] == '.'))
        {
            --start;
        }
        while (end < text.Length && (IsWord(text[end]) || text[end] == '.'))
        {
            ++end;
        }
        return new CodeCompletion(start, end - start, [.. ModuleNames().Select(name => new CodeChoice(name.Name, name.Name, name.Where))]);
    }

    // Typing a name after a type: a new name being declared, which no list helps with.
    private static bool Declaring(string text, List<Lexeme> lexemes, int start)
    {
        Lexeme? previous = lexemes.LastOrDefault(lexeme => lexeme.End <= start && lexeme.Kind != LexemeKind.Comment);
        if (previous is not { Kind: LexemeKind.Identifier } found)
        {
            return false;
        }
        string word = found.Text(text);
        return word is "struct" or "interface" or "enum" or "typealias" or "let" or "var" or "namespace" or "func" ||
               !LeadIns.Contains(word) && !Keywords.Contains(word);
    }

    private static bool AttributeOpensAt(string text, List<Lexeme> lexemes, int bracket)
    {
        int index = lexemes.FindIndex(lexeme => lexeme.Start == bracket);
        return index >= 0 && OpensAttribute(text, lexemes, index);
    }

    // Everything a name can be here: the language's words, the file's names, and the imports' public ones.
    private List<CodeChoice> Everything(Declarations own, int caret)
    {
        List<CodeChoice> choices = [];
        HashSet<string> seen = [];
        void Add(string name, string detail)
        {
            if (seen.Add(name))
            {
                choices.Add(new CodeChoice(name, name, detail));
            }
        }
        // The members of the type being written, inside its methods.
        if (own.TypeAround(caret) is { } enclosing)
        {
            foreach (Member member in enclosing.Members)
            {
                Add(member.Name, member.Detail);
            }
        }
        foreach (Member global in own.Globals)
        {
            Add(global.Name, global.Detail);
        }
        foreach (TypeDeclaration type in own.Types.Values)
        {
            Add(type.Name, type.Detail);
        }
        foreach (Declarations module in Imported(own))
        {
            foreach (TypeDeclaration type in module.Types.Values.Where(type => type.IsPublic || !module.UsesAccess))
            {
                Add(type.Name, $"{type.Detail} ({module.Name})");
            }
            foreach (Member global in module.Globals.Where(global => global.IsPublic || !module.UsesAccess))
            {
                Add(global.Name, $"{global.Detail} ({module.Name})");
            }
        }
        foreach (string type in BuiltInTypes.Order(StringComparer.Ordinal))
        {
            Add(type, "type");
        }
        foreach (string function in Intrinsics)
        {
            Add(function, "function");
        }
        foreach (string keyword in Keywords.Order(StringComparer.Ordinal))
        {
            Add(keyword, "keyword");
        }
        return choices;
    }

    // The members of what's before the '.' at dot: a name's declared type, followed through members and calls.
    private List<CodeChoice>? MembersOf(string text, List<Lexeme> lexemes, Declarations own, int dot, int caret)
    {
        List<string> chain = [];
        int at = dot;
        while (true)
        {
            int end = at;
            if (end > 0 && text[end - 1] is ')' or ']')
            {
                end = Matching(text, end - 1);
                if (end < 0)
                {
                    return null;
                }
            }
            int start = end;
            while (start > 0 && IsWord(text[start - 1]))
            {
                --start;
            }
            if (start == end)
            {
                return null;
            }
            chain.Insert(0, text[start..end]);
            if (start > 0 && text[start - 1] == '.')
            {
                at = start - 1;
                continue;
            }
            break;
        }
        List<Declarations> modules = Imported(own);
        string? type = FindType(chain[0], own, modules) is not null ? chain[0]
            : DeclaredType(text, lexemes, chain[0], caret) ?? GlobalType(chain[0], own, modules);
        for (int i = 1; i < chain.Count && type is not null; ++i)
        {
            type = FindType(type, own, modules)?.Members.FirstOrDefault(member => member.Name == chain[i])?.Type;
        }
        if (type is null)
        {
            return null;
        }
        if (Swizzles(type) is { } swizzles)
        {
            return swizzles;
        }
        if (FindType(type, own, modules) is not { } found)
        {
            return null;
        }
        bool local = own.Types.ContainsValue(found);
        return [.. found.Members.Where(member => local || member.IsPublic || !found.Module!.UsesAccess)
            .Select(member => new CodeChoice(member.Name, member.Name, member.Detail))];
    }

    // Where an expression ending just before dot starts (to tell "1." from "a.").
    private static int ExpressionStart(string text, int dot)
    {
        int start = dot;
        while (start > 0 && IsWord(text[start - 1]))
        {
            --start;
        }
        return Math.Min(start, text.Length - 1);
    }

    // The '(' or '[' matching the ')' or ']' at close; -1 if none.
    private static int Matching(string text, int close)
    {
        char closing = text[close], opening = closing == ')' ? '(' : '[';
        int depth = 0;
        for (int i = close; i >= 0; --i)
        {
            if (text[i] == closing)
            {
                ++depth;
            }
            else if (text[i] == opening && --depth == 0)
            {
                return i;
            }
        }
        return -1;
    }

    // The type a name was last declared as before the caret ("SurfaceInput input", "float4 tint = …"), else anywhere.
    private static string? DeclaredType(string text, List<Lexeme> lexemes, string name, int caret)
    {
        string? found = null;
        for (int i = 1; i < lexemes.Count; ++i)
        {
            if (lexemes[i].Kind != LexemeKind.Identifier || lexemes[i].Text(text) != name ||
                (Next(lexemes, i) is { } next && next.Is(text, "(")))
            {
                continue;
            }
            string? type = TypeBefore(text, lexemes, i);
            if (type is null)
            {
                continue;
            }
            if (lexemes[i].Start >= caret && found is not null)
            {
                break;
            }
            found = type;
        }
        return found;
    }

    // The type written just before the name at index: "T name", "T<A> name" (a buffer's element type), "T[] name".
    private static string? TypeBefore(string text, List<Lexeme> lexemes, int index)
    {
        int i = index - 1;
        while (i >= 0 && lexemes[i].Kind == LexemeKind.Comment)
        {
            --i;
        }
        if (i < 0)
        {
            return null;
        }
        if (lexemes[i].Is(text, ">"))
        {
            // Generic: ConstantBuffer<T> or StructuredBuffer<T> stand for T's members.
            int open = i;
            while (open >= 0 && !lexemes[open].Is(text, "<"))
            {
                --open;
            }
            if (open < 1 || lexemes[open - 1].Kind != LexemeKind.Identifier || open + 1 >= i)
            {
                return null;
            }
            return lexemes[open + 1].Text(text);
        }
        if (lexemes[i].Kind != LexemeKind.Identifier)
        {
            return null;
        }
        string word = lexemes[i].Text(text);
        return Keywords.Contains(word) || LeadIns.Contains(word) ? null : word;
    }

    // A global or imported variable's type.
    private static string? GlobalType(string name, Declarations own, List<Declarations> modules) =>
        own.Globals.Concat(modules.SelectMany(module => module.Globals)).FirstOrDefault(global => global.Name == name && !global.IsMethod)?.Type;

    private static TypeDeclaration? FindType(string name, Declarations own, List<Declarations> modules)
    {
        for (int depth = 0; depth < 8; ++depth)
        {
            TypeDeclaration? found = own.Types.GetValueOrDefault(name) ??
                                     modules.Select(module => module.Types.GetValueOrDefault(name)).FirstOrDefault(type => type is not null);
            if (found?.Alias is not { } alias)
            {
                return found;
            }
            name = alias;
        }
        return null;
    }

    // A vector's components: x, y, z, w and r, g, b, a, as many as it has, and the usual groups.
    private static List<CodeChoice>? Swizzles(string type)
    {
        int count = Scalars.Any(scalar => type.Length == scalar.Length + 1 && type.StartsWith(scalar, StringComparison.Ordinal))
            ? type[^1] - '0'
            : 0;
        if (count is < 2 or > 4)
        {
            return null;
        }
        string scalar = type[..^1];
        List<CodeChoice> choices = [];
        foreach (string set in new[] { "xyzw", "rgba" })
        {
            for (int i = 0; i < count; ++i)
            {
                choices.Add(new CodeChoice(set[i].ToString(), set[i].ToString(), scalar));
            }
            for (int n = 2; n <= count; ++n)
            {
                choices.Add(new CodeChoice(set[..n], set[..n], scalar + n));
            }
        }
        return choices;
    }

    // -----------------------------------------------------------------------
    // Modules
    // -----------------------------------------------------------------------

    // The modules there are to import: Crucible's library, the project's (by their path in Assets), and the file's
    // neighbours (by name).
    private List<(string Name, string Where)> ModuleNames()
    {
        List<(string Name, string Where)> names = [];
        void From(string? folder, string where, bool recursive)
        {
            if (folder is null || !Directory.Exists(folder))
            {
                return;
            }
            foreach (string file in Directory.EnumerateFiles(folder, "*.slang", recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly))
            {
                if (sourcePath is not null && Path.GetFullPath(file) == Path.GetFullPath(sourcePath))
                {
                    continue;
                }
                string relative = Path.ChangeExtension(Path.GetRelativePath(folder, file), null).Replace('\\', '/').Replace('/', '.');
                names.Add((relative, where));
            }
        }
        From(libraryFolder, "Crucible's library", recursive: true);
        foreach (string folder in assetsFolders)
        {
            From(folder, "Assets", recursive: true);
        }
        From(sourcePath is null ? null : Path.GetDirectoryName(sourcePath), "beside it", recursive: false);
        return [.. names.DistinctBy(name => name.Name).OrderBy(name => name.Name, StringComparer.Ordinal)];
    }

    // The modules the file imports, and those they import with __exported.
    private List<Declarations> Imported(Declarations own)
    {
        List<Declarations> found = [];
        HashSet<string> seen = [];
        Queue<string> names = new(own.Imports.Select(import => import.Name));
        while (names.TryDequeue(out string? name))
        {
            if (!seen.Add(name) || ModuleFile(name) is not { } file || ReadModule(name, file) is not { } module)
            {
                continue;
            }
            found.Add(module);
            foreach ((string inner, bool exported) in module.Imports)
            {
                if (exported)
                {
                    names.Enqueue(inner);
                }
            }
        }
        return found;
    }

    private string? ModuleFile(string name)
    {
        string relative = name.Replace('.', Path.DirectorySeparatorChar) + ".slang";
        foreach (string? folder in (string?[])[sourcePath is null ? null : Path.GetDirectoryName(sourcePath), .. assetsFolders, libraryFolder])
        {
            if (folder is not null && File.Exists(Path.Combine(folder, relative)))
            {
                return Path.Combine(folder, relative);
            }
        }
        return null;
    }

    // A module's declarations, read again only when its file changes.
    private static Declarations? ReadModule(string name, string file)
    {
        try
        {
            DateTime written = File.GetLastWriteTimeUtc(file);
            lock (ModulesLock)
            {
                if (Modules.TryGetValue(file, out var cached) && cached.Written == written)
                {
                    return cached.Read;
                }
            }
            string text = File.ReadAllText(file);
            Declarations read = Declare(text, Lex(text));
            read.Name = name;
            lock (ModulesLock)
            {
                Modules[file] = (written, read);
            }
            return read;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // -----------------------------------------------------------------------
    // Declarations: types, their members, globals, imports
    // -----------------------------------------------------------------------

    /// <summary>A field or method of a type, or a global variable or function.</summary>
    internal sealed record Member(string Name, string Type, string Detail, bool IsMethod, bool IsPublic);

    /// <summary>A struct, interface, enum, or type alias, and where its body is.</summary>
    internal sealed class TypeDeclaration(string name, string detail, bool isPublic)
    {
        public string Name { get; } = name;
        public string Detail { get; } = detail;
        public bool IsPublic { get; } = isPublic;
        public string? Alias { get; init; }
        public List<Member> Members { get; } = [];
        public int BodyStart { get; set; } = -1;
        public int BodyEnd { get; set; } = -1;
        public Declarations? Module { get; set; }
    }

    /// <summary>What a file declares at its top level and in its types.</summary>
    internal sealed class Declarations
    {
        public string Name { get; set; } = "";
        public Dictionary<string, TypeDeclaration> Types { get; } = [];
        public List<Member> Globals { get; } = [];
        public List<(string Name, bool Exported)> Imports { get; } = [];
        /// <summary>It writes "public": what isn't public stays inside it.</summary>
        public bool UsesAccess { get; set; }

        public TypeDeclaration? TypeAround(int index) =>
            Types.Values.Where(type => type.BodyStart < index && index <= type.BodyEnd).MinBy(type => type.BodyEnd - type.BodyStart);
    }

    private static readonly HashSet<string> Modifiers =
    [
        "public", "private", "internal", "static", "const", "uniform", "groupshared", "inline", "extern", "export",
        "mutating", "precise", "nointerpolation", "in", "out", "inout",
    ];

    // Reads the declarations at the top level, in namespaces, and in types' bodies; functions' bodies are skipped.
    internal static Declarations Declare(string text, List<Lexeme> all)
    {
        Declarations declarations = new();
        List<Lexeme> lexemes = [.. all.Where(lexeme => lexeme.Kind is not (LexemeKind.Comment or LexemeKind.Preprocessor))];
        // What each open brace is: a type's body, a namespace (read like the top level), or anything else.
        Stack<(TypeDeclaration? Type, bool Reads)> scopes = new();
        TypeDeclaration? pending = null;
        bool pendingNamespace = false;
        bool atStart = true;
        for (int i = 0; i < lexemes.Count; ++i)
        {
            Lexeme lexeme = lexemes[i];
            bool reads = scopes.Count == 0 || scopes.Peek().Reads;
            if (lexeme.Is(text, "{"))
            {
                if (pending is not null)
                {
                    pending.BodyStart = lexeme.Start;
                }
                scopes.Push((pending, pending is not null || (pendingNamespace && reads)));
                pending = null;
                pendingNamespace = false;
                atStart = true;
                continue;
            }
            if (lexeme.Is(text, "}"))
            {
                if (scopes.Count > 0 && scopes.Pop().Type is { } closed)
                {
                    closed.BodyEnd = lexeme.Start;
                }
                atStart = true;
                continue;
            }
            if (lexeme.Is(text, ";"))
            {
                pending = null;
                atStart = true;
                continue;
            }
            if (!atStart || !reads)
            {
                continue;
            }
            atStart = false;
            TypeDeclaration? inType = scopes.Count > 0 ? scopes.Peek().Type : null;
            i = Statement(text, lexemes, i, declarations, inType, ref pending, ref pendingNamespace) - 1;
        }
        foreach (TypeDeclaration type in declarations.Types.Values)
        {
            type.Module = declarations;
            if (type.BodyEnd < 0 && type.BodyStart >= 0)
            {
                type.BodyEnd = text.Length; // still being written
            }
        }
        return declarations;
    }

    // One declaration from index: returns where scanning goes on (at a '{', ';' or the token after what was read).
    private static int Statement(string text, List<Lexeme> lexemes, int i, Declarations declarations, TypeDeclaration? inType,
        ref TypeDeclaration? pending, ref bool pendingNamespace)
    {
        bool isPublic = false, exported = false;
        while (i < lexemes.Count)
        {
            if (lexemes[i].Is(text, "["))
            {
                i = SkipBalanced(text, lexemes, i, "[", "]");
                continue;
            }
            string word = lexemes[i].Kind == LexemeKind.Identifier ? lexemes[i].Text(text) : "";
            if (word == "public")
            {
                isPublic = true;
                declarations.UsesAccess = true;
            }
            else if (word == "__exported")
            {
                exported = true;
            }
            else if (!Modifiers.Contains(word))
            {
                break;
            }
            ++i;
        }
        if (i >= lexemes.Count || lexemes[i].Kind != LexemeKind.Identifier)
        {
            return Math.Min(i, lexemes.Count);
        }
        string first = lexemes[i].Text(text);
        if (first == "import")
        {
            StringBuilder name = new();
            int at = i + 1;
            while (at < lexemes.Count && (lexemes[at].Kind == LexemeKind.Identifier || lexemes[at].Is(text, ".")))
            {
                name.Append(lexemes[at].Text(text));
                ++at;
            }
            if (name.Length > 0)
            {
                declarations.Imports.Add((name.ToString(), exported));
            }
            return at;
        }
        if (first == "namespace")
        {
            pendingNamespace = true;
            return i + 1;
        }
        if (first is "struct" or "interface" or "enum" or "class")
        {
            if (i + 1 < lexemes.Count && lexemes[i + 1].Kind == LexemeKind.Identifier)
            {
                string name = lexemes[i + 1].Text(text);
                TypeDeclaration declared = new(name, first == "class" ? "struct" : first, isPublic);
                Register(declarations, inType, declared, isPublic);
                pending = declared;
                if (first == "enum")
                {
                    pending = null; // its values aren't read as members
                }
            }
            return i + 2;
        }
        if (first is "typealias" or "typedef")
        {
            if (first == "typealias" && i + 3 < lexemes.Count && lexemes[i + 1].Kind == LexemeKind.Identifier && lexemes[i + 2].Is(text, "="))
            {
                string name = lexemes[i + 1].Text(text), target = lexemes[i + 3].Text(text);
                Register(declarations, inType, new TypeDeclaration(name, "type " + target, isPublic) { Alias = target }, isPublic);
            }
            return i + 1;
        }
        if (first is "extension" or "__generic" or "cbuffer" || Keywords.Contains(first) && !BuiltInTypes.Contains(first))
        {
            return i + 1;
        }
        // "Type name(" or "Type name =", "Type name;", "Type name :", "Type name[": the type may be generic.
        int typeEnd = i + 1;
        if (typeEnd < lexemes.Count && lexemes[typeEnd].Is(text, "<"))
        {
            typeEnd = SkipBalanced(text, lexemes, typeEnd, "<", ">");
        }
        if (typeEnd >= lexemes.Count || lexemes[typeEnd].Kind != LexemeKind.Identifier)
        {
            return typeEnd;
        }
        string type = text[lexemes[i].Start..lexemes[typeEnd - 1].End];
        string member = lexemes[typeEnd].Text(text);
        string shownType = type;
        if (i + 1 < typeEnd && lexemes[i + 1].Is(text, "<") && first is "ConstantBuffer" or "ParameterBlock" or "StructuredBuffer" or "RWStructuredBuffer")
        {
            type = lexemes[i + 2].Text(text); // stands for its element's members
        }
        int after = typeEnd + 1;
        bool method = after < lexemes.Count && lexemes[after].Is(text, "(");
        string detail = shownType;
        if (method)
        {
            int close = SkipBalanced(text, lexemes, after, "(", ")");
            string parameters = string.Join(' ', text[(lexemes[after].Start + 1)..lexemes[close - 1].Start]
                .Split((char[])[' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
            detail = $"{shownType} {member}({parameters})";
            after = close;
        }
        Member read = new(member, type, detail, method, isPublic);
        if (inType is not null)
        {
            inType.Members.Add(read);
        }
        else
        {
            declarations.Globals.Add(read);
        }
        return after;
    }

    private static void Register(Declarations declarations, TypeDeclaration? inType, TypeDeclaration type, bool isPublic)
    {
        declarations.Types.TryAdd(type.Name, type);
        // A nested type alias ("typealias Shading = …") is a member too.
        inType?.Members.Add(new Member(type.Name, type.Alias ?? type.Name, type.Detail, false, isPublic));
    }

    // The index after the bracket matching the one at index (or the end).
    private static int SkipBalanced(string text, List<Lexeme> lexemes, int index, string open, string close)
    {
        int depth = 0;
        for (int i = index; i < lexemes.Count; ++i)
        {
            if (lexemes[i].Is(text, open))
            {
                ++depth;
            }
            else if (lexemes[i].Is(text, close) && --depth == 0)
            {
                return i + 1;
            }
            else if (open != "{" && lexemes[i].Is(text, ";"))
            {
                return i; // not closed: stop at the statement's end
            }
        }
        return lexemes.Count;
    }

    // -----------------------------------------------------------------------
    // Lexing
    // -----------------------------------------------------------------------

    internal enum LexemeKind
    {
        Comment,
        String,
        Number,
        Identifier,
        Preprocessor,
        Punctuation,
    }

    internal readonly record struct Lexeme(int Start, int Length, LexemeKind Kind)
    {
        public int End => Start + Length;

        public string Text(string text) => text.Substring(Start, Length);

        public bool Is(string text, string punctuation) =>
            Kind == LexemeKind.Punctuation && Length == punctuation.Length && string.CompareOrdinal(text, Start, punctuation, 0, Length) == 0;
    }

    internal static List<Lexeme> Lex(string text)
    {
        List<Lexeme> lexemes = [];
        bool lineStart = true;
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (c == '\n')
            {
                lineStart = true;
                ++i;
                continue;
            }
            if (char.IsWhiteSpace(c))
            {
                ++i;
                continue;
            }
            int start = i;
            LexemeKind kind;
            if (c == '#' && lineStart)
            {
                // To the line's end, through backslash continuations.
                while (i < text.Length && (text[i] != '\n' || text[i - 1] == '\\'))
                {
                    ++i;
                }
                kind = LexemeKind.Preprocessor;
            }
            else if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                while (i < text.Length && text[i] != '\n')
                {
                    ++i;
                }
                kind = LexemeKind.Comment;
            }
            else if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
            {
                int close = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = close < 0 ? text.Length : close + 2;
                kind = LexemeKind.Comment;
            }
            else if (c is '"' or '\'')
            {
                // To its closing quote, or the line's end if it isn't closed.
                ++i;
                while (i < text.Length && text[i] != c && text[i] != '\n')
                {
                    i += text[i] == '\\' && i + 1 < text.Length && text[i + 1] != '\n' ? 2 : 1;
                }
                if (i < text.Length && text[i] == c)
                {
                    ++i;
                }
                kind = LexemeKind.String;
            }
            else if (char.IsAsciiDigit(c) || (c == '.' && i + 1 < text.Length && char.IsAsciiDigit(text[i + 1])))
            {
                bool hex = c == '0' && i + 1 < text.Length && text[i + 1] is 'x' or 'X';
                ++i;
                while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] is '.' or '_' ||
                                           (!hex && text[i] is '+' or '-' && text[i - 1] is 'e' or 'E')))
                {
                    ++i;
                }
                kind = LexemeKind.Number;
            }
            else if (IsWord(c))
            {
                while (i < text.Length && IsWord(text[i]))
                {
                    ++i;
                }
                kind = LexemeKind.Identifier;
            }
            else
            {
                ++i;
                kind = LexemeKind.Punctuation;
            }
            lineStart = false;
            lexemes.Add(new Lexeme(start, i - start, kind));
        }
        return lexemes;
    }

    private static bool IsWord(char c) => char.IsAsciiLetterOrDigit(c) || c == '_';

    private static Lexeme? Next(List<Lexeme> lexemes, int i)
    {
        for (int at = i + 1; at < lexemes.Count; ++at)
        {
            if (lexemes[at].Kind != LexemeKind.Comment)
            {
                return lexemes[at];
            }
        }
        return null;
    }

    private static Lexeme? Previous(List<Lexeme> lexemes, int i)
    {
        for (int at = i - 1; at >= 0; --at)
        {
            if (lexemes[at].Kind != LexemeKind.Comment)
            {
                return lexemes[at];
            }
        }
        return null;
    }

    private static HashSet<string> BuildTypes()
    {
        HashSet<string> types = [.. Objects];
        foreach (string scalar in Scalars)
        {
            types.Add(scalar);
            for (int n = 2; n <= 4; ++n)
            {
                types.Add(scalar + n);
                for (int m = 2; m <= 4; ++m)
                {
                    types.Add($"{scalar}{n}x{m}");
                }
            }
        }
        return types;
    }
}
