using System.Diagnostics;
using System.Text.RegularExpressions;
using GameTranslationEngine.Core.Build;
using GameTranslationEngine.Core.Engines;
using GameTranslationEngine.Core.IO;
using GameTranslationEngine.Core.Iso;
using GameTranslationEngine.Core.Projects;
using GameTranslationEngine.Core.Tbf;

namespace GameTranslationEngine.Core.Persona1;

/// <summary>Where the text of Persona 1 lives, and how the TBF files are named.</summary>
public static partial class P1Sources
{
    public const string PackDirectory = "PSP_GAME/USRDIR/pack";
    public const string TalkDirectory = PackDirectory + "/talk";
    public static readonly string[] EventArchives = ["E0.BIN", "E1.BIN", "E2.BIN", "E3.BIN", "E4.BIN"];

    public static string TalkName(string file) => "talk_" + Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
    public static string EventName(string archive, int chunk) =>
        $"{Path.GetFileNameWithoutExtension(archive).ToLowerInvariant()}_{chunk:d4}";

    public static IEnumerable<string> TalkFiles(IsoIndex iso) =>
        iso.Enumerate().Where(e => !e.IsDirectory && e.Path.StartsWith(TalkDirectory + "/", StringComparison.OrdinalIgnoreCase))
            .Select(e => e.Path).Order(StringComparer.OrdinalIgnoreCase);

    public static byte[] Read(IsoIndex iso, string path)
    {
        var entry = iso.Get(path);
        return iso.Open(entry).ReadBytes(0, (int)entry.Size);
    }

    /// <summary>"msg_00042" → 42.</summary>
    public static bool TryKey(string key, out int value)
    {
        value = 0;
        return key.StartsWith("msg_") && int.TryParse(key.AsSpan(4), out value);
    }

    [GeneratedRegex(@"^(e\d)_(\d{4})$")]
    public static partial Regex EventPattern();
}

/// <summary>Compiles the translations of Persona 1 (negotiations and events) into the ISO.</summary>
public sealed class P1Compiler(TranslationProject project) : IProjectCompiler
{
    /// <summary>Longest line of the original dialogue, in characters; longer lines are reported.</summary>
    private const int LineLimit = 44;

    public BuildReport Validate(IProgress<(string Step, double Fraction)>? progress = null,
        CancellationToken cancellation = default)
    {
        var watch = Stopwatch.StartNew();
        using var iso = project.OpenIso();
        var (_, report) = Compile(iso, progress, cancellation);
        return report with { Elapsed = watch.Elapsed };
    }

    public BuildReport Build(string output, IProgress<(string Step, double Fraction)>? progress = null,
        CancellationToken cancellation = default)
    {
        var watch = Stopwatch.StartNew();
        if (Path.GetFullPath(output).Equals(Path.GetFullPath(project.IsoPath), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("A ISO gerada não pode substituir a original.");
        using var iso = project.OpenIso();
        var (files, report) = Compile(iso, progress, cancellation);
        if (!report.Succeeded) return report with { Elapsed = watch.Elapsed };

        var plan = IsoRebuild.Plan(iso, files.Select(f => (f.Key, (long)f.Value.Length)));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        progress?.Report(("Gravando a ISO", 0));
        plan.Write(output, [.. files.Select(f => new IsoReplacement(f.Key, f.Value.Length, s => s.Write(f.Value)))],
            new Progress<double>(f => progress?.Report(("Gravando a ISO", f))), cancellation);

        var issues = report.Issues.ToList();
        progress?.Report(("Conferindo a ISO gerada", 0));
        using (var built = IsoIndex.Read(DiscImage.Open(output)))
            foreach (var (path, bytes) in files)
                if (!P1Sources.Read(built, path).AsSpan().SequenceEqual(bytes))
                    issues.Add(new BuildIssue(IssueLevel.Error, path, null, "O arquivo gravado na ISO não confere com o compilado."));
        return report with { Issues = issues, OutputPath = issues.Any(i => i.Level == IssueLevel.Error) ? null : output, Elapsed = watch.Elapsed };
    }

    private (Dictionary<string, byte[]> Files, BuildReport Report) Compile(IsoIndex iso,
        IProgress<(string Step, double Fraction)>? progress, CancellationToken cancellation)
    {
        var issues = new List<BuildIssue>();
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var rebuilt = new List<string>();
        int tbfFiles = 0, translated = 0, changed = 0;
        var directory = Path.Combine(project.MessagesDirectory, "persona1");
        var documents = Directory.Exists(directory)
            ? Directory.GetFiles(directory, "*.tbf").Order(StringComparer.OrdinalIgnoreCase).ToList() : [];

        // Talk files: one TBF each.
        var eventChanges = new Dictionary<string, Dictionary<int, byte[]>>(StringComparer.OrdinalIgnoreCase);
        var done = 0;
        foreach (var path in documents)
        {
            cancellation.ThrowIfCancellationRequested();
            progress?.Report(("Compilando os textos", (double)++done / documents.Count));
            var name = Path.GetFileNameWithoutExtension(path);
            TbfDocument document;
            try { document = TbfDocument.Load(path); }
            catch (InvalidDataException error)
            {
                issues.Add(new BuildIssue(IssueLevel.Error, name + ".tbf", null, error.Message));
                continue;
            }
            tbfFiles++;
            translated += document.TranslatedCount;
            if (document.TranslatedCount == 0) continue;

            if (name.StartsWith("talk_"))
            {
                var isoPath = P1Sources.TalkFiles(iso).FirstOrDefault(p => P1Sources.TalkName(p) == name);
                var talk = isoPath is null ? null : P1TalkFile.Parse(P1Sources.Read(iso, isoPath));
                if (talk is null) { issues.Add(new BuildIssue(IssueLevel.Error, name + ".tbf", null, "O arquivo não existe mais na ISO.")); continue; }
                var replacements = Translate(document, name, key => talk.Messages.ToList().FindIndex(m => m.Index == key),
                    index => talk.Tokens(talk.Messages[index].Message), issues, ref changed);
                if (replacements.Count == 0) continue;
                files[isoPath!] = talk.Rebuild(replacements);
                rebuilt.Add(Path.GetFileName(isoPath));
            }
            else if (P1Sources.EventPattern().Match(name) is { Success: true } match)
            {
                var archivePath = P1Sources.PackDirectory + "/" + match.Groups[1].Value.ToUpperInvariant() + ".BIN";
                var archive = P1AllArchive.Parse(P1Sources.Read(iso, archivePath));
                var chunkIndex = int.Parse(match.Groups[2].Value);
                if (archive is null || chunkIndex >= archive.Chunks.Count) { issues.Add(new BuildIssue(IssueLevel.Error, name + ".tbf", null, "O trecho não existe mais na ISO.")); continue; }
                var chunk = P1EventChunk.Parse(archive.Chunk(chunkIndex));
                if (chunk is null) { issues.Add(new BuildIssue(IssueLevel.Error, name + ".tbf", null, "O trecho não pôde ser lido.")); continue; }
                var replacements = Translate(document, name, key => chunk.Messages.ToList().FindIndex(m => m.Message.Start == key),
                    index => chunk.Tokens(chunk.Messages[index].Message), issues, ref changed);
                if (replacements.Count == 0) continue;
                if (!eventChanges.TryGetValue(archivePath, out var chunks)) eventChanges[archivePath] = chunks = [];
                chunks[chunkIndex] = chunk.Rebuild(replacements);
            }
        }

        foreach (var (archivePath, chunks) in eventChanges)
        {
            var archive = P1AllArchive.Parse(P1Sources.Read(iso, archivePath))!;
            files[archivePath] = archive.Rebuild(chunks);
            rebuilt.Add($"{Path.GetFileName(archivePath)} ({chunks.Count})");
        }
        return (files, new BuildReport(issues, tbfFiles, translated, changed, files.Count, rebuilt, null, TimeSpan.Zero));
    }

    /// <summary>The replaced messages of a document, by message index; problems go to <paramref name="issues"/>.</summary>
    private static Dictionary<int, ushort[]> Translate(TbfDocument document, string name, Func<int, int> find,
        Func<int, ushort[]> original, List<BuildIssue> issues, ref int changed)
    {
        var result = new Dictionary<int, ushort[]>();
        var folded = 0;
        foreach (var item in document.Entries.Where(e => e.IsTranslated))
        {
            var index = P1Sources.TryKey(item.Key, out var key) ? find(key) : -1;
            if (index < 0)
            {
                issues.Add(new BuildIssue(IssueLevel.Error, name + ".tbf", item.Key, "O texto não existe mais no arquivo."));
                continue;
            }
            var before = original(index);
            var expected = P1Text.Placeholders(P1Text.Decode(before));
            if (!P1Text.Placeholders(item.Translation).SequenceEqual(expected))
            {
                issues.Add(new BuildIssue(IssueLevel.Error, name + ".tbf", item.Key,
                    "Os códigos {xxxx} precisam ser os mesmos do original, na mesma ordem: " + string.Join("", expected)));
                continue;
            }
            try
            {
                var tokens = P1Text.Encode(item.Translation, out var count);
                folded += count;
                var longest = item.Translation.Split('\n').Max(l => P1Text.Placeholders(l).Aggregate(l, (a, p) => a.Replace(p, "")).Length);
                if (longest > LineLimit)
                    issues.Add(new BuildIssue(IssueLevel.Warning, name + ".tbf", item.Key, $"Linha com {longest} caracteres (o original chega a {LineLimit}): pode passar da caixa."));
                if (!tokens.SequenceEqual(before)) { result[index] = tokens; changed++; }
            }
            catch (InvalidDataException error)
            {
                issues.Add(new BuildIssue(IssueLevel.Error, name + ".tbf", item.Key, error.Message));
            }
        }
        if (folded > 0)
            issues.Add(new BuildIssue(IssueLevel.Warning, name + ".tbf", null, $"{folded} letra(s) acentuada(s) saíram sem acento: a fonte do jogo não tem acentos."));
        return result;
    }
}
