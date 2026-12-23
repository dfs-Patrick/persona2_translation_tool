using System.Buffers.Binary;

namespace GameTranslationEngine.Core.Persona1;

/// <summary>A message found in a file: where its tokens start (byte offset) and how many there are.</summary>
public readonly record struct P1Message(int Start, int Length);

/// <summary>
/// An archive of the "ALL" kind (E0.BIN…E4.BIN): a 0x800-byte header of (start, end)
/// pairs of little-endian u32, then the chunks, each aligned to 0x800.
/// </summary>
public sealed class P1AllArchive
{
    public const int Align = 0x800;

    private P1AllArchive(byte[] header, List<(int Start, int End)> chunks, byte[] data)
    {
        Header = header;
        Chunks = chunks;
        Data = data;
    }

    public byte[] Header { get; }
    public List<(int Start, int End)> Chunks { get; }
    public byte[] Data { get; }

    public static P1AllArchive? Parse(byte[] data)
    {
        if (data.Length < Align) return null;
        var chunks = new List<(int, int)>();
        for (var i = 0; i + 8 <= Align; i += 8)
        {
            var start = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(i));
            var end = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(i + 4));
            if (start == 0 || end <= start || end > data.Length || (i > 0 && start != chunks[^1].Item2)) break;
            chunks.Add(((int)start, (int)end));
        }
        return chunks.Count == 0 || chunks[0].Item1 != Align ? null : new P1AllArchive(data[..Align], chunks, data);
    }

    public byte[] Chunk(int index) => Data[Chunks[index].Start..Chunks[index].End];

    /// <summary>The archive with some chunks replaced (they may grow; later chunks move).</summary>
    public byte[] Rebuild(IReadOnlyDictionary<int, byte[]> replacements)
    {
        var header = (byte[])Header.Clone();
        using var output = new MemoryStream();
        output.Write(header);
        for (var i = 0; i < Chunks.Count; i++)
        {
            var bytes = replacements.TryGetValue(i, out var changed) ? changed : Chunk(i);
            var start = (int)output.Length;
            output.Write(bytes);
            var padded = (bytes.Length + Align - 1) / Align * Align;
            output.Write(new byte[padded - bytes.Length]);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(i * 8), (uint)start);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(i * 8 + 4), (uint)(start + padded));
        }
        var result = output.ToArray();
        header.CopyTo(result, 0);
        return result;
    }
}

/// <summary>
/// An event chunk: a script made of big-endian 16-bit words, with the dialogue
/// inline (0xff1b speaker 0xff03 text … 0xff02), and a table at the end: a u32 count
/// and that many u32 offsets of the script segments. Everything that points to a
/// segment holds its offset as a little-endian u32, so a segment that grows is
/// moved to the end of the chunk and those values are changed.
/// </summary>
public sealed class P1EventChunk
{
    public const ushort Speaker = 0xff1b;
    public const ushort EndOfMessage = 0xff02;

    private P1EventChunk(byte[] data, int table, List<int> segments, List<(int Segment, P1Message Message)> messages)
    {
        Data = data;
        TablePosition = table;
        Segments = segments;
        Messages = messages;
    }

    public byte[] Data { get; }
    public int TablePosition { get; }
    public IReadOnlyList<int> Segments { get; }
    public IReadOnlyList<(int Segment, P1Message Message)> Messages { get; }

    public static P1EventChunk? Parse(byte[] data)
    {
        var (table, segments) = FindTable(data);
        if (segments is null) return null;
        var messages = new List<(int, P1Message)>();
        for (var s = 0; s < segments.Count; s++)
        {
            var end = s + 1 < segments.Count ? segments[s + 1] : table;
            for (var p = segments[s]; p + 2 <= end; p += 2)
            {
                if (Word(data, p) != Speaker) continue;
                var q = p;
                while (q + 2 <= end && Word(data, q) != EndOfMessage) q += 2;
                if (q + 2 > end) break;
                messages.Add((s, new P1Message(p, (q - p) / 2)));
                p = q;
            }
        }
        return messages.Count == 0 ? null : new P1EventChunk(data, table, segments, messages);
    }

    private static (int, List<int>?) FindTable(byte[] data)
    {
        for (var t = data.Length - 8; t >= 0x100; t -= 2)
        {
            var count = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(t));
            if (count is 0 or > 400 || t + 4 + count * 4 > data.Length) continue;
            var list = new List<int>();
            var previous = 0u;
            var ok = true;
            for (var i = 0; i < count && ok; i++)
            {
                var value = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(t + 4 + i * 4));
                ok = value > previous && value >= 0x100 && value < t && value % 2 == 0;
                previous = value;
                list.Add((int)value);
            }
            if (ok) return (t, list);
        }
        return (0, null);
    }

    private static ushort Word(byte[] data, int at) => BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(at));

    public ushort[] Tokens(P1Message message)
    {
        var tokens = new ushort[message.Length];
        for (var i = 0; i < tokens.Length; i++) tokens[i] = Word(Data, message.Start + i * 2);
        return tokens;
    }

    /// <summary>
    /// The chunk with some messages (by index in <see cref="Messages"/>) replaced. The script
    /// is a stream: the later bytes move with every message that grows, and every place that
    /// holds the offset of a later position (descriptors, entry points, the table) as a
    /// little-endian u32 is changed to follow it.
    /// </summary>
    public byte[] Rebuild(IReadOnlyDictionary<int, ushort[]> replacements)
    {
        if (replacements.Count == 0) return Data;
        var edits = replacements.OrderBy(r => Messages[r.Key].Message.Start)
            .Select(r => (Message: Messages[r.Key].Message, Tokens: r.Value)).ToList();
        var output = new MemoryStream();
        var position = 0;
        var starts = new List<int>();   // old end of the edited text, and the cumulative growth after it
        var growth = new List<int>();
        var total = 0;
        foreach (var (message, tokens) in edits)
        {
            output.Write(Data.AsSpan(position, message.Start - position));
            foreach (var token in tokens) WriteWord(output, token);
            var oldEnd = message.Start + message.Length * 2;
            total += tokens.Length * 2 - message.Length * 2;
            starts.Add(oldEnd);
            growth.Add(total);
            position = oldEnd;
        }
        output.Write(Data.AsSpan(position));
        var result = output.ToArray();

        // Maps an old offset to where it is now.
        int Map(int old)
        {
            var delta = 0;
            for (var i = 0; i < starts.Count && starts[i] <= old; i++) delta = growth[i];
            return old + delta;
        }

        var text = Messages.Select(m => (m.Message.Start, End: m.Message.Start + m.Message.Length * 2)).ToList();
        var first = edits[0].Message.Start;
        for (var at = 0; at + 4 <= Data.Length; at += 2)
        {
            if (text.Any(r => at < r.End && at + 4 > r.Start)) continue;
            var value = BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan(at));
            if (value < first || value >= Data.Length || value % 2 != 0) continue;
            var moved = Map((int)value);
            if (moved != (int)value) BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(Map(at)), (uint)moved);
        }
        return result;
    }

    private static void WriteWord(Stream stream, ushort value)
    {
        stream.WriteByte((byte)(value >> 8));
        stream.WriteByte((byte)value);
    }
}

/// <summary>
/// A negotiation file (talk/*.BIN): section offsets at the start, the first section a table
/// of 2048 u32 offsets of messages (0xffffffff for none) ending with 0xfff5. Longer messages
/// go to the end of the file and the table entry follows.
/// </summary>
public sealed class P1TalkFile
{
    public const int TableEntries = 2048;
    public const ushort EndOfMessage = 0xfff5;

    private P1TalkFile(byte[] data, int table, List<(int Index, P1Message Message)> messages)
    {
        Data = data;
        TablePosition = table;
        Messages = messages;
    }

    public byte[] Data { get; }
    public int TablePosition { get; }
    public IReadOnlyList<(int Index, P1Message Message)> Messages { get; }

    public static P1TalkFile? Parse(byte[] data)
    {
        if (data.Length < 0x2020) return null;
        var table = (int)BinaryPrimitives.ReadUInt32LittleEndian(data);
        if (table is < 4 or > 0x100 || table + TableEntries * 4 > data.Length) return null;
        var messages = new List<(int, P1Message)>();
        for (var i = 0; i < TableEntries; i++)
        {
            var offset = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(table + i * 4));
            if (offset is 0 or uint.MaxValue || offset >= data.Length || offset % 2 != 0) continue;
            var p = (int)offset;
            while (p + 2 <= data.Length && BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(p)) != EndOfMessage) p += 2;
            if (p + 2 > data.Length) continue;
            messages.Add((i, new P1Message((int)offset, (p - (int)offset) / 2)));
        }
        return messages.Count == 0 ? null : new P1TalkFile(data, table, messages);
    }

    public ushort[] Tokens(P1Message message)
    {
        var tokens = new ushort[message.Length];
        for (var i = 0; i < tokens.Length; i++)
            tokens[i] = BinaryPrimitives.ReadUInt16BigEndian(Data.AsSpan(message.Start + i * 2));
        return tokens;
    }

    public byte[] Rebuild(IReadOnlyDictionary<int, ushort[]> replacements)
    {
        if (replacements.Count == 0) return Data;
        var output = new MemoryStream();
        output.Write(Data);
        var moved = new List<(int Index, int Offset)>();
        foreach (var (index, tokens) in replacements.OrderBy(r => r.Key))
        {
            while (output.Length % 16 != 0) output.WriteByte(0);
            moved.Add((Messages[index].Index, (int)output.Length));
            foreach (var token in tokens)
            {
                output.WriteByte((byte)(token >> 8));
                output.WriteByte((byte)token);
            }
            output.WriteByte(0xff);
            output.WriteByte(0xf5);
        }
        var bytes = output.ToArray();
        foreach (var (tableIndex, offset) in moved)
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(TablePosition + tableIndex * 4), (uint)offset);
        return bytes;
    }
}
