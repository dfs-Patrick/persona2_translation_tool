using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using GameTranslationEngine.Core.Extraction;
using GameTranslationEngine.Core.GameData;
using GameTranslationEngine.Core.IO;
using GameTranslationEngine.Core.Iso;
using GameTranslationEngine.Core.Tbf;

namespace GameTranslationEngine.Core.Eboot;

/// <summary>Generates the US executable's TBFs without replacing saved work.</summary>
internal static class EbootTextExtractor
{
    public static TranslationAreaReport Generate(IsoIndex iso, string directory, CancellationToken cancellation)
    {
        using var catalog = GameResources.ReadJson("is/eboot_text_slots.json");
        var data = iso.Open("PSP_GAME/SYSDIR/EBOOT.BIN").ReadAll();
        var elf = data.AsSpan().StartsWith(ElfImage.Magic) ? data : PrxDecrypter.Decrypt(data);
        if (!Convert.ToHexString(SHA256.HashData(elf)).Equals(
                catalog.RootElement.GetProperty("elfSha256").GetString(), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("O EBOOT não corresponde à revisão americana ULUS-10584 desta extração.");

        var glyphs = EbootTextCompiler.LoadGlyphs();
        var characters = glyphs.ToDictionary(pair => pair.Value, pair => pair.Key);
        var existing = new HashSet<string>(StringComparer.Ordinal);
        var differences = new List<string>();
        foreach (var path in System.IO.Directory.EnumerateFiles(directory, "*.tbf", SearchOption.AllDirectories))
        {
            cancellation.ThrowIfCancellationRequested();
            try
            {
                var document = TbfDocument.Load(path);
                if (document.OriginalDirectory.Equals(EbootTextCompiler.Directory, StringComparison.OrdinalIgnoreCase))
                    existing.UnionWith(document.Entries.Select(entry => entry.Key));
            }
            catch (Exception error) when (error is JsonException or InvalidDataException)
            {
                differences.Add($"{Path.GetRelativePath(directory, path)}: arquivo inválido mantido ({error.Message}).");
            }
        }

        var slots = catalog.RootElement.GetProperty("slots").EnumerateArray().ToList();
        var legacyCount = catalog.RootElement.GetProperty("legacySlotCount").GetInt32();
        var created = 0;
        var kept = 0;
        var targetDirectory = Path.Combine(directory, "EBOOT");
        System.IO.Directory.CreateDirectory(targetDirectory);
        for (var start = 0; start < slots.Count;)
        {
            cancellation.ThrowIfCancellationRequested();
            var legacy = start < legacyCount;
            var end = Math.Min(start + 200, legacy ? legacyCount : slots.Count);
            var name = legacy ? $"EBOOT_{start / 200 + 1:00}"
                : $"EBOOT_EXTRA_{(start - legacyCount) / 200 + 1:00}";
            var rows = new JsonArray();
            for (var i = start; i < end; i++)
            {
                var offset = slots[i][0].GetInt32();
                var size = slots[i][1].GetInt32();
                var key = $"eboot_{offset:X4}";
                if (existing.Contains(key)) continue;
                var original = elf.AsSpan(offset, size);
                if (BinaryPrimitives.ReadUInt16BigEndian(elf.AsSpan(offset + size)) != 0xffff)
                    throw new InvalidDataException($"{key}: marcador de fim ausente no EBOOT.");
                var text = new StringBuilder();
                for (var at = 0; at < size; at += 2)
                {
                    var code = BinaryPrimitives.ReadUInt16BigEndian(original[at..]);
                    text.Append(characters.TryGetValue(code, out var character) ? character.ToString() : $"\\x{code:X4}");
                }
                if (!EbootTextCompiler.Encode(text.ToString(), glyphs).AsSpan().SequenceEqual(original))
                    throw new InvalidDataException($"{key}: a codificação do original não reproduz os bytes do EBOOT.");
                rows.Add(new JsonObject
                {
                    ["info"] = new JsonObject { ["msg_key"] = key, ["before_msg"] = key + ":", ["after_msg"] = "" },
                    ["text"] = new JsonObject { ["before"] = text.ToString(), ["after"] = "" },
                });
            }
            if (rows.Count == 0) kept++;
            else
            {
                var path = Path.Combine(targetDirectory, name + ".tbf");
                var suffix = 1;
                while (File.Exists(path))
                    path = Path.Combine(targetDirectory, $"{name}_complemento_{suffix++:00}.tbf");
                var document = new JsonObject
                {
                    ["header"] = new JsonObject
                    {
                        ["originalDirectory"] = EbootTextCompiler.Directory,
                        ["originalFilename"] = Path.GetFileNameWithoutExtension(path) + ".msg",
                        ["context"] = new JsonObject
                        {
                            ["location"] = "PSP_GAME/SYSDIR/EBOOT.BIN",
                            ["summary"] = "Preserve os códigos \\xHHHH e a ordem deles. A compilação confere o espaço original do texto.",
                        },
                    },
                    ["translation"] = rows,
                };
                using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
                using var writer = new Utf8JsonWriter(output, new JsonWriterOptions { Indented = true,
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
                document.WriteTo(writer);
                foreach (var row in rows)
                    existing.Add(row!["info"]!["msg_key"]!.GetValue<string>());
                created++;
            }
            start = end;
        }
        return new TranslationAreaReport(created, kept, slots.Count, differences);
    }
}
