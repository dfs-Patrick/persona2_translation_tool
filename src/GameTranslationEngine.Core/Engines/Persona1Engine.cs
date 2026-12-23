using GameTranslationEngine.Core.Editing;
using GameTranslationEngine.Core.Extraction;
using GameTranslationEngine.Core.GameData;
using GameTranslationEngine.Core.Images;
using GameTranslationEngine.Core.Iso;
using GameTranslationEngine.Core.Persona1;
using GameTranslationEngine.Core.Projects;
using GameTranslationEngine.Core.Tbf;

namespace GameTranslationEngine.Core.Engines;

/// <summary>
/// Shin Megami Tensei: Persona, PSP, US (ULUS-10432). The text is English: the
/// negotiations (talk/*.BIN) and the events (E0–E4.BIN) are read as 16-bit
/// big-endian tokens and compiled back into the ISO, with the files that grow moved
/// to the end of their container.
/// </summary>
public sealed class Persona1Engine : IGameEngine
{
    public const string GameId = "ULUS-10432";

    public string Id => "persona1-psp";
    public string Name => "Persona 1 (PSP, US)";

    public string Description =>
        "Tradução do inglês: eventos (E0–E4) e negociações com demônios, compilados de volta na ISO. A fonte do jogo não tem acentos. A ISO precisa ser a americana (ULUS-10432).";

    public string ExpectedIso => SupportedGames.Describe(GameId);

    public bool Supports(IsoIdentity identity) => identity.GameId == GameId;

    public string DescribeGame(string gameId) => SupportedGames.Describe(gameId);

    public TranslationAreaReport GenerateTranslationArea(IsoIndex iso, string messagesDirectory,
        IProgress<double>? progress, CancellationToken cancellation)
    {
        var directory = Path.Combine(messagesDirectory, "persona1");
        Directory.CreateDirectory(directory);
        int created = 0, kept = 0, total = 0, step = 0;
        var talk = P1Sources.TalkFiles(iso).ToList();
        var count = talk.Count + P1Sources.EventArchives.Length;

        foreach (var path in talk)
        {
            cancellation.ThrowIfCancellationRequested();
            progress?.Report((double)step++ / count);
            var file = P1TalkFile.Parse(P1Sources.Read(iso, path));
            if (file is null) continue;
            var messages = file.Messages.Select(m => ($"msg_{m.Index:d5}", "", P1Text.Decode(file.Tokens(m.Message)), "")).ToList();
            total += messages.Count;
            Save(Path.Combine(directory, P1Sources.TalkName(path) + ".tbf"), P1Sources.TalkDirectory, Path.GetFileName(path), messages, ref created, ref kept);
        }
        foreach (var archiveName in P1Sources.EventArchives)
        {
            cancellation.ThrowIfCancellationRequested();
            progress?.Report((double)step++ / count);
            var path = P1Sources.PackDirectory + "/" + archiveName;
            if (iso.Find(path) is null) continue;
            var archive = P1AllArchive.Parse(P1Sources.Read(iso, path));
            if (archive is null) continue;
            for (var i = 0; i < archive.Chunks.Count; i++)
            {
                var chunk = P1EventChunk.Parse(archive.Chunk(i));
                if (chunk is null) continue;
                var messages = chunk.Messages.Select(m => ($"msg_{m.Message.Start:d5}", "", P1Text.Decode(chunk.Tokens(m.Message)), "")).ToList();
                total += messages.Count;
                Save(Path.Combine(directory, P1Sources.EventName(archiveName, i) + ".tbf"), P1Sources.PackDirectory, $"{archiveName}#{i:d4}", messages, ref created, ref kept);
            }
        }
        return new TranslationAreaReport(created, kept, total, []);
    }

    private static void Save(string target, string originalDirectory, string originalFilename,
        List<(string, string, string, string)> messages, ref int created, ref int kept)
    {
        if (File.Exists(target)) { kept++; return; }
        TbfDocument.Create(originalDirectory, originalFilename, messages).Save(target);
        created++;
    }

    public IReadOnlyList<GameImageSource> DiscoverImages(IsoIndex iso) => [];

    public IProjectCompiler CreateCompiler(TranslationProject project) => new P1Compiler(project);

    public (string Group, string Label) DescribeTbf(string originalDirectory, string originalFilename) =>
        originalFilename.Contains('#')
            ? ("Eventos", originalFilename.Replace(".BIN#", " · trecho "))
            : ("Negociação com demônios", Path.GetFileNameWithoutExtension(originalFilename));

    /// <summary>Only the events have a measured layout; the negotiations wrap by themselves.</summary>
    public TextLimits GetTextLimits(string originalDirectory, string originalFilename = "") =>
        originalFilename.Contains('#') ? P1Limits.Events : TextLimits.None;

    public IReadOnlyCollection<string> CommandNames { get; } = [];

    public IFontTools? Fonts => null;

    public Stream? OpenArtwork(Artwork kind) => GameResources.Open(kind switch
    {
        Artwork.Logo => "persona1/art/logo.png",
        _ => "persona1/art/background.png",
    });
}
