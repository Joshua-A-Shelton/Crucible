using System.Drawing;
using System.Numerics;

namespace Crucible.Editor;

/// <summary>
/// What a text asset's language knows about its text, for a
/// <see cref="CodeEditor"/> (ADR 0176): the tokens to color, the inline
/// editors and notes to show, and what can be typed at the caret. The theme
/// editor's is <see cref="ThemeLanguage"/>, shaders' <see cref="SlangLanguage"/>.
/// </summary>
internal interface ICodeLanguage
{
    /// <summary>The text's tokens, inline editors, and notes; read again after every change.</summary>
    CodeReading Read(string text);

    /// <summary>
    /// What can be typed at <paramref name="caret"/>, or null for nothing.
    /// <paramref name="asked"/>: Ctrl+Space; otherwise it was just typed,
    /// and a language offers only where a list helps.
    /// </summary>
    CodeCompletion? Complete(string text, int caret, bool asked);
}

/// <summary>
/// A kind of token, colored by the editor theme's <c>code-&lt;kind&gt;</c>
/// token (<c>code-comment</c>, <c>code-string</c>, …); text with no kind
/// keeps the text color.
/// </summary>
internal enum CodeTokenKind
{
    Comment,
    String,
    Number,
    Keyword,
    Property,
    Punctuation,
    /// <summary>A name standing for a value elsewhere: a theme's <c>@token</c>.</summary>
    Reference,
    /// <summary>A theme's selector.</summary>
    Selector,
    Type,
    Function,
    Preprocessor,
}

/// <summary>Part of the text that's a token of a kind; a reading's are in order and don't overlap.</summary>
internal readonly record struct CodeToken(int Start, int Length, CodeTokenKind Kind);

/// <summary>
/// An inline editor (ADR 0176): a square of <see cref="Color"/> in the text
/// before the character at <see cref="Index"/>, the text after it moved
/// aside, that a click acts on.
/// </summary>
/// <param name="Index">The character it sits before.</param>
/// <param name="Color">The color shown, sRGB with straight alpha.</param>
/// <param name="ToolTip">What it says when pointed at.</param>
/// <param name="Clicked">It was clicked: given the editor, and the square's rectangle in the root's units.</param>
internal sealed record CodeInlay(int Index, Vector4 Color, string ToolTip, Action<CodeEditor, RectangleF> Clicked);

/// <summary>A note after a line's end (a font's file name for its GUID) that a click acts on.</summary>
/// <param name="Line">The 0-based line it follows.</param>
/// <param name="Clicked">It was clicked: given the editor, and its rectangle in the root's units.</param>
internal sealed record CodeHint(int Line, string Text, string ToolTip, Action<CodeEditor, RectangleF> Clicked);

/// <summary>What a language read in the text.</summary>
internal sealed record CodeReading(IReadOnlyList<CodeToken> Tokens, IReadOnlyList<CodeInlay> Inlays, IReadOnlyList<CodeHint> Hints)
{
    public static readonly CodeReading Empty = new([], [], []);
}

/// <summary>
/// What can be typed at the caret: the word from <see cref="Start"/>,
/// <see cref="Length"/> long, is what a choice replaces; what's typed of it
/// (up to the caret) filters the choices.
/// </summary>
internal sealed record CodeCompletion(int Start, int Length, IReadOnlyList<CodeChoice> Choices);

/// <summary>One completion: shown as <see cref="Label"/> with <see cref="Detail"/> beside it; <see cref="Insert"/> is written.</summary>
internal sealed record CodeChoice(string Label, string Insert, string Detail);
