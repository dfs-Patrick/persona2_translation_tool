using System.Buffers.Binary;
using GameTranslationEngine.Core.Iso;
using GameTranslationEngine.Core.Persona1;

namespace GameTranslationEngine.Tests;

public class Persona1Tests
{
    private static string? FindIso()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "lab", "persona1.iso");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    [Fact]
    public void Text_RoundTripsLettersPunctuationAndPlaceholders()
    {
        var tokens = P1Text.Encode("Hello, you're {0056}here{ff18}!\nNext line?", out var folded);
        Assert.Equal(0, folded);
        Assert.Equal("Hello, you're {0056}here{ff18}!\nNext line?", P1Text.Decode(tokens));
        Assert.Equal(0x00e7, tokens[0] == 0x00e7 ? 0x00e7 : 0);   // capital H
    }

    [Fact]
    public void Text_RemovesAccentsAndRejectsUnknownCharacters()
    {
        var tokens = P1Text.Encode("Você não é São José", out var folded);
        Assert.Equal(5, folded);
        Assert.Equal("Voce nao e Sao Jose", P1Text.Decode(tokens));
        Assert.Throws<InvalidDataException>(() => P1Text.Encode("日本", out _));
    }

    [Fact]
    public void EventChunk_GrowingAMessageMovesTheLaterOffsetsWithIt()
    {
        // A chunk as the parser reads it: one segment at 0x100 holding two messages, a descriptor
        // at 0x10 that points at message 2, and the table of segments (count, offsets) at the end.
        const int segment = 0x100;
        var words = new List<ushort>();
        void Message(string text) { words.Add(P1EventChunk.Speaker); words.AddRange(P1Text.Encode(text, out _)); words.Add(P1EventChunk.EndOfMessage); }
        Message("Ann\nHi");
        var secondAt = segment + words.Count * 2;
        Message("Bob\nBye");
        var data = new byte[segment + words.Count * 2 + 8];
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x10), (uint)secondAt);
        for (var i = 0; i < words.Count; i++) BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(segment + i * 2), words[i]);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(data.Length - 8), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(data.Length - 4), segment);

        var chunk = P1EventChunk.Parse(data)!;
        Assert.Equal(2, chunk.Messages.Count);
        var longer = P1Text.Encode("Ann\nHello there, friend", out _);
        var rebuilt = chunk.Rebuild(new Dictionary<int, ushort[]> { [0] = [P1EventChunk.Speaker, .. longer] });
        var grown = (longer.Length + 1 - (chunk.Messages[0].Message.Length - 0)) * 2;
        Assert.Equal(data.Length + grown, rebuilt.Length);
        Assert.Equal((uint)(secondAt + grown), BinaryPrimitives.ReadUInt32LittleEndian(rebuilt.AsSpan(0x10)));
        var again = P1EventChunk.Parse(rebuilt)!;
        Assert.Equal("Bob\nBye", P1Text.Decode(again.Tokens(again.Messages[1].Message))[6..]);
    }

    [Fact]
    public void RealDisc_NegotiationsAndEventsParseAndRebuildWithoutChanges()
    {
        var iso = FindIso();
        if (iso is null) return;
        using var index = IsoIndex.Read(DiscImage.Open(iso));
        var talk = P1TalkFile.Parse(P1Sources.Read(index, P1Sources.TalkDirectory + "/SLIME.BIN"))!;
        Assert.True(talk.Messages.Count > 150);
        Assert.StartsWith("You do know", P1Text.Decode(talk.Tokens(talk.Messages[0].Message)));
        Assert.Equal(talk.Data, talk.Rebuild(new Dictionary<int, ushort[]>()));

        var archive = P1AllArchive.Parse(P1Sources.Read(index, P1Sources.PackDirectory + "/E0.BIN"))!;
        Assert.True(archive.Chunks.Count > 200);
        Assert.Equal(archive.Data, archive.Rebuild(new Dictionary<int, byte[]>()));
        var chunk = P1EventChunk.Parse(archive.Chunk(0))!;
        var same = chunk.Messages.Select((m, i) => (i, chunk.Tokens(m.Message))).ToDictionary(p => p.i, p => p.Item2);
        Assert.Equal(chunk.Data, chunk.Rebuild(same));
    }
}
