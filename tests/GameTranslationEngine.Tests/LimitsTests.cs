using GameTranslationEngine.Core.Editing;
using GameTranslationEngine.Core.Eboot;
using GameTranslationEngine.Core.Engines;
using GameTranslationEngine.Core.Persona1;
using GameTranslationEngine.Core.Smt;
using GameTranslationEngine.Core.Extraction;
using GameTranslationEngine.Core.Scripts;
using GameTranslationEngine.Core.Tbf;

namespace GameTranslationEngine.Tests;

/// <summary>Warnings about the size of a translation: line, box and fixed bytes.</summary>
public class LimitsTests
{
    [Fact]
    public void Eternal_Punishment_measures_the_line_in_pixels_with_the_width_of_each_letter()
    {
        var limits = EpLimits.Dialogue();
        Assert.Equal("px", limits.Unit);
        var fits = new string('i', 30);  // narrow letters: well under 364 px
        Assert.Empty(MessageLimits.Check(limits, "x", fits));
        var wide = Assert.Single(MessageLimits.Check(limits, "x", new string('W', 30)));
        Assert.Equal(LimitKind.LineLength, wide.Kind);
        Assert.Contains("px", wide.Text);
        Assert.Empty(MessageLimits.Check(limits, "x", new string('あ', 26)));      // 26 kana = 364 px
        Assert.Single(MessageLimits.Check(limits, "x", new string('あ', 27)));
    }

    [Fact]
    public void Eternal_Punishment_limits_the_lines_of_a_box()
    {
        var limits = EpLimits.Dialogue();
        Assert.Single(MessageLimits.Check(limits, "x", "a\nb\nc\nd\ne\nf"));
        Assert.Empty(MessageLimits.Check(limits, "x", "a\nb\nc\nd\ne[wait]f\ng"));
    }

    [Fact]
    public void Persona1_limits_apply_to_events_and_not_to_negotiations()
    {
        IGameEngine engine = new Persona1Engine();
        Assert.Equal(P1Limits.Events, engine.GetTextLimits("PSP_GAME/USRDIR/pack", "E0.BIN#0003"));
        Assert.Equal(TextLimits.None, engine.GetTextLimits("PSP_GAME/USRDIR/pack/talk", "T001.BIN"));
    }

    [Fact]
    public void Persona1_ignores_the_placeholders_and_counts_the_lines_between_markers()
    {
        var limits = P1Limits.Events;
        var line = new string('a', 44);
        Assert.Empty(MessageLimits.Check(limits, "x", "{ff04}" + line + "{0123}{ff02}"));
        Assert.Single(MessageLimits.Check(limits, "x", "{ff04}" + line + "a{ff02}"));
        Assert.Empty(MessageLimits.Check(limits, "x", "a\nb\nc{ff02}d\ne\nf"));
        var warning = Assert.Single(MessageLimits.Check(limits, "x", "a\nb\nc\nd{ff02}"));
        Assert.Equal(LimitKind.BoxLines, warning.Kind);
        Assert.Contains("Trecho 1", warning.Text);
    }

    [Fact]
    public void Smt_pages_may_not_have_more_lines_than_the_original_nor_change_in_number()
    {
        var limits = new TextLimits(MaxLineLength: SmtLimits.WindowWidth) { BoxesLikeOriginal = true, BoxName = "Página", Unit = "px", Measurer = t => SmtLimits.Measure(t, SmtLatinFont.Load()) };
        const string original = "ああ\nいい{g0}うう";
        Assert.Empty(MessageLimits.Check(limits, original, "oi\nbom{g0}ok"));
        Assert.Contains("Página 1", Assert.Single(MessageLimits.Check(limits, original, "a\nb\nc{g0}ok")).Text);
        Assert.Contains("o original tem 2", Assert.Single(MessageLimits.Check(limits, original, "oi\nbom")).Text);
        // 28 JP characters fill the window; the Latin font is narrower, so more letters fit
        Assert.Empty(MessageLimits.Check(limits, "x", new string('あ', 28)));
        Assert.Single(MessageLimits.Check(limits, "x", new string('あ', 29)));
        Assert.Empty(MessageLimits.Check(limits, "x", "[c816]{g0}ab")); // [c816]{g0} is not a page break
    }

    [Fact]
    public void Smt_applies_limits_to_scripts_and_not_to_the_menu_banks()
    {
        IGameEngine engine = new ShinMegamiTenseiEngine();
        Assert.True(engine.GetTextLimits("DATA.BIN", "map_0012.sc02").HasLayout);
        Assert.Equal(TextLimits.None, engine.GetTextLimits("DATA.BIN", "bank_0001.bank"));
    }

    private static readonly TextLimits Dialogue = new(MaxLineLength: 20, MaxBoxLines: 3);

    [Fact]
    public void Line_over_the_limit_is_reported_with_its_number()
    {
        var warnings = MessageLimits.Check(Dialogue, "Hi", "Short\nThis line is far too long for it");
        var warning = Assert.Single(warnings);
        Assert.Equal(LimitKind.LineLength, warning.Kind);
        Assert.Contains("Linha 2", warning.Text);
    }

    [Fact]
    public void Commands_do_not_count_as_characters_but_spaces_and_names_do()
    {
        // 20 letters inside colour commands: within the limit.
        Assert.Empty(MessageLimits.Check(Dialogue, "x", "[color(name_green)]abcdefghijklmnopqrst[color(white)]"));
        // 19 letters + [tatsuya] (6) goes over.
        Assert.Single(MessageLimits.Check(Dialogue, "x", "abcdefghijklmnopqrs[tatsuya]"));
        Assert.Equal((5, 1), MessageLimits.Measure("a b c")); // "a b c" = 5 characters, one line
    }

    [Fact]
    public void Box_lines_restart_at_wait_and_clear()
    {
        Assert.Single(MessageLimits.Check(Dialogue, "x", "a\nb\nc\nd"));           // 4 lines in one box
        Assert.Empty(MessageLimits.Check(Dialogue, "x", "a\nb\nc[wait]\nd\ne"));   // 3 + 2
        Assert.Empty(MessageLimits.Check(Dialogue, "x", "a\nb\nc[wait][clear]d\ne\nf"));
    }

    [Fact]
    public void Choice_lists_are_not_dialogue()
    {
        var text = "Pick one\n[choice(6)]first option is quite long indeed\nsecond\nthird\nfourth\nfifth\nsixth\n[end_choice][clear]";
        Assert.Empty(MessageLimits.Check(new TextLimits(MaxLineLength: 20, MaxBoxLines: 3), "x", text));
    }

    [Fact]
    public void Untranslated_or_unchanged_text_has_no_warning_and_a_command_being_typed_does_not_throw()
    {
        Assert.Empty(MessageLimits.Check(Dialogue, "very long original line that would warn", ""));
        Assert.Empty(MessageLimits.Check(Dialogue, "same long original line that would warn", "same long original line that would warn"));
        Assert.Empty(MessageLimits.Check(Dialogue, "x", "typing [colo"));
    }

    [Theory]
    [InlineData("Lounge", 12)]
    [InlineData(@"Hi \x1234 you", 2 * 8)]       // a raw code is one 16-bit unit
    [InlineData("Teachers’ Lounge", 32)]
    [InlineData("a\nb", 6)]                      // a line break is one unit
    public void Bytes_are_two_per_unit(string text, int bytes) => Assert.Equal(bytes, MessageLimits.ByteLength(text));

    [Fact]
    public void Fixed_slot_allows_only_the_original_bytes()
    {
        var slot = new TextLimits(Bytes: ByteLimitMode.PerMessage);
        Assert.Empty(MessageLimits.Check(slot, "Lounge", "Salão!"));
        var warning = Assert.Single(MessageLimits.Check(slot, "Lounge", "Sala dos mestres"));
        Assert.Equal(LimitKind.Bytes, warning.Kind);
        Assert.Contains("Somente 12 bytes permitidos", warning.Text);
        Assert.Equal("bytes: 12 de 12 permitidos", MessageLimits.ByteInfo(slot, "Lounge", "Salão!"));
        Assert.Null(MessageLimits.ByteInfo(Dialogue, "a", "b"));
    }

    [Fact]
    public void Shared_block_is_counted_over_the_whole_file()
    {
        var bank = new[] { ("Hello", "Oi"), ("Bye", ""), ("Thanks a lot", "Obrigado demais!") };
        var budget = MessageLimits.Budget(bank);
        Assert.Equal(2 * (5 + 3 + 12), budget.Capacity);
        Assert.Equal(2 * (2 + 3 + 16), budget.Used);   // untranslated counts as the original
        Assert.True(budget.IsOver);
        Assert.Equal(-2, budget.Free);
    }

    [Fact]
    public void Innocent_Sin_applies_the_limit_that_each_file_needs()
    {
        var engine = new InnocentSinEngine();
        Assert.Equal(new TextLimits(48, 5), engine.GetTextLimits("PSP_GAME/USRDIR/pack/P2PT_ALL.cpk$/event.bin$/e0000.bin$/8.efb$"));
        Assert.Equal(ByteLimitMode.PerMessage, engine.GetTextLimits("EBOOT.BIN").Bytes);
        var contact = engine.GetTextLimits("PSP_GAME/USRDIR/pack/P2PT_ALL.cpk$/TM_EVE.BNP$/2_0004.ear$");
        Assert.Equal(ByteLimitMode.PerFile, contact.Bytes);
        Assert.False(contact.HasLayout);
        Assert.Equal(TextLimits.None, ((IGameEngine)new EternalPunishmentEngine()).GetTextLimits("EBOOT.BIN"));
    }
}

public class LimitsIsoTests
{
    [IsoFact]
    public void Byte_counts_match_the_eboot_slots_and_the_contact_banks_exactly()
    {
        var texts = new TextExtractor(TestIso.Index!).ExtractAll();
        foreach (var bank in texts.Where(t => t.Contact is not null))
            for (var i = 0; i < bank.Messages.Count; i++)
            {
                var shown = ContactBank.FormatMessage(bank.Messages[i].Message);
                // The original bytes are the characters, raw words and breaks, then the terminator.
                Assert.Equal(bank.OriginalBytes[i].Length - 2, MessageLimits.ByteLength(shown));
            }

        var root = Path.Combine(Path.GetTempPath(), "p2tool-limits-" + Guid.NewGuid().ToString("N"));
        try
        {
            new InnocentSinEngine().GenerateTranslationArea(TestIso.Index!, root, null, default);
            using var catalog = Core.GameData.GameResources.ReadJson("is/eboot_text_slots.json");
            var slots = catalog.RootElement.GetProperty("slots").EnumerateArray()
                .ToDictionary(s => $"eboot_{s[0].GetInt32():X4}", s => s[1].GetInt32());
            var checkedEntries = 0;
            foreach (var path in Directory.GetFiles(Path.Combine(root, "EBOOT"), "*.tbf"))
                foreach (var entry in TbfDocument.Load(path).Entries)
                {
                    Assert.Equal(slots[entry.Key], MessageLimits.ByteLength(entry.Original));
                    checkedEntries++;
                }
            Assert.Equal(6716, checkedEntries);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [IsoFact]
    public void Original_dialogue_stays_inside_the_measured_limits()
    {
        var limits = new InnocentSinEngine().GetTextLimits("event.bin");
        var texts = new TextExtractor(TestIso.Index!).ExtractAll().Where(t => t.Contact is null && t.Source.Type == "efb").ToList();
        var over = 0;
        var total = 0;
        foreach (var message in texts.SelectMany(t => t.Messages))
        {
            total++;
            if (MessageLimits.Check(limits, "x", message.Message.ToText()).Count > 0) over++;
        }
        // The limits were measured as the 99.9th percentile of the original: almost nothing is flagged.
        Assert.True(over * 100 < total, $"{over} de {total} mensagens originais acima dos limites");
    }
}
