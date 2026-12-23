using System.Text;
using GameTranslationEngine.Core.Text;

namespace GameTranslationEngine.Core.Editing;

/// <summary>How the size of a text is bounded by the game.</summary>
public enum ByteLimitMode
{
    /// <summary>The text may have any size (the script grows).</summary>
    None,
    /// <summary>Each text sits in a fixed slot: it may use only as many bytes as the original (EBOOT).</summary>
    PerMessage,
    /// <summary>The texts share a block that cannot grow: the sum may not pass the original (contact banks).</summary>
    PerFile,
}

public enum LimitKind { LineLength, BoxLines, Bytes }

/// <summary>A notice for the translator; never blocks saving.</summary>
public sealed record LimitWarning(LimitKind Kind, string Text);

/// <summary>
/// What the game allows in the messages of one file. The values for dialogue were
/// measured on the original texts (the longest line and the most lines between two
/// [wait] of the original script); they are a guide, not a rule the game enforces.
/// </summary>
public sealed record TextLimits(int? MaxLineLength = null, int? MaxBoxLines = null, ByteLimitMode Bytes = ByteLimitMode.None)
{
    /// <summary>Reads lines and boxes from the text; null uses the event-script syntax ([nl], [wait], [clear]).</summary>
    public Func<string, TextLayout?>? Measurer { get; init; }
    /// <summary>What a line length counts ("caracteres" or "px").</summary>
    public string Unit { get; init; } = "caracteres";
    /// <summary>What the game calls a group of lines ("Caixa", "Página", "Trecho").</summary>
    public string BoxName { get; init; } = "Caixa";
    /// <summary>A box may not have more lines than the same box of the original, nor may the count of boxes change.</summary>
    public bool BoxesLikeOriginal { get; init; }

    public static readonly TextLimits None = new();

    public bool HasLayout => MaxLineLength is not null || MaxBoxLines is not null;
    public bool Any => HasLayout || Bytes != ByteLimitMode.None;
}

/// <summary>Widths of the lines and line counts of the boxes of a message.</summary>
public sealed record TextLayout(IReadOnlyList<int> Lines, IReadOnlyList<int> Boxes);

/// <summary>Bytes of a file whose texts share a block that cannot grow.</summary>
public sealed record ByteBudget(int Capacity, int Used)
{
    public int Free => Capacity - Used;
    public bool IsOver => Used > Capacity;
}

/// <summary>Measures a translation against <see cref="TextLimits"/>.</summary>
public static class MessageLimits
{
    /// <summary>Width, in characters, of a player-name placeholder ([tatsuya], [suou]…).</summary>
    public const int NameWidth = 6;

    private static readonly HashSet<string> Names = new(StringComparer.Ordinal) { "tatsuya", "suou", "tatsu" };

    /// <summary>Longest line and most lines in a box, as counted by the limits (null if the text cannot be read).</summary>
    public static (int LongestLine, int MostBoxLines)? Measure(string text, TextLimits? limits = null)
    {
        if (Layout(limits ?? TextLimits.None, text) is not { } layout) return null;
        return (layout.Lines.Count == 0 ? 0 : layout.Lines.Max(), layout.Boxes.Count == 0 ? 0 : layout.Boxes.Max());
    }

    /// <summary>Line lengths and box line counts of a message. Choice lists are not dialogue and are skipped.</summary>
    internal static (List<int> Lines, List<int> Boxes) Layout(Message message, Func<Rune, int>? width = null, int rawWidth = 1, int nameWidth = NameWidth)
    {
        width ??= _ => 1;
        var lines = new List<int>();
        var boxes = new List<int>();
        var line = 0;
        var boxLines = 1;
        var inChoice = false;
        foreach (var part in message.Parts)
        {
            switch (part)
            {
                case TextPart text when !inChoice:
                    foreach (var rune in text.Text.EnumerateRunes()) line += width(rune);
                    break;
                case RawPart when !inChoice:
                    line += rawWidth;
                    break;
                case CommandPart { Name: "choice" }:
                    inChoice = true;
                    break;
                case CommandPart { Name: "end_choice" }:
                    inChoice = false;
                    break;
                case CommandPart command when !inChoice:
                    switch (command.Name)
                    {
                        case "space" or "sym": line += width(new Rune(' ')); break;
                        case "nl": lines.Add(line); line = 0; boxLines++; break;
                        case "wait" or "clear":
                            if (line > 0 || boxLines > 1) lines.Add(line);
                            if (line > 0 || boxLines > 1) boxes.Add(boxLines);
                            line = 0; boxLines = 1;
                            break;
                        default:
                            if (Names.Contains(command.Name)) line += nameWidth;
                            break;
                    }
                    break;
            }
        }
        if (line > 0) lines.Add(line);
        if (line > 0 || boxLines > 1) boxes.Add(boxLines);
        return (lines, boxes);
    }

    /// <summary>
    /// Bytes the text takes in the game: two per character, per raw code (\xHHHH), per escape
    /// and per [nl]/[space]. The terminator is not counted. Reads the TBF text form of the
    /// executable and of the contact banks.
    /// </summary>
    public static int ByteLength(string text)
    {
        var units = 0;
        for (var i = 0; i < text.Length;)
        {
            var c = text[i];
            if (c == '\\' && i + 1 < text.Length)
            {
                i += text[i + 1] is 'x' or 'X' && i + 6 <= text.Length ? 6 : 2;
                units++;
            }
            else if (c == '[' && (text.AsSpan(i).StartsWith("[nl]") || text.AsSpan(i).StartsWith("[space]")))
            {
                i = text.IndexOf(']', i) + 1;
                units++;
            }
            else if (c == '\r')
            {
                i++;
            }
            else
            {
                i += char.IsHighSurrogate(c) && i + 1 < text.Length ? 2 : 1;
                units++;
            }
        }
        return units * 2;
    }

    /// <summary>The notices for one message. An empty translation has none (the original is kept).</summary>
    public static IReadOnlyList<LimitWarning> Check(TextLimits limits, string original, string translation)
    {
        var warnings = new List<LimitWarning>();
        if (translation.Length == 0 || translation == original) return warnings;

        if (limits.Bytes == ByteLimitMode.PerMessage)
        {
            var allowed = ByteLength(original);
            var used = ByteLength(translation);
            if (used > allowed)
                warnings.Add(new LimitWarning(LimitKind.Bytes,
                    $"Somente {allowed} bytes permitidos: a tradução usa {used} ({used - allowed} a mais). O texto não será compilado."));
        }
        if (limits.HasLayout && Layout(limits, translation) is { } layout)
        {
            if (limits.MaxLineLength is { } maxLine)
                foreach (var (length, index) in layout.Lines.Select((length, index) => (length, index)).Where(l => l.length > maxLine))
                    warnings.Add(new LimitWarning(LimitKind.LineLength,
                        $"Linha {index + 1} com {length} {limits.Unit} (o limite é ~{maxLine}); pode ultrapassar a caixa."));
            if (limits.MaxBoxLines is { } maxLines)
                foreach (var (count, index) in layout.Boxes.Select((count, index) => (count, index)).Where(b => b.count > maxLines))
                    warnings.Add(new LimitWarning(LimitKind.BoxLines,
                        $"{limits.BoxName} {index + 1} com {count} linhas (o limite é {maxLines}). Divida o texto."));
        }
        if (limits.BoxesLikeOriginal && Layout(limits, translation) is { } mine && Layout(limits, original) is { } theirs)
        {
            if (mine.Boxes.Count != theirs.Boxes.Count)
                warnings.Add(new LimitWarning(LimitKind.BoxLines,
                    $"A tradução tem {mine.Boxes.Count} {limits.BoxName.ToLowerInvariant()}(s); o original tem {theirs.Boxes.Count}. O número de quebras precisa ser o mesmo."));
            for (var i = 0; i < Math.Min(mine.Boxes.Count, theirs.Boxes.Count); i++)
                if (mine.Boxes[i] > theirs.Boxes[i])
                {
                    warnings.Add(new LimitWarning(LimitKind.BoxLines,
                        $"{limits.BoxName} {i + 1} tem {mine.Boxes[i]} linha(s); o original tem {theirs.Boxes[i]}. Linhas a mais estouram a caixa e podem travar o jogo."));
                    break;
                }
        }
        return warnings;
    }

    private static TextLayout? Layout(TextLimits limits, string text)
    {
        try
        {
            if (limits.Measurer is { } measurer) return measurer(text);
            var (lines, boxes) = Layout(Message.Parse(text));
            return new TextLayout(lines, boxes);
        }
        catch (InvalidDataException)
        {
            return null; // a command still being typed
        }
    }

    /// <summary>The block shared by the texts of a file: what the original used, and what the translation uses.</summary>
    public static ByteBudget Budget(IEnumerable<(string Original, string Translation)> entries)
    {
        int capacity = 0, used = 0;
        foreach (var (original, translation) in entries)
        {
            var size = ByteLength(original);
            capacity += size;
            used += translation.Length == 0 ? size : ByteLength(translation);
        }
        return new ByteBudget(capacity, used);
    }

    /// <summary>Short text for the card of a message: "bytes: 14 de 16" when the size is bounded.</summary>
    public static string? ByteInfo(TextLimits limits, string original, string translation)
    {
        if (limits.Bytes == ByteLimitMode.None) return null;
        var size = ByteLength(original);
        var used = translation.Length == 0 ? size : ByteLength(translation);
        return limits.Bytes == ByteLimitMode.PerMessage
            ? $"bytes: {used} de {size} permitidos"
            : $"bytes: {used} (original {size})";
    }
}
