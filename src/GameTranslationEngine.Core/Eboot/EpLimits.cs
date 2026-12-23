using System.Text;
using GameTranslationEngine.Core.Editing;
using GameTranslationEngine.Core.GameData;
using GameTranslationEngine.Core.Text;

namespace GameTranslationEngine.Core.Eboot;

/// <summary>
/// Layout of the dialogue of Eternal Punishment (PSP, JP). The kana have a fixed 14 px advance and
/// the Portuguese cells have their own widths; the original lines reach 26 kana (364 px) and
/// five lines between two [wait].
/// </summary>
public static class EpLimits
{
    public const int Advance = 14;
    public const int MaxLineWidth = 26 * Advance;
    public const int MaxBoxLines = 5;

    public static TextLimits Dialogue() => Dialogue(LoadWidths());

    public static TextLimits Dialogue(IReadOnlyDictionary<string, int> widths) => new(MaxLineWidth, MaxBoxLines)
    {
        Measurer = text =>
        {
            var (lines, boxes) = MessageLimits.Layout(Message.Parse(text),
                rune => widths.TryGetValue(rune.ToString(), out var w) ? w : Advance, Advance);
            return new TextLayout(lines, boxes);
        },
        Unit = "px",
    };

    /// <summary>Character → advance of the Portuguese font profile (data/ep/fonts/pt-br/font.json).</summary>
    public static Dictionary<string, int> LoadWidths()
    {
        using var json = GameResources.ReadJson("ep/fonts/pt-br/font.json");
        var widths = new Dictionary<string, int>();
        foreach (var cell in json.RootElement.GetProperty("cells").EnumerateArray())
            widths[cell.GetProperty("char").GetString()!] = cell.GetProperty("width").GetInt32();
        return widths;
    }
}
