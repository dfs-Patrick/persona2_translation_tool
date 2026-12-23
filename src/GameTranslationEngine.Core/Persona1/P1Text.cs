using System.Text;
using System.Text.RegularExpressions;

namespace GameTranslationEngine.Core.Persona1;

/// <summary>
/// Text of Persona 1 (PSP): 16-bit big-endian tokens. 0 is the space, 0x101–0x11a
/// are a–z, 0xe0–0xf9 are A–Z, a few punctuation marks have their own token and
/// 0xff03 breaks the line. Every other token is written as {hhhh} so that a
/// translation can keep it where it belongs (speaker marker, colors, waits…).
/// </summary>
public static partial class P1Text
{
    public const ushort Newline = 0xff03;

    private static readonly Dictionary<ushort, char> ToChar = Build();
    private static readonly Dictionary<char, ushort> ToToken = ToChar.ToDictionary(p => p.Value, p => p.Key);

    private static Dictionary<ushort, char> Build()
    {
        var map = new Dictionary<ushort, char>
        {
            [0] = ' ', [3] = ',', [4] = '.', [8] = '?', [9] = '!', [0x26] = '\'', [0x3c] = '-', [0x3a] = ':',
        };
        for (var i = 0; i < 10; i++) map[(ushort)(0xd0 + i)] = (char)('0' + i);
        for (var i = 0; i < 26; i++)
        {
            map[(ushort)(0x101 + i)] = (char)('a' + i);
            map[(ushort)(0xe0 + i)] = (char)('A' + i);
        }
        return map;
    }

    public static bool IsText(ushort token) => ToChar.ContainsKey(token) || token == Newline;

    public static string Decode(ReadOnlySpan<ushort> tokens)
    {
        var builder = new StringBuilder(tokens.Length);
        foreach (var token in tokens)
        {
            if (token == Newline) builder.Append('\n');
            else if (ToChar.TryGetValue(token, out var c)) builder.Append(c);
            else builder.Append('{').Append(token.ToString("x4")).Append('}');
        }
        return builder.ToString();
    }

    /// <summary>
    /// Encodes a translation. The font has no accents, so accented letters are written
    /// without them (<paramref name="folded"/> counts how many); characters the font
    /// does not have at all are an error.
    /// </summary>
    public static ushort[] Encode(string text, out int folded)
    {
        folded = 0;
        var tokens = new List<ushort>(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\r') continue;
            if (c == '\n') { tokens.Add(Newline); continue; }
            if (c == '{' && Placeholder().Match(text, i) is { Success: true, Index: var at } m && at == i)
            {
                tokens.Add(Convert.ToUInt16(m.Value[1..5], 16));
                i += m.Length - 1;
                continue;
            }
            if (!ToToken.TryGetValue(c, out var token))
            {
                var plain = Fold(c);
                if (plain == '\0' || !ToToken.TryGetValue(plain, out token))
                    throw new InvalidDataException($"O caractere \"{c}\" não existe na fonte do jogo.");
                folded++;
            }
            tokens.Add(token);
        }
        return [.. tokens];
    }

    /// <summary>The placeholders {hhhh} of a text, in order (they must survive the translation).</summary>
    public static IReadOnlyList<string> Placeholders(string text) =>
        [.. Placeholder().Matches(text).Select(m => m.Value)];

    private static char Fold(char c)
    {
        var normalized = c.ToString().Normalize(NormalizationForm.FormD);
        var first = normalized[0];
        return first < 128 && char.IsLetter(first) ? first : c switch
        {
            '“' or '”' or '"' => '\'',
            '’' or '‘' => '\'',
            '–' or '—' => '-',
            '…' => '.',
            ';' => ',',
            _ => '\0',
        };
    }

    [GeneratedRegex(@"\{[0-9a-f]{4}\}")]
    private static partial Regex Placeholder();
}
