using GameTranslationEngine.Core.Editing;

namespace GameTranslationEngine.Core.Smt;

/// <summary>
/// Layout of the map scripts of Shin Megami Tensei (PS1). Message windows are a grid of 28
/// cells of 12 px; the pages ({g0}) may not have more lines than the original or the game stops.
/// </summary>
public static class SmtLimits
{
    public const int WindowWidth = 28 * 12;
    private const int GlyphWidth = 12;

    public static TextLimits Scripts() => Scripts(SmtLatinFont.Load());

    public static TextLimits Scripts(SmtLatinFont font) => new(MaxLineLength: WindowWidth)
    {
        Measurer = text => Measure(text, font),
        Unit = "px",
        BoxName = "Página",
        BoxesLikeOriginal = true,
    };

    /// <summary>Pixel widths of the lines and lines of each page; tags have no width except unknown glyphs {gXXX}.</summary>
    public static TextLayout Measure(string text, SmtLatinFont font)
    {
        var lines = new List<int>();
        var pages = new List<int>();
        var line = 0;
        var pageLines = 1;
        var previousTag = "";
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\r') continue;
            if (c == '\n') { lines.Add(line); line = 0; pageLines++; previousTag = ""; continue; }
            var end = c is '[' or '{' ? text.IndexOf(c == '[' ? ']' : '}', i) : -1;
            if (end > i + 1 && text[i + 1] is 'c' or 'g')
            {
                var tag = text[i..(end + 1)];
                if (tag == "{g0}" && previousTag != "[c816]")
                {
                    lines.Add(line); pages.Add(pageLines);
                    line = 0; pageLines = 1;
                }
                else if (tag[0] == '{' && tag != "{g0}") line += GlyphWidth;
                previousTag = tag;
                i = end;
                continue;
            }
            previousTag = "";
            var unit = char.IsHighSurrogate(c) && i + 1 < text.Length ? text.Substring(i, 2) : c.ToString();
            i += unit.Length - 1;
            line += font.Chars.TryGetValue(unit, out var token) && font.Advances.TryGetValue(token, out var advance) ? advance : GlyphWidth;
        }
        lines.Add(line);
        pages.Add(pageLines);
        return new TextLayout(lines, pages);
    }
}
