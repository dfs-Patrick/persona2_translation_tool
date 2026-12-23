using System.Buffers.Binary;
using GameTranslationEngine.Core.Archives;
using GameTranslationEngine.Core.Text;

namespace GameTranslationEngine.Core.Scripts;

/// <summary>
/// A demon contact bank of TM_EVE.BNP: a count, a table of message offsets, then the
/// messages. The bank is RLE-packed into a fixed number of disc sectors, so an edited
/// bank has to fit the space the loader reserved for it.
/// </summary>
public sealed class ContactBank
{
    private readonly ReadOnlyMemory<byte> _data;
    private readonly int[] _offsets;
    private readonly ushort _tag;
    private readonly int _packedSize;
    private readonly int _sectorSpace;

    /// <summary>Number of messages (including those with no text).</summary>
    public int Count => _offsets.Length - 1;

    /// <param name="data">The unpacked bank.</param>
    /// <param name="tag">Tag of the BNP entry header.</param>
    /// <param name="packedSize">Size of the original BNP entry, header included.</param>
    /// <param name="sectorSpace">Bytes the entry may occupy: up to the next BNP entry.</param>
    public ContactBank(ReadOnlyMemory<byte> data, ushort tag, int packedSize, int sectorSpace)
    {
        _data = data;
        _tag = tag;
        _packedSize = packedSize;
        _sectorSpace = sectorSpace;
        var count = BinaryPrimitives.ReadInt32LittleEndian(data.Span);
        if (count < 1 || count > (data.Length - 4) / 4)
            throw new InvalidDataException("Contagem inválida no banco de contatos.");
        _offsets = new int[count + 1];
        _offsets[^1] = data.Length;
        var previous = 4 + 4 * count - 2;
        for (var i = 0; i < count; i++)
        {
            var offset = BinaryPrimitives.ReadInt32LittleEndian(data.Span[(4 + i * 4)..]);
            if ((offset & 1) != 0 || offset <= previous || offset > data.Length - 2)
                throw new InvalidDataException("Endereço inválido no banco de contatos.");
            previous = _offsets[i] = offset;
        }
    }

    /// <summary>The text the TBF shows: "\" and "[" in the text are escaped.</summary>
    public static string FormatMessage(Message message) =>
        new Message(message.Parts
            .Select(part => part is TextPart text ? new TextPart(text.Text.Replace("\\", "\\\\").Replace("[", "\\[")) : part)
            .ToList()).ToText();

    /// <summary>Message <paramref name="index"/> and the bytes it occupies (terminator included).</summary>
    public (Message Message, byte[] Bytes) Read(int index, MessageContext context)
    {
        var data = _data.Span[_offsets[index].._offsets[index + 1]];
        var message = Message.Decode(data, context.At(context.File, _offsets[index]), out var length,
            preserveControlWords: true);
        return (message, data[..length].ToArray());
    }

    /// <summary>
    /// Rebuilds the bank with new bytes for some messages (table index → original length and
    /// new bytes) and packs it for the BNP. The unpacked bank keeps its size.
    /// </summary>
    public byte[] Pack(IReadOnlyDictionary<int, (int OriginalLength, byte[] Translation)> edits)
    {
        var size = _data.Length + edits.Values.Sum(edit => edit.Translation.Length - edit.OriginalLength);
        if (size > _data.Length)
            throw new InvalidDataException(
                $"O banco de contatos ultrapassa a capacidade original em {size - _data.Length} bytes. Encurte as traduções desse arquivo.");

        var bank = new byte[_data.Length];
        var source = _data.Span;
        source[.._offsets[0]].CopyTo(bank);
        var position = _offsets[0];
        for (var i = 0; i < Count; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(bank.AsSpan(4 + i * 4), position);
            var original = source[_offsets[i].._offsets[i + 1]];
            if (edits.TryGetValue(i, out var edit))
            {
                edit.Translation.CopyTo(bank.AsSpan(position));
                position += edit.Translation.Length;
                original = original[edit.OriginalLength..]; // whatever follows the terminator stays
            }
            original.CopyTo(bank.AsSpan(position));
            position += original.Length;
        }

        // The loader reads whole sectors: the packed bank must be at least as long as the
        // sectors it was given, so short results are padded with literal runs.
        var packed = Rle.Compress(bank);
        var minimum = _sectorSpace - 2048 + 1 - 12;
        if (packed.Length < minimum) packed = ExtendLiterals(packed, minimum);
        if (packed.Length + 12 > _sectorSpace || packed.Length > bank.Length)
            throw new InvalidDataException(
                $"O banco de contatos não cabe no espaço reservado no disco ({packed.Length + 12} de {_sectorSpace} bytes; original: {_packedSize}). Encurte as traduções desse arquivo.");

        var entry = new byte[12 + packed.Length];
        entry[0] = 1; // type: other
        entry[1] = 1; // compression: RLE
        BinaryPrimitives.WriteUInt16LittleEndian(entry.AsSpan(2), _tag);
        BinaryPrimitives.WriteInt32LittleEndian(entry.AsSpan(4), entry.Length);
        BinaryPrimitives.WriteInt32LittleEndian(entry.AsSpan(8), bank.Length);
        packed.CopyTo(entry, 12);
        return entry;
    }

    /// <summary>Makes an RLE stream longer by splitting literal runs, without changing what it unpacks to.</summary>
    private static byte[] ExtendLiterals(byte[] compressed, int minimum)
    {
        var output = new List<byte>(minimum);
        var extra = minimum - compressed.Length;
        var at = 0;
        while (at < compressed.Length)
        {
            var control = compressed[at++];
            if ((control & 0x80) != 0)
            {
                output.Add(control);
                output.Add(compressed[at++]);
                continue;
            }
            var length = control + 1;
            var split = Math.Min(extra, length - 1);
            extra -= split;
            for (var i = 0; i < split; i++)
            {
                output.Add(0);
                output.Add(compressed[at++]);
            }
            var rest = length - split;
            output.Add((byte)(rest - 1));
            for (var i = 0; i < rest; i++) output.Add(compressed[at++]);
        }
        if (extra > 0)
            throw new InvalidDataException("O banco de contatos ficou menor do que o espaço que o carregador espera.");
        return output.ToArray();
    }
}
