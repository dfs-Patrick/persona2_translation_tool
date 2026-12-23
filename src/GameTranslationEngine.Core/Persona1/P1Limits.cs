using System.Text.RegularExpressions;
using GameTranslationEngine.Core.Editing;

namespace GameTranslationEngine.Core.Persona1;

/// <summary>
/// Layout of the event dialogue of Persona 1. The values were measured on the original
/// texts: lines of up to 44 letters and three lines between two speaker/wait markers.
/// The negotiation texts (talk) have long lines the game wraps by itself, so they have no limit.
/// </summary>
public static partial class P1Limits
{
    public const int MaxLineLength = 44;
    public const int MaxBoxLines = 3;

    /// <summary>Markers that end a box of dialogue: speaker change, wait, clear.</summary>
    private static readonly HashSet<string> BoxBreaks = new(StringComparer.Ordinal) { "{ff04}", "{ffef}", "{ff02}" };

    public static readonly TextLimits Events = new(MaxLineLength, MaxBoxLines)
    {
        Measurer = Measure,
        BoxName = "Trecho",
    };

    /// <summary>Widths of the lines (placeholders not counted) and lines of each box.</summary>
    public static TextLayout Measure(string text)
    {
        var lines = new List<int>();
        var boxes = new List<int>();
        var line = 0;
        var boxLines = 1;
        var any = false;
        void EndBox()
        {
            if (any) { lines.Add(line); boxes.Add(boxLines); }
            line = 0; boxLines = 1; any = false;
        }
        var position = 0;
        foreach (Match marker in Placeholder().Matches(text))
        {
            Plain(text[position..marker.Index]);
            position = marker.Index + marker.Length;
            if (BoxBreaks.Contains(marker.Value)) EndBox();
        }
        Plain(text[position..]);
        EndBox();
        return new TextLayout(lines, boxes);

        void Plain(string run)
        {
            foreach (var c in run)
            {
                if (c == '\r') continue;
                if (c == '\n') { lines.Add(line); line = 0; boxLines++; any = true; }
                else { line++; any = true; }
            }
        }
    }

    [GeneratedRegex(@"\{[0-9a-f]{4}\}")]
    private static partial Regex Placeholder();
}
