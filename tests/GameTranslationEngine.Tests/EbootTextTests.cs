using System.Buffers.Binary;
using System.Text.Json;
using GameTranslationEngine.Core.Archives;
using GameTranslationEngine.Core.Build;
using GameTranslationEngine.Core.Eboot;
using GameTranslationEngine.Core.Engines;
using GameTranslationEngine.Core.Fonts;
using GameTranslationEngine.Core.IO;
using GameTranslationEngine.Core.Iso;
using GameTranslationEngine.Core.Tbf;
using GameTranslationEngine.Core.Extraction;
using GameTranslationEngine.Core.GameData;
using GameTranslationEngine.Core.Scripts;
using GameTranslationEngine.Core.Text;

namespace GameTranslationEngine.Tests;

/// <summary>Texts inside the EBOOT and the demon contact banks: checks that need no ISO.</summary>
public class EbootTextTests
{
    private static MessageContext Context() =>
        new(EventEncoding.LoadInnocentSinEnglish(), ConstantTables.LoadInnocentSin());

    [Fact]
    public void Catalog_ListsTheEighteenContactBanksOfTmEve()
    {
        var sources = TextSourceCatalog.LoadInnocentSin().Sources;
        Assert.Equal(635, sources.Count);
        var banks = sources.Where(s => s.Type == "contact_bank").ToList();
        Assert.Equal(18, banks.Count);
        Assert.All(banks, bank => Assert.Equal("TM_EVE.BNP", bank.Entry.Name));
        Assert.Equal(banks.Count, banks.Select(b => b.TbfPath).Distinct().Count());
    }

    [Fact]
    public void Slots_AreUniqueEvenAndKeepTheLegacyOrganisation()
    {
        using var catalog = GameResources.ReadJson("is/eboot_text_slots.json");
        var slots = catalog.RootElement.GetProperty("slots").EnumerateArray()
            .Select(slot => (Offset: slot[0].GetInt32(), Size: slot[1].GetInt32())).ToList();
        Assert.Equal(5894, catalog.RootElement.GetProperty("legacySlotCount").GetInt32());
        Assert.Equal(6716, slots.Count);
        Assert.Equal(slots.Count, slots.Select(s => s.Offset).Distinct().Count());
        Assert.All(slots, slot =>
        {
            Assert.True(slot.Size > 0 && slot.Size % 2 == 0, $"tamanho inválido em {slot.Offset}");
            Assert.Equal(0, slot.Offset % 2);
        });
        // The slots of a text never overlap (the terminator takes two more bytes).
        var ordered = slots.OrderBy(s => s.Offset).ToList();
        for (var i = 1; i < ordered.Count; i++)
            Assert.True(ordered[i - 1].Offset + ordered[i - 1].Size + 2 <= ordered[i].Offset,
                $"textos sobrepostos em {ordered[i].Offset}");
    }

    [Fact]
    public void Glyphs_KeepAsciiCodesAndAddOriginalPunctuation()
    {
        var glyphs = EbootTextCompiler.LoadGlyphs();
        Assert.Equal(0x8140, glyphs[' ']);
        Assert.True(glyphs.ContainsKey('A') && glyphs.ContainsKey('z') && glyphs.ContainsKey('’'));
        var bytes = EbootTextCompiler.Encode(@"Lounge \x04B1 ok", glyphs);
        Assert.Equal(2 * "Lounge  ok".Length + 2, bytes.Length);
        Assert.Equal(0x04b1, BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(2 * "Lounge ".Length)));
    }

    [Fact]
    public void Encode_RejectsTheTerminatorAndCharactersTheFontLacks()
    {
        var glyphs = EbootTextCompiler.LoadGlyphs();
        Assert.Throws<InvalidDataException>(() => EbootTextCompiler.Encode(@"\xFFFF", glyphs));
        Assert.Throws<InvalidDataException>(() => EbootTextCompiler.Encode(@"\x12", glyphs));
        var error = Assert.Throws<InvalidDataException>(() => EbootTextCompiler.Encode("ação", glyphs));
        Assert.Contains("PT-BR", error.Message);
    }

    /// <summary>A bank of two messages: an offset table, then each message with its terminator.</summary>
    private static (ContactBank Bank, byte[] Data) MakeBank(string first, string second, int sectorSpace)
    {
        var context = Context();
        var messages = new[] { first, second }.Select(text => Message.Parse(text).EncodeBytes(context)).ToArray();
        // Real banks fill their sectors; the zero padding after the last message is what RLE shrinks.
        var data = new byte[4096];
        BinaryPrimitives.WriteInt32LittleEndian(data, 2);
        var position = 4 + 4 * 2;
        for (var i = 0; i < 2; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4 + i * 4), position);
            messages[i].CopyTo(data, position);
            position += messages[i].Length;
        }
        return (new ContactBank(data, 7, data.Length, sectorSpace), data);
    }

    [Fact]
    public void ContactBank_ReadsMessagesAndRepacksWithoutChangingTheBankSize()
    {
        var context = Context();
        var (bank, data) = MakeBank("Hello there", "Bye", 2048);
        Assert.Equal(2, bank.Count);
        var (message, bytes) = bank.Read(0, context);
        Assert.Equal("Hello there", message.ToText());
        Assert.Equal(message.EncodeBytes(context), bytes);

        // No edit: the packed entry unpacks to the very same bank.
        var untouched = BnpEntryCodec.Decode(bank.Pack(new Dictionary<int, (int, byte[])>()));
        Assert.Equal(data, untouched.Data);
        Assert.Equal((ushort)7, untouched.Tag);

        // A shorter first message: the bank keeps its size, the second message moves up.
        var shorter = Message.Parse("Hi").EncodeBytes(context);
        var edited = BnpEntryCodec.Decode(bank.Pack(new Dictionary<int, (int, byte[])> { [0] = (bytes.Length, shorter) }));
        Assert.Equal(data.Length, edited.Data.Length);
        var (again, _) = new ContactBank(edited.Data, 7, edited.Data.Length, 2048).Read(0, context);
        Assert.Equal("Hi", again.ToText());
        var (second, _) = new ContactBank(edited.Data, 7, edited.Data.Length, 2048).Read(1, context);
        Assert.Equal("Bye", second.ToText());
    }

    [Fact]
    public void ContactBank_RefusesATextLongerThanTheBank()
    {
        var context = Context();
        var (bank, _) = MakeBank("Hello there", "Bye", 2048);
        var (_, bytes) = bank.Read(0, context);
        var longer = Message.Parse("Hello there, my dear friend").EncodeBytes(context);
        var error = Assert.Throws<InvalidDataException>(() =>
            bank.Pack(new Dictionary<int, (int, byte[])> { [0] = (bytes.Length, longer) }));
        Assert.Contains("capacidade", error.Message);
    }

    [Fact]
    public void ContactBank_KeepsControlWordsAsRawCodes()
    {
        var context = Context();
        // 0x2203 is a command word of two units; kept raw it round-trips with its argument.
        var raw = new byte[] { 0x03, 0x22, 0x05, 0x00, 0x03, 0x11 };
        var kept = Message.Decode(raw, context, out var length, preserveControlWords: true);
        Assert.Equal(raw.Length, length);
        Assert.All(kept.Parts, part => Assert.IsType<RawPart>(part));
        Assert.Equal(raw, kept.EncodeBytes(context));
    }
}

/// <summary>With the US ISO (lab/p2is.iso or P2_ISO): the whole path from the TBF to the built ISO.</summary>
public class EbootTextIsoTests
{
    [IsoFact]
    public void Generating_the_area_adds_the_eboot_files_and_never_overwrites_them()
    {
        var root = Path.Combine(Path.GetTempPath(), "p2tool-eboot-" + Guid.NewGuid().ToString("N"));
        try
        {
            var engine = new InnocentSinEngine();
            var first = engine.GenerateTranslationArea(TestIso.Index!, root, null, default);
            Assert.Equal(670, first.Created);
            var files = Directory.GetFiles(Path.Combine(root, "EBOOT"), "*.tbf");
            Assert.Equal(35, files.Length);
            Assert.Equal(6716, files.Sum(f => TbfDocument.Load(f).Entries.Count));
            Assert.Contains(files, f => Path.GetFileName(f) == "EBOOT_EXTRA_01.tbf");

            var again = engine.GenerateTranslationArea(TestIso.Index!, root, null, default);
            Assert.Equal((0, 670), (again.Created, again.Kept));
            Assert.Empty(Directory.GetFiles(Path.Combine(root, "EBOOT"), "*_complemento_*"));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [IsoFact]
    public void Translated_eboot_text_and_contact_bank_reach_the_built_iso()
    {
        var root = Path.Combine(Path.GetTempPath(), "p2tool-eboot-" + Guid.NewGuid().ToString("N"));
        try
        {
            var engine = new InnocentSinEngine();
            engine.GenerateTranslationArea(TestIso.Index!, root, null, default);

            // The EBOOT: the staff room (16 characters at most) with an accent.
            var ebootFile = Directory.GetFiles(Path.Combine(root, "EBOOT"), "*.tbf")
                .First(f => TbfDocument.Load(f).Entries.Any(e => e.Original.Contains("Lounge")));
            var eboot = TbfDocument.Load(ebootFile);
            var lounge = eboot.Entries.First(e => e.Original.Contains("Lounge"));
            lounge.Translation = "Sala dos Pátios";
            eboot.Save(ebootFile);
            var offset = int.Parse(lounge.Key.AsSpan(6), System.Globalization.NumberStyles.AllowHexSpecifier);

            // A contact bank: one letter gets an accent, so the bank repacks to the same size.
            var contactFile = Directory.GetFiles(Path.Combine(root, "TM_EVE.BNP"), "*.tbf").Order().First();
            var contact = TbfDocument.Load(contactFile);
            // An "e" inside a plain word (not in a [command] or a \xHHHH code).
            var word = new System.Text.RegularExpressions.Regex(@"(?<![\\\[\(\w])[a-z]+e[a-z]+(?![\]\)\w])");
            var line = contact.Entries.First(e => word.IsMatch(e.Original));
            var found = word.Match(line.Original);
            var index = found.Index + found.Value.IndexOf('e');
            line.Translation = line.Original.Remove(index, 1).Insert(index, "é");
            contact.Save(contactFile);

            var font = FontProfile.LoadPortuguese();
            var output = Path.Combine(root, "traduzido.iso");
            var report = new TranslationBuilder(TestIso.Path!, root, font).Build(output);
            Assert.True(report.Succeeded, string.Join("\n", report.Issues));
            Assert.Contains("TM_EVE.BNP", report.RebuiltEntries);
            Assert.Contains("PSP_GAME/SYSDIR/EBOOT.BIN", report.RebuiltEntries);

            using var built = IsoIndex.Read(new FileByteSource(output));
            var elf = built.Open("PSP_GAME/SYSDIR/EBOOT.BIN").ReadAll();
            var glyphs = EbootTextCompiler.LoadGlyphs();
            var accent = font.Mappings.First(m => m.Character == "á").FontPosition;
            glyphs['á'] = (ushort)accent;
            var expected = EbootTextCompiler.Encode("Sala dos Pátios", glyphs);
            Assert.Equal(expected, elf.AsSpan(offset, expected.Length).ToArray());
            Assert.Equal(0xffff, System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(elf.AsSpan(offset + 32)));

            var context = new MessageContext(font.Encoding, ConstantTables.LoadInnocentSin());
            var text = new TextExtractor(built, context: context).ExtractAll()
                .First(t => t.Source.TbfPath == "TM_EVE.BNP/" + Path.GetFileName(contactFile));
            Assert.Contains(text.Messages, m => ContactBank.FormatMessage(m.Message) == line.Translation);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
