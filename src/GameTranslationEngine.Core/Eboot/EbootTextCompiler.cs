using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using GameTranslationEngine.Core.Build;
using GameTranslationEngine.Core.Fonts;
using GameTranslationEngine.Core.GameData;
using GameTranslationEngine.Core.Tbf;

namespace GameTranslationEngine.Core.Eboot;

/// <summary>
/// Texts that live inside the executable (menus, items, names) of the US Innocent Sin.
/// Each entry is a fixed slot of 16-bit glyph codes closed by 0xFFFF; a translation has
/// to fit the slot. The slots are listed in <c>is/eboot_text_slots.json</c>.
/// </summary>
internal static partial class EbootTextCompiler
{
    /// <summary>A change to the executable, with the bytes it replaces so it can be checked.</summary>
    internal sealed record Edit(int Offset, byte[] Before, byte[] After, string File, string Key)
    {
        public bool Apply(byte[] elf)
        {
            var span = elf.AsSpan(Offset, Before.Length);
            if (!span.SequenceEqual(Before)) return false;
            After.CopyTo(span);
            return true;
        }

        public bool IsIn(byte[] elf) =>
            Offset <= elf.Length - After.Length && elf.AsSpan(Offset, After.Length).SequenceEqual(After);
    }

    /// <summary>"Original directory" of the TBFs of the executable.</summary>
    public const string Directory = "EBOOT.BIN";

    private const string PortugueseAccents = "ÁÀÂÃÉÊÍÓÔÕÚÜÇáàâãéêíóôõúüç";
    /// <summary>Font positions below this are the narrow glyphs the game's text engine can draw.</summary>
    private const int NarrowGlyphCount = 287;

    [GeneratedRegex(@"\\x([0-9A-Fa-f]{4})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Control();

    public static List<Edit> Compile(Func<byte[]> readElf, IReadOnlyDictionary<string, TbfDocument> documents,
        IReadOnlyList<FontMapping> fontMappings, ICollection<BuildIssue> issues, CancellationToken cancellation)
    {
        var translated = documents
            .SelectMany(pair => pair.Value.Entries.Where(entry => entry.IsTranslated && entry.Translation != entry.Original)
                .Select(entry => (File: pair.Key, Entry: entry)))
            .ToList();
        if (translated.Count == 0) return [];

        using var catalog = GameResources.ReadJson("is/eboot_text_slots.json");
        var elf = readElf();
        if (!Convert.ToHexString(SHA256.HashData(elf)).Equals(
                catalog.RootElement.GetProperty("elfSha256").GetString(), StringComparison.OrdinalIgnoreCase))
        {
            issues.Add(new BuildIssue(IssueLevel.Error, "EBOOT.BIN", null,
                "Use o EBOOT original da revisão americana ULUS-10584 usada na extração."));
            return [];
        }
        var slots = catalog.RootElement.GetProperty("slots").EnumerateArray()
            .ToDictionary(slot => slot[0].GetInt32(), slot => slot[1].GetInt32());

        // The original text is read with the game's own table; the translation may also use
        // the accents of the PT-BR font, at the positions the profile gave them.
        var original = LoadGlyphs();
        var translation = new Dictionary<char, ushort>(original);
        foreach (var mapping in fontMappings)
        {
            if (mapping.Character.Length == 1 && PortugueseAccents.Contains(mapping.Character[0])
                && mapping.FontPosition is >= 0 and < NarrowGlyphCount
                && !original.ContainsValue((ushort)mapping.FontPosition))
                translation[mapping.Character[0]] = (ushort)mapping.FontPosition;
        }

        var used = new HashSet<int>();
        var edits = new List<Edit>();
        foreach (var (file, entry) in translated)
        {
            cancellation.ThrowIfCancellationRequested();
            try
            {
                if (!entry.Key.StartsWith("eboot_", StringComparison.Ordinal)
                    || !int.TryParse(entry.Key.AsSpan(6), NumberStyles.AllowHexSpecifier, null, out var offset)
                    || !slots.TryGetValue(offset, out var size))
                    throw new InvalidDataException("Endereço fora do mapa de textos do EBOOT.");
                if (!used.Add(offset))
                    throw new InvalidDataException("Mais de uma tradução aponta para o mesmo endereço do EBOOT.");

                var span = elf.AsSpan(offset, size + 2);
                if (!span[..size].SequenceEqual(Encode(entry.Original, original))
                    || BinaryPrimitives.ReadUInt16BigEndian(span[size..]) != 0xffff)
                    throw new InvalidDataException("O texto original do TBF diverge dos bytes da ISO.");
                if (!Controls(entry.Original).SequenceEqual(Controls(entry.Translation), StringComparer.OrdinalIgnoreCase))
                    throw new InvalidDataException(@"Mantenha os códigos \xHHHH do original e a ordem deles.");

                var bytes = Encode(entry.Translation.Normalize(), translation);
                if (bytes.Length > size)
                    throw new InvalidDataException($"O texto usa {bytes.Length} bytes. O limite é {size}.");
                var after = new byte[size + 2];
                Array.Fill(after, (byte)0xff);
                bytes.CopyTo(after, 0);
                edits.Add(new Edit(offset, span.ToArray(), after, file, entry.Key));
            }
            catch (InvalidDataException error)
            {
                issues.Add(new BuildIssue(IssueLevel.Error, file, entry.Key, error.Message));
            }
        }
        return edits;
    }

    private static IEnumerable<string> Controls(string text) =>
        Control().Matches(text).Select(match => match.Groups[1].Value);

    /// <summary>
    /// Characters of the game's font (encoding/en/font.json) with their glyph codes. The
    /// ASCII codes of the first two pages come first, then punctuation and every other
    /// original glyph; a glyph drawn twice keeps the first code and the other is exported
    /// as a raw code.
    /// </summary>
    internal static Dictionary<char, ushort> LoadGlyphs()
    {
        using var font = GameResources.ReadJson("is/encoding/en/font.json");
        var glyphs = new Dictionary<char, ushort> { [' '] = 0x8140 };
        foreach (var page in font.RootElement.EnumerateObject())
        {
            if (!int.TryParse(page.Name, out var number) || number is < 0 or > 1) continue;
            var index = number * 256;
            foreach (var row in page.Value.EnumerateArray())
            foreach (var cell in row.EnumerateArray())
            {
                if (cell.GetString() is { Length: 1 } text && text[0] is >= '!' and <= '~' and not ('\\' or '<' or '>'))
                    glyphs[text[0]] = (ushort)index;
                index++;
            }
        }
        foreach (var page in font.RootElement.EnumerateObject())
        {
            var index = int.Parse(page.Name, CultureInfo.InvariantCulture) * 256;
            foreach (var row in page.Value.EnumerateArray())
            foreach (var cell in row.EnumerateArray())
            {
                if (cell.GetString() is { Length: 1 } text && text[0] != '\\' && index < ushort.MaxValue
                    && (index >= 0xe0 || "‘’“”…°".Contains(text[0])))
                    glyphs.TryAdd(text[0], (ushort)index);
                index++;
            }
        }
        return glyphs;
    }

    /// <summary>Big-endian glyph codes, without the 0xFFFF terminator. <c>\xHHHH</c> is written as it is.</summary>
    internal static byte[] Encode(string text, IReadOnlyDictionary<char, ushort> glyphs)
    {
        var bytes = new byte[checked(text.Length * 2)];
        var written = 0;
        for (var i = 0; i < text.Length; i++)
        {
            ushort code;
            if (text[i] == '\\')
            {
                if (i + 6 > text.Length || text[i + 1] is not ('x' or 'X') ||
                    !ushort.TryParse(text.AsSpan(i + 2, 4), NumberStyles.AllowHexSpecifier, null, out code) ||
                    code == 0xffff)
                    throw new InvalidDataException(@"Código bruto inválido. Use \xHHHH como no original.");
                i += 5;
            }
            else if (!glyphs.TryGetValue(text[i], out code))
            {
                var hint = PortugueseAccents.Contains(text[i]) ? " Use um perfil de fonte PT-BR com esse glifo." : "";
                throw new InvalidDataException($"Caractere sem mapeamento no EBOOT: U+{text[i]:X4} ({text[i]}).{hint}");
            }
            BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(written), code);
            written += 2;
        }
        return bytes[..written];
    }
}
