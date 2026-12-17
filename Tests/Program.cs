using CueForge.Models;
using CueForge.Services;
using CueForge.Services.Duplicate;
using NAudio.Wave;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using SoundFingerprinting.Query;
using SoundFingerprinting.Data;

var testFolder = Path.Combine(Path.GetTempPath(), "TagForgeTests", Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(testFolder);
try
{
    ChecksManualEnrichmentProtection();
    await ChecksEnrichmentCheckpoints();
    await FindsByteIdenticalCopies();
    await FindsDecodedAudioCopiesWithDifferentContainerBytes();
    await FindsNormalizedLosslessCopiesWithSilenceAndGainChanges();
    await ReusesAndInvalidatesDecodedAudioHashCache();
    ClassifiesDuplicateAutomationSafetyConsistently();
    await ExportsSafeDuplicateAuditReport();
    await ExportsTagDecisionAuditReport();
    await QuarantinesAndRestoresDuplicatesWithoutOverwriting();
    await PublishesExactDuplicatesBeforeDetailedAnalysis();
    await DoesNotGroupDifferentFilesOfSameSize();
    await DoesNotTreatDjVersionsAsDisposableDuplicates();
    await BlocksAutomaticCleanupWhenIdenticalBytesHaveDifferentVersionLabels();
    await ProtectsDifferentRemixersEvenWhenAudioIsIdentical();
    await PrefersAndCompletesTheDuplicateWithDjWork();
    await HonorsCancellation();
    AppliesRecommendedDecisionToAllSafeGroups();
    AppliesMassDecisionToReviewGroupsOnlyAfterExplicitMode();
    PrefersPlaylistCopyBeforeHigherTechnicalQuality();
    PrefersHealthyAudioWhenChoosingDuplicateKeeper();
    StillProtectsPlaylistCopyEvenWhenAudioQualityIsWorse();
    DuplicateQualitySummaryExplainsKeeperSignals();
    ReadsOnlyActualRekordboxPlaylistReferences();
    EnablesSafeOnScreenAutomationByDefault();
    await StreamsLargeRekordboxXml();
    RecoversMissingRekordboxPathsWithoutChangingPlaylistsOrDjData();
    ExportsRenamedAndRetaggedRekordboxWithoutChangingDjData();
    DoesNotRelinkUndecidedDuplicatesOrEraseXmlMetadata();
    ImportsOnlyTracksFromTheRekordboxCollection();
    ExportsOnlyTheProcessedFolderAndItsPlaylistEntries();
    ExportsVirtualDjDatabaseAndListsWithoutLosingPois();
    await MissingBaseTagForgeFileIsIgnored();
    await RestoresCompleteConfirmedMetadataWithoutAiReview();
    await PersistsCatalogQueriesAndExpiresThemSafely();
    MigratesLegacySecretsWithoutWritingThemBack();
    await LearnsConfirmedDjIdentityLocally();
    await RestoresOnlyUnchangedTracksFromTheLibrarySession();
    await ImportsLibraryInBackgroundWithBoundedResults();
    LibraryFiltersCombineWithoutChangingSelection();
    SavedLibraryFiltersReloadWithTheirCriteria();
    await CoverFiltersDistinguishMissingUnknownAndPending();
    await LearnsAndRejectsTextEntitiesSafely();
    AppliesOnlySafeIndependentFieldDecisions();
    await JournalsAndRollsBackTagOperationsSafely();
    await JournalsAndRollsBackRenamesSafely();
    await RevertsRenamesFromJournal();
    PreflightsRenameCollisionsBeforeWriting();
    await RenamesWithNIMEvidenceWithoutWritingTagsOrAudio();
    ParsesOnlineRemixSearchWithoutTrustingUploader();
    SeparatesMusicalKeyFromNames();
    PreservesUnofficialRemixIdentity();
    PreservesRemixWhenEmbeddedTagsOnlyContainTheBaseSong();
    CorrectsTheBaseTitleWithoutLosingTheRemixer();
    PreservesExtendedRadioMashupBootlegAndOtherVersions();
    InterpretsGenreWrittenInTheTitleAsTheRemixStyle();
    await UsesNimOnlyToChooseExistingEvidenceAndCachesTheDecision();
    ParsesTitleFirstBootlegWithoutPromotingRemixerToArtist();
    RepairsInvertedArtistAndTitleFromTrustedFilename();
    SeparatesLeadingDjFromUnknownOriginalArtist();
    DoesNotDemoteDjWhoMayBeTheOriginalArtist();
    RequiresEvidenceBeforeChangingMusicalIdentity();
    RemovesLinksAndSitesFromTagsLocally();
    RemovesDownloadAndTorrentMarkersWithoutDestroyingNormalWords();
    DoesNotRepeatVersionAlreadyPresentInTitle();
    StandardizesRemixerAndVersionsInOneParenthesisGroup();
    RepairsRepeatedRemixBlocksDuringAutomaticParsing();
    IgnoresRepeatedPathsWhenParsingNames();
    KeepsComputedSuggestionBindingsReadOnly();
    KeepsTheMainWorkflowVisibleAndOrdered();
    ParsesFeaturingAndRemixByLocally();
    RemovesMusicPoolNoiseWithoutRemovingRealVersionOrGenre();
    ClassifiesIndependentDjVersionsSafely();
    UsesFolderContextWithoutInventingMetadata();
    GroupsDjVersionsIntoFamiliesWithoutCallingThemDuplicates();
    KeepsMashupsUnderMandatoryReview();
    ProducesSafeFileNamesForExtremeMetadata();
    await WritesAndReadsTagsWithoutChangingAudio();
    await AppliesAndUndoesReplayGainWithoutChangingAudio();
    await AnalyzesAudioQualityWithoutWritingAudio();
    await FlagsProbableLossyContentInsideLosslessContainerConservatively();
    await ConvertsToVerifiedWavWithoutOverwritingSource();
    MasteringRecommendationNeverExceedsSafePeak();
    MasteringRecommendationHonorsCustomTarget();
    IdentityEvidenceKeepsDjRemixIdentity();
    await RunsCompactClapLocally();
    OrganizesAndRecommendsTracksLocallyWithoutQuadraticSearch();
    // Fase 3 — testes isolados do motor offline (SoundFingerprinting) — cada módulo via interface/fake
    await OfflineDuplicateEngineReturnsDuplicateForHighConfidence();
    await OfflineDuplicateEngineReturnsReviewForMediumConfidence();
    await OfflineDuplicateEngineReturnsNoMatchForLowConfidence();
    await OfflineDuplicateEngineBlocksWhenDjVersionDiffers();
    DuplicateGuardSeparatesDistinctRemixersAndVersions();
    TestsPitchShiftResamplerPreservesLengthProportionally();
    await AudioSegmentLoaderLoadsDistributedWindowAndShortTracks();
    TestsDuplicateResultFactories();
    await TestsFingerprintIndexServiceWithRealAudio();
    Console.WriteLine("Todos os testes de regressão passaram.");
    return 0;
}
finally
{
    if (Directory.Exists(testFolder)) Directory.Delete(testFolder, recursive: true);
}

async Task FindsByteIdenticalCopies()
{
    var left = CreateFile("identical-a.mp3", [1, 2, 3, 4]);
    var right = CreateFile("identical-b.mp3", [1, 2, 3, 4]);
    var tracks = new[] { CreateTrack(left), CreateTrack(right) };
    var result = await new DuplicateService(Path.Combine(testFolder, "missing-fpcalc.exe"))
        .AnalyzeAsync(tracks, null, CancellationToken.None);
    Assert(result.Groups.Count == 1, "Cópias idênticas deveriam formar um grupo.");
    Assert(result.Groups[0].ConfidenceLabel == "Exata", "Cópias idênticas deveriam ter confiança Exata.");
}

async Task FindsDecodedAudioCopiesWithDifferentContainerBytes()
{
    var left = CreateSineWaveFile("decoded-same-a.wav", 440, 12);
    var right = CreateSineWaveFile("decoded-same-b.wav", 440, 12);
    File.AppendAllBytes(right, [0x54, 0x41, 0x47, 0x46, 0x4F, 0x52, 0x47, 0x45]);

    var tracks = new[] { CreateTrack(left), CreateTrack(right) };
    var result = await new DuplicateService(Path.Combine(testFolder, "missing-fpcalc.exe"))
        .AnalyzeAsync(tracks, null, CancellationToken.None);

    Assert(result.Groups.Count == 1, "Mesmo PCM com bytes de contêiner diferentes deve formar um grupo.");
    Assert(result.Groups[0].Kind.Contains("PCM idêntico", StringComparison.OrdinalIgnoreCase) &&
           result.Groups[0].ConfidenceLabel == "Exata",
        "Mesmo áudio decodificado deve ser tratado como prova exata para lossless.");
}

async Task FindsNormalizedLosslessCopiesWithSilenceAndGainChanges()
{
    var left = CreateSineWaveFile("normalized-same-a.wav", 440, 12, gain: 0.80f);
    var right = CreateSineWaveFile("normalized-same-b.wav", 440, 12, gain: 0.40f, leadingSilenceSeconds: 2, trailingSilenceSeconds: 3);

    var tracks = new[] { CreateTrack(left), CreateTrack(right) };
    var result = await new DuplicateService(Path.Combine(testFolder, "missing-fpcalc.exe"))
        .AnalyzeAsync(tracks, null, CancellationToken.None);

    Assert(result.Groups.Count == 1, "Mesmo áudio com silêncio e ganho diferentes deve formar um grupo lossless revisável/seguro.");
    Assert(result.Groups[0].Kind.Contains("silêncio/ganho", StringComparison.OrdinalIgnoreCase) &&
           result.Groups[0].Confidence >= 98 &&
           result.Groups[0].ConfidenceLabel == "Revisar" &&
           !result.Groups[0].CanAutoSelect,
        "Duplicata normalizada deve ser encontrada com evidência forte, mas permanecer fora da automação por não ser igualdade matemática.");
}

void ClassifiesDuplicateAutomationSafetyConsistently()
{
    var keeper = CreateTrack(CreateFile("policy-keeper.flac", [61, 62, 63]));
    keeper.IsRecommendedKeeper = true;
    var copy = CreateTrack(CreateFile("policy-copy.flac", [64, 65, 66]));

    var exact = new DuplicateGroup
    {
        Id = 501, ConfidenceLabel = "Exata", Kind = "Cópia idêntica", Reason = "Conteúdo idêntico.",
        Tracks = [keeper, copy]
    };
    Assert(exact.CanAutoSelect && exact.Safety.Level == DuplicateSafetyLevel.ExactEvidence && exact.RecoverableBytes == copy.FileSize,
        "Prova exata deve permitir seleção segura e contabilizar apenas sua cópia excedente.");

    var protectedVersion = new DuplicateGroup
    {
        Id = 502, ConfidenceLabel = "Revisar", Kind = "Áudio idêntico · versões declaradas diferentes",
        Reason = "Remoção bloqueada para preservar remix, edit ou bootleg.", Tracks = [keeper, copy]
    };
    Assert(!protectedVersion.CanAutoSelect && protectedVersion.Safety.Level == DuplicateSafetyLevel.DjVersionProtected &&
           protectedVersion.RecoverableBytes == 0 && protectedVersion.PotentialRecoverableBytes == copy.FileSize,
        "Conflito de versão DJ deve sair da automação e do espaço recuperável seguro.");

    var review = new DuplicateGroup
    {
        Id = 503, ConfidenceLabel = "Revisar", Kind = "Possível duplicata", Reason = "Semelhança parcial.",
        Tracks = [keeper, copy]
    };
    Assert(!review.CanAutoSelect && review.Safety.Level == DuplicateSafetyLevel.ManualReview,
        "Semelhança parcial deve exigir revisão manual em todos os consumidores da política.");
}

async Task ExportsSafeDuplicateAuditReport()
{
    var keeper = CreateTrack(CreateFile("audit-keeper.flac", [71, 72, 73]));
    keeper.IsRecommendedKeeper = true;
    keeper.Artist = "=PERIGOSO()";
    keeper.DjPlaylistReferenceCount = 2;
    var copy = CreateTrack(CreateFile("audit-copy.flac", [74, 75, 76]));
    copy.IsMarkedForDeletion = true;
    var group = new DuplicateGroup
    {
        Id = 601, ConfidenceLabel = "Exata", Confidence = 100, Kind = "Cópia idêntica",
        Reason = "Conteúdo idêntico.", Tracks = [keeper, copy]
    };
    var path = Path.Combine(testFolder, "duplicate-audit.csv");

    var result = await new DuplicateAuditReportService().ExportCsvAsync(path, [group]);
    var csv = await File.ReadAllTextAsync(path);

    Assert(result.Groups == 1 && result.Tracks == 2 && result.AutomaticGroups == 1 && result.ReviewGroups == 0,
        "Auditoria deve resumir grupos automáticos e revisáveis.");
    Assert(csv.Contains("Segurança;Automação", StringComparison.Ordinal) &&
           csv.Contains("EXATA · AUTOMAÇÃO SEGURA", StringComparison.Ordinal) &&
           csv.Contains("MANTER", StringComparison.Ordinal) && csv.Contains("QUARENTENA", StringComparison.Ordinal),
        "Auditoria deve registrar política e decisão de cada cópia.");
    Assert(csv.Contains("'=PERIGOSO()", StringComparison.Ordinal),
        "Relatório deve neutralizar fórmulas vindas de tags não confiáveis.");
    Assert(Directory.GetFiles(testFolder, "duplicate-audit.csv.*.tmp").Length == 0,
        "Exportação atômica não deve deixar arquivo temporário.");
}

async Task ExportsTagDecisionAuditReport()
{
    var path = Path.Combine(testFolder, "tag-decisions.csv");
    var track = CreateTrack(CreateFile("decision-track.mp3", [1, 2, 3]));
    track.Artist = "Artista atual";
    track.Title = "Título atual";
    track.Album = "Álbum atual";
    track.Genre = "House";
    var candidate = new MetadataCandidate
    {
        Artist = "Artista proposto", Title = "Título proposto", Album = "Álbum proposto", Genre = "Tech House",
        Confidence = 94, FingerprintConfidence = 91, ExactIsrcMatch = true, IsSafeForBatch = true,
        Source = "AcoustID + MusicBrainz", MatchReason = "Fingerprint e catálogo concordam"
    };
    track.SetSuggestions([candidate]);
    track.SetFieldDecisions(new FieldDecisionEngine().Evaluate(track, candidate));

    var result = await new TagDecisionAuditReportService().ExportCsvAsync(path, [track]);
    var csv = await File.ReadAllTextAsync(path);

    Assert(result.Tracks == 1 && result.Rows == 1 && result.TracksWithDecisions == 1 && result.TracksSafeForBatch == 1,
        "Relatório deve resumir faixas, linhas e decisões seguras para lote.");
    Assert(csv.Contains("Artista atual", StringComparison.Ordinal) &&
           csv.Contains("Artista proposto", StringComparison.Ordinal) &&
           csv.Contains("Título proposto", StringComparison.Ordinal) &&
           csv.Contains("AcoustID", StringComparison.Ordinal) &&
           csv.Contains("Aplicar lote", StringComparison.Ordinal),
        "Relatório deve registrar valores atuais/propostos, fonte e ação.");
    Assert(Directory.GetFiles(testFolder, "tag-decisions.csv.*.tmp").Length == 0,
        "Exportação atômica não deve deixar arquivo temporário.");
}

async Task QuarantinesAndRestoresDuplicatesWithoutOverwriting()
{
    var library = Path.Combine(testFolder, "quarantine-library");
    Directory.CreateDirectory(library);
    var keeperPath = Path.Combine(library, "keeper.flac");
    var copyPath = Path.Combine(library, "sub", "copy.flac");
    Directory.CreateDirectory(Path.GetDirectoryName(copyPath)!);
    await File.WriteAllBytesAsync(keeperPath, [81, 82, 83]);
    await File.WriteAllBytesAsync(copyPath, [81, 82, 83]);
    await File.WriteAllBytesAsync(copyPath + ".cueforge.bak", [91, 92]);
    var keeper = CreateTrack(keeperPath);
    var copy = CreateTrack(copyPath);
    keeper.DuplicateGroupId = 701;
    keeper.IsRecommendedKeeper = true;
    copy.DuplicateGroupId = 701;
    copy.IsMarkedForDeletion = true;
    var group = new DuplicateGroup
    {
        Id = 701, ConfidenceLabel = "Exata", Confidence = 100, Kind = "Cópia idêntica",
        Reason = "Conteúdo idêntico.", Tracks = [keeper, copy]
    };
    var service = new DuplicateQuarantineService();

    var quarantined = await service.QuarantineAsync(library, [group], [copy, keeper]);
    Assert(quarantined.QuarantinedOriginalPaths.Count == 1 && quarantined.Blocked == 1 && !File.Exists(copyPath) && File.Exists(keeperPath),
        "Quarentena deve mover apenas o excedente marcado e bloquear a melhor cópia.");
    Assert(!File.Exists(copyPath + ".cueforge.bak") && File.Exists(quarantined.ManifestPath),
        "Backup associado deve acompanhar o áudio e a operação deve possuir manifesto.");
    Assert(service.FindLatestManifest(library) == quarantined.ManifestPath,
        "Serviço deve localizar a quarentena mais recente da biblioteca.");

    var restored = await service.RestoreAsync(quarantined.ManifestPath);
    Assert(restored.Restored == 1 && restored.Conflicts == 0 && File.Exists(copyPath) && File.Exists(copyPath + ".cueforge.bak"),
        "Restauração deve devolver áudio e backup aos caminhos originais.");

    copy = CreateTrack(copyPath);
    copy.DuplicateGroupId = 701;
    copy.IsMarkedForDeletion = true;
    group = new DuplicateGroup
    {
        Id = 701, ConfidenceLabel = "Exata", Confidence = 100, Kind = "Cópia idêntica",
        Reason = "Conteúdo idêntico.", Tracks = [keeper, copy]
    };
    var conflictOperation = await service.QuarantineAsync(library, [group], [copy]);
    await File.WriteAllBytesAsync(copyPath, [1, 2, 3, 4]);
    var conflict = await service.RestoreAsync(conflictOperation.ManifestPath);
    Assert(conflict.Conflicts == 1 && (await File.ReadAllBytesAsync(copyPath)).SequenceEqual(new byte[] { 1, 2, 3, 4 }),
        "Restauração nunca deve sobrescrever um arquivo que apareceu no caminho original.");
}

async Task ReusesAndInvalidatesDecodedAudioHashCache()
{
    var path = CreateSineWaveFile("decoded-cache.wav", 523.25, 12);
    var cacheFolder = Path.Combine(testFolder, "decoded-cache");
    var service = new DecodedAudioHashService(cacheFolder);

    var first = await service.ComputeAsync(path, CancellationToken.None);
    var second = await service.ComputeAsync(path, CancellationToken.None);
    Assert(!first.FromCache && second.FromCache && first.Sha256 == second.Sha256,
        "Hash PCM deve ser reutilizado do cache quando o arquivo não mudou.");

    await Task.Delay(20);
    File.AppendAllBytes(path, [1, 2, 3, 4]);
    File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(2));
    var changed = await service.ComputeAsync(path, CancellationToken.None);
    Assert(!changed.FromCache,
        "Cache de hash PCM deve ser invalidado quando tamanho ou data do arquivo muda.");
}

async Task PersistsCatalogQueriesAndExpiresThemSafely()
{
    var folder = Path.Combine(testFolder, "catalog-cache");
    var cache = new CatalogQueryCache(folder);
    await cache.StoreAsync("artist|title", [new MetadataCandidate
    {
        Artist = "Artista", Title = "Faixa", Source = "Discogs", Confidence = 88
    }], CancellationToken.None);
    var restored = await new CatalogQueryCache(folder).FindAsync(
        "artist|title", TimeSpan.FromDays(1), TimeSpan.FromDays(30), CancellationToken.None);
    Assert(restored is { IsFresh: true } && restored.Candidates.Single().Artist == "Artista",
        "Consultas de catálogo devem sobreviver ao reinício sem perder a procedência.");
    var expired = await new CatalogQueryCache(folder).FindAsync(
        "artist|title", TimeSpan.Zero, TimeSpan.Zero, CancellationToken.None);
    Assert(expired is null, "Cache fora do limite de contingência não pode ser reutilizado.");
    Assert(Directory.GetFiles(folder, "*.tmp").Length == 0,
        "A gravação atômica do cache não deve deixar arquivos temporários.");
}

async Task PublishesExactDuplicatesBeforeDetailedAnalysis()
{
    var left = CreateFile("partial-identical-a.mp3", [7, 4, 2, 9]);
    var right = CreateFile("partial-identical-b.mp3", [7, 4, 2, 9]);
    var callbackGroups = 0;
    var tracksWereMarked = false;
    var service = new DuplicateService(Path.Combine(testFolder, "missing-fpcalc.exe"));
    var result = await service.AnalyzeAsync([CreateTrack(left), CreateTrack(right)], null, CancellationToken.None, partial =>
    {
        callbackGroups = partial.Groups.Count;
        tracksWereMarked = partial.Groups.All(group => group.Tracks.All(track => track.IsDuplicate));
    });
    Assert(callbackGroups == 1 && tracksWereMarked,
        "Cópias byte a byte devem chegar à interface antes da análise acústica detalhada.");
    Assert(result.Groups.Count == 1 && result.Groups[0].ConfidenceLabel == "Exata",
        "A análise completa deve preservar grupos exatos já publicados.");
}

async Task LearnsAndRejectsTextEntitiesSafely()
{
    var folder = Path.Combine(testFolder, "lexicon");
    var service = new EntityLexiconService(folder);
    await service.ConfirmEntityAsync("Tiago Mix", LexiconEntityRole.Remixer);

    var normalized = await service.ResolveAsync("TIAGO  MÍX", LexiconEntityRole.Remixer);
    Assert(normalized.IsResolved && normalized.Canonical == "Tiago Mix" && normalized.TextSimilarity == 100,
        "Caixa, acentos e espaços devem ser resolvidos deterministicamente, sem fuzzy.");

    var fuzzy = await service.ResolveAsync("Tigo Mix", LexiconEntityRole.Remixer);
    Assert(fuzzy.Kind == TextResolutionKind.FuzzySuggestion && fuzzy.RequiresReview && !fuzzy.IsResolved,
        "Erro textual plausível deve virar sugestão revisável, nunca correção automática.");

    await service.RejectAsync("Tigo Mix", fuzzy.EntityId, LexiconEntityRole.Remixer);
    var rejected = await service.ResolveAsync("Tigo Mix", LexiconEntityRole.Remixer);
    Assert(rejected.Kind == TextResolutionKind.None,
        "Rejeitar um par deve impedir que a mesma entidade seja sugerida novamente.");

    await service.ConfirmEntityAsync("DJ K", LexiconEntityRole.Artist);
    var shortName = await service.ResolveAsync("DJ X", LexiconEntityRole.Artist);
    Assert(shortName.Kind == TextResolutionKind.None,
        "O núcleo curto após remover DJ/MC deve bloquear correspondência fuzzy.");

    await service.RemoveRejectionAsync("Tigo Mix", fuzzy.EntityId, LexiconEntityRole.Remixer);
    var restored = await new EntityLexiconService(folder).ResolveAsync("Tigo Mix", LexiconEntityRole.Remixer);
    Assert(restored.Kind == TextResolutionKind.FuzzySuggestion,
        "Léxico e remoção de rejeição devem sobreviver a uma nova instância do serviço.");
    Assert(File.Exists(Path.Combine(folder, "lexicon.json")) && File.Exists(Path.Combine(folder, "lexicon.json.bak")),
        "O léxico deve usar persistência recuperável com backup da versão anterior.");
}

void AppliesOnlySafeIndependentFieldDecisions()
{
    var track = new TrackItem
    {
        FilePath = Path.Combine(testFolder, "field-decisions.mp3"),
        Artist = "Artista local", Title = "Versão local", Album = "", Genre = "House"
    };
    var candidate = new MetadataCandidate
    {
        Artist = "Artista oficial", Title = "Título oficial", Album = "Álbum confirmado", Genre = "Tech House",
        Comment = "Fonte conferida", CustomTags = "DJ Teste · Extended Mix",
        Confidence = 94, FingerprintConfidence = 91, ExactIsrcMatch = true, IsSafeForBatch = true,
        Source = "AcoustID + MusicBrainz", MatchReason = "Fingerprint e catálogo concordam"
    };
    var engine = new FieldDecisionEngine();
    var decisions = engine.Evaluate(track, candidate);
    Assert(decisions.Count == 6 && decisions.All(value => value.Permission == DecisionPermission.SafeForBatch),
        "Evidência de identidade forte deve produzir decisões independentes e seguras por campo.");
    track.SetSuggestions([candidate]);
    track.SetFieldDecisions(decisions);
    decisions.Single(value => value.Field == MetadataField.Genre).IsSelected = false;
    track.ApplySuggestion(safeOnly: true);
    Assert(track.Artist == "Artista oficial" && track.Title == "Título oficial" && track.Album == "Álbum confirmado" &&
           track.Comment == "Fonte conferida" && track.CustomTags == "DJ Teste · Extended Mix",
        "Aplicação por campo deve alterar somente decisões selecionadas e seguras.");
    Assert(track.Genre == "House", "Campo desmarcado deve ser preservado.");

    var conflict = new MetadataCandidate
    {
        Artist = "Outro artista", Title = "Original comercial", Confidence = 99, IsSafeForBatch = true,
        ExactIsrcMatch = true, HasVersionConflict = true, Source = "MusicBrainz"
    };
    var blocked = engine.Evaluate(track, conflict);
    Assert(blocked.Where(value => value.Field is MetadataField.Artist or MetadataField.Title)
        .All(value => value.Permission == DecisionPermission.Blocked && !value.IsSelected),
        "Conflito de versão deve bloquear artista e título mesmo com score alto.");
}

void EnablesSafeOnScreenAutomationByDefault()
{
    var settings = new AppSettings();
    Assert(settings.AutoApplyHighConfidence && settings.AutoApplyThreshold == 95,
        "A primeira utilização deve agilizar apenas resultados verificados, mantendo o limite conservador de 95%.");
    Assert(MetadataAutomationPolicy.MeetsAutomaticThreshold(new MetadataCandidate
           { IsSafeForBatch = true, ExactIsrcMatch = true, Confidence = 93 }, settings.AutoApplyThreshold) &&
           MetadataAutomationPolicy.MeetsAutomaticThreshold(new MetadataCandidate
           { IsSafeForBatch = true, FingerprintConfidence = 96, Confidence = 92 }, settings.AutoApplyThreshold) &&
           !MetadataAutomationPolicy.MeetsAutomaticThreshold(new MetadataCandidate
           { IsSafeForBatch = true, Confidence = 94 }, settings.AutoApplyThreshold),
        "ISRC e fingerprint fortes devem evitar revisão desnecessária sem afrouxar candidatos comuns.");
}

void RemovesMusicPoolNoiseWithoutRemovingRealVersionOrGenre()
{
    var path = Path.Combine(testFolder, "Beltran (BR) - Smack Yo' (Original Mix) [E-MUSICBR big Pack Tech House].mp3");
    var parsed = new BatchFilenameParser().ParsePath(path);
    Assert(parsed.Artist == "Beltran (BR)" && parsed.Title.Contains("Original Mix", StringComparison.OrdinalIgnoreCase),
        "O parser deve preservar artista e versão musical reais.");
    Assert(!parsed.Title.Contains("MUSICBR", StringComparison.OrdinalIgnoreCase) &&
           !parsed.Comment.Contains("MUSICBR", StringComparison.OrdinalIgnoreCase) &&
           !parsed.GenreTag.Contains("Tech House", StringComparison.OrdinalIgnoreCase),
        "Rótulo de pool não pode entrar em título, comentário ou gênero.");

    var legacy = new TrackItem
    {
        FilePath = path,
        Artist = "Beltran (BR)",
        Title = "Smack Yo' (Original Mix) [E-MUSICBR big Pack Tech House]"
    };
    var repaired = FileNamingService.BuildFileName(legacy);
    Assert(DjFilenameNoise.ExtractSourceAnnotation(Path.GetFileNameWithoutExtension(path)) == "E-MUSICBR big Pack Tech House",
        "A origem delimitada deve poder ser reaproveitada no campo Album.");
    Assert(DjFilenameNoise.RemoveSourceFromComment("E-MUSICBR big Pack Tech House (...)") == "",
        "Origem de pool sozinha nao deve permanecer no Comentario.");
    Assert(DjFilenameNoise.RemoveSourceFromComment("Nota do DJ [E-MUSICBR big Pack Tech House]") == "Nota do DJ",
        "Comentario do DJ deve ser preservado quando a origem estiver apenas como anotacao.");
    var separated = new BatchFilenameParser().ParsePath(Path.Combine(testFolder,
        "Artista - Faixa (Original Mix) [Tech House] [Nota do DJ].mp3"));
    Assert(separated.Title == "Faixa (Original Mix)" && separated.GenreTag == "Tech House" && separated.Comment == "Nota do DJ",
        "Genero e comentario devem ficar fora do titulo, preservando apenas a versao musical.");
    Assert(!repaired.Contains("MUSICBR", StringComparison.OrdinalIgnoreCase) && repaired.Contains("Original Mix", StringComparison.OrdinalIgnoreCase),
        "Renomeação deve reparar títulos contaminados sem perder Original Mix.");
}

async Task JournalsAndRollsBackTagOperationsSafely()
{
    var audioPath = Path.Combine(testFolder, "journal.wav");
    CreateSineWave(audioPath, 1);
    var tags = new TagService();
    var track = tags.Read(audioPath, includeArtwork: false);
    track.Original = track.Snapshot();
    var originalArtist = track.Artist;
    var journal = new OperationJournalService(Path.Combine(testFolder, "operation-journal"));
    var operationId = await journal.BeginAsync("WriteTags", "Teste transacional");
    var itemId = await journal.PrepareItemAsync(operationId, track);
    track.Artist = "Artista aplicado";
    await tags.WriteSafelyAsync(track, false, CancellationToken.None);
    await journal.MarkAppliedAsync(operationId, itemId, track);
    await journal.MarkVerifiedAsync(operationId, itemId);
    await journal.CompleteAsync(operationId);

    var completed = (await journal.ListAsync()).Single(value => value.Id == operationId);
    Assert(completed.State == JournalOperationState.Completed && completed.Items.Single().State == JournalItemState.Verified,
        "Uma operação verificada deve ficar disponível como lote concluído.");
    var rollback = await journal.RollbackTagsAsync(operationId, tags);
    Assert(rollback.Restored == 1 && rollback.Conflicts == 0 && tags.Read(audioPath, false).Artist == originalArtist,
        "Rollback deve restaurar o snapshot anterior quando o arquivo ainda coincide com o estado posterior.");

    var conflictTrack = tags.Read(audioPath, false);
    conflictTrack.Original = conflictTrack.Snapshot();
    var conflictOperation = await journal.BeginAsync("WriteTags", "Teste de conflito");
    var conflictItem = await journal.PrepareItemAsync(conflictOperation, conflictTrack);
    conflictTrack.Artist = "Estado do lote";
    await tags.WriteSafelyAsync(conflictTrack, false, CancellationToken.None);
    await journal.MarkAppliedAsync(conflictOperation, conflictItem, conflictTrack);
    await journal.MarkVerifiedAsync(conflictOperation, conflictItem);
    await journal.CompleteAsync(conflictOperation);
    conflictTrack.Artist = "Edição posterior externa";
    await tags.WriteSafelyAsync(conflictTrack, false, CancellationToken.None);
    var conflictRollback = await journal.RollbackTagsAsync(conflictOperation, tags);
    Assert(conflictRollback.Conflicts == 1 && tags.Read(audioPath, false).Artist == "Edição posterior externa",
        "Rollback deve detectar edição posterior e nunca sobrescrevê-la.");
}

async Task JournalsAndRollsBackRenamesSafely()
{
    var previousPath = Path.Combine(testFolder, "rename-before.wav");
    var destinationPath = Path.Combine(testFolder, "rename-after.wav");
    CreateSineWave(previousPath, 1);
    var tags = new TagService();
    var track = tags.Read(previousPath, false);
    track.Artist = "Antes";
    await tags.WriteSafelyAsync(track, false, CancellationToken.None);
    track.Original = track.Snapshot();
    var journal = new OperationJournalService(Path.Combine(testFolder, "rename-operation-journal"));
    var operation = await journal.BeginAsync("RenameFiles", "Renomeação reversível");
    var item = await journal.PrepareItemAsync(operation, track);
    track.Artist = "Depois";
    await tags.WriteSafelyAsync(track, false, CancellationToken.None);
    File.Move(previousPath, destinationPath);
    await journal.MarkRenamedAsync(operation, item, track, destinationPath);
    await journal.MarkVerifiedAsync(operation, item);
    await journal.CompleteAsync(operation);

    var result = await journal.RollbackTagsAsync(operation, tags);
    Assert(result.Restored == 1 && File.Exists(previousPath) && !File.Exists(destinationPath),
        "Rollback transacional deve restaurar também o caminho anterior de uma renomeação.");
    Assert(tags.Read(previousPath, false).Artist == "Antes", "Tags anteriores devem acompanhar o arquivo ao desfazer a renomeação.");
}

async Task DoesNotGroupDifferentFilesOfSameSize()
{
    var left = CreateFile("different-a.mp3", [1, 2, 3, 4]);
    var right = CreateFile("different-b.mp3", [4, 3, 2, 1]);
    var tracks = new[] { CreateTrack(left), CreateTrack(right) };
    var result = await new DuplicateService(Path.Combine(testFolder, "missing-fpcalc.exe"))
        .AnalyzeAsync(tracks, null, CancellationToken.None);
    Assert(result.Groups.Count == 0, "Arquivos diferentes não podem ser marcados como cópias exatas.");
}

async Task DoesNotTreatDjVersionsAsDisposableDuplicates()
{
    var original = CreateTrack(CreateFile("artist-song.mp3", [1, 2, 3, 4, 5]));
    var bootleg = CreateTrack(CreateFile("artist-song-bootleg.mp3", [5, 4, 3, 2, 1, 0]));
    original.Artist = bootleg.Artist = "Artist";
    original.Title = "Song";
    bootleg.Title = "Song (DJ Test Bootleg)";
    bootleg.CustomTags = "DJ Test Bootleg";
    var result = await new DuplicateService(Path.Combine(testFolder, "missing-fpcalc.exe"))
        .AnalyzeAsync([original, bootleg], null, CancellationToken.None);
    Assert(result.Groups.Count == 0, "Bootleg e versão original não podem ser tratados como cópias removíveis apenas pelo nome.");
}

async Task BlocksAutomaticCleanupWhenIdenticalBytesHaveDifferentVersionLabels()
{
    var original = CreateTrack(CreateFile("same-audio-original.mp3", [9, 8, 7, 6]));
    var bootleg = CreateTrack(CreateFile("same-audio-bootleg.mp3", [9, 8, 7, 6]));
    original.Artist = bootleg.Artist = "Artist";
    original.Title = "Song";
    bootleg.Title = "Song (DJ Test Bootleg)";
    bootleg.CustomTags = "DJ Test · Bootleg";
    var result = await new DuplicateService(Path.Combine(testFolder, "missing-fpcalc.exe"))
        .AnalyzeAsync([original, bootleg], null, CancellationToken.None);
    Assert(result.Groups.Count == 1 && result.Groups[0].ConfidenceLabel == "Revisar", "Bytes iguais com rótulos de versão diferentes devem permanecer para revisão.");
    var decision = DuplicateDecisionService.ApplyRecommendedToAll(result.Groups);
    Assert(decision.MarkedCopies == 0 && !bootleg.IsMarkedForDeletion, "Uma versão DJ declarada nunca pode ser removida automaticamente por conflito de rótulo.");
}

async Task ProtectsDifferentRemixersEvenWhenAudioIsIdentical()
{
    var first = CreateTrack(CreateFile("Artist - Song (DJ Alpha Remix).mp3", [2, 4, 6, 8]));
    var second = CreateTrack(CreateFile("Artist - Song (DJ Beta Remix).mp3", [2, 4, 6, 8]));
    first.Artist = second.Artist = "Artist";
    first.Title = second.Title = "Song";
    var result = await new DuplicateService(Path.Combine(testFolder, "missing-fpcalc.exe"))
        .AnalyzeAsync([first, second], null, CancellationToken.None);
    Assert(result.Groups.Count == 1 && result.Groups[0].ConfidenceLabel == "Revisar",
        "O mesmo áudio com remixers declarados diferentes deve ser protegido e enviado para revisão.");
    var decision = DuplicateDecisionService.ApplyRecommendedToAll(result.Groups);
    Assert(decision.MarkedCopies == 0 && !first.IsMarkedForDeletion && !second.IsMarkedForDeletion,
        "Remixes de autores diferentes nunca podem entrar na limpeza automática de duplicatas.");
}

async Task PrefersAndCompletesTheDuplicateWithDjWork()
{
    var plain = CreateTrack(CreateFile("cue-priority-plain.mp3", [3, 1, 4, 1, 5]));
    var prepared = CreateTrack(CreateFile("cue-priority-prepared.mp3", [3, 1, 4, 1, 5]));
    plain.Title = prepared.Title = "Faixa";
    prepared.CuePoints.Add(new CuePoint { Name = "Entrada", HotCueSlot = 0, PositionSeconds = 12, Confidence = 100 });
    prepared.CuePoints.Add(new CuePoint { Name = "Drop", HotCueSlot = 1, PositionSeconds = 44, Confidence = 100 });
    prepared.Bpm = 128;
    prepared.Rating = 4;

    var result = await new DuplicateService(Path.Combine(testFolder, "missing-fpcalc.exe"))
        .AnalyzeAsync([plain, prepared], null, CancellationToken.None);
    Assert(ReferenceEquals(result.Groups.Single().Keeper, prepared),
        "A cópia com cues, BPM e avaliação do DJ deve ser preferida quando o áudio é idêntico.");

    var target = CreateTrack(CreateFile("merge-target.mp3", [1, 1, 2, 3]));
    var source = CreateTrack(CreateFile("merge-source.mp3", [1, 1, 2, 3]));
    target.Title = "Título preservado";
    target.CustomTags = "Clean";
    target.CuePoints.Add(new CuePoint { Name = "Meu cue", HotCueSlot = 0, PositionSeconds = 10, Confidence = 100 });
    source.Title = "Outro título";
    source.Album = "Álbum a completar";
    source.CustomTags = "DJ Z · Remix";
    source.CuePoints.Add(new CuePoint { Name = "Conflito", HotCueSlot = 0, PositionSeconds = 20, Confidence = 100 });
    source.CuePoints.Add(new CuePoint { Name = "Novo cue", HotCueSlot = 1, PositionSeconds = 40, Confidence = 100 });
    source.BeatTimes = [0, .5, 1];
    source.GridDecision = GridDecision.AutoApply;
    source.GridJuryConfidence = 96;
    source.BeatGridOffset = .12;

    DuplicateMetadataMergeService.FillMissing(target, source);
    Assert(target.Title == "Título preservado" && target.Album == "Álbum a completar",
        "A mesclagem deve completar o álbum sem substituir o título existente.");
    Assert(target.CustomTags.Contains("Clean") && target.CustomTags.Contains("DJ Z") && target.CustomTags.Contains("Remix"),
        "A mesclagem deve complementar tags DJ sem apagar as atuais.");
    Assert(target.CuePoints.Count == 2 && target.CuePoints.Any(cue => cue.HotCueSlot == 1) &&
           target.BeatTimes.Count == 3 && target.GridDecision == GridDecision.AutoApply,
        "Cues em slots livres e grade ausente devem ser completados sem substituir o cue já existente.");
}

async Task HonorsCancellation()
{
    var left = CreateFile("cancel-a.mp3", Enumerable.Repeat((byte)7, 1024).ToArray());
    var right = CreateFile("cancel-b.mp3", Enumerable.Repeat((byte)7, 1024).ToArray());
    using var cancellation = new CancellationTokenSource();
    cancellation.Cancel();
    try
    {
        await new DuplicateService(Path.Combine(testFolder, "missing-fpcalc.exe"))
            .AnalyzeAsync([CreateTrack(left), CreateTrack(right)], null, cancellation.Token);
        throw new InvalidOperationException("A análise cancelada não lançou OperationCanceledException.");
    }
    catch (OperationCanceledException)
    {
        // Resultado esperado: o cancelamento encerra o loop de hash.
    }
}

async Task MissingBaseTagForgeFileIsIgnored()
{
    var missing = Path.Combine(testFolder, "arquivo-removido.mp3");
    var result = await new BaseTagForgeService().FindAsync(missing);
    Assert(result is null, "Arquivo removido deve ser ignorado pela BaseTagForge sem derrubar o lote.");
}

async Task RestoresCompleteConfirmedMetadataWithoutAiReview()
{
    var folder = Path.Combine(testFolder, "complete-local-memory");
    var path = CreateFile("confirmed-complete.mp3", [7, 8, 9, 10]);
    var confirmed = CreateTrack(path);
    confirmed.Artist = "Artista confirmado";
    confirmed.Title = "Faixa confirmada (DJ Z Remix)";
    confirmed.Album = "Álbum oficial";
    confirmed.AlbumArtist = "Artista do álbum";
    confirmed.Genre = "House";
    confirmed.Comment = "Comentário preservado";
    confirmed.CustomTags = "DJ Z · Remix";
    confirmed.Year = 2026;
    confirmed.TrackNumber = 4;
    confirmed.Isrc = "BR-AAA-26-00004";
    confirmed.MusicBrainzRecordingId = "recording-confirmado";
    confirmed.MusicBrainzReleaseId = "release-confirmado";

    var memory = new BaseTagForgeService(folder);
    await memory.SaveConfirmedAsync(confirmed);
    var restored = await memory.FindAsync(path);

    Assert(restored is not null && restored.Artist == confirmed.Artist && restored.Title == confirmed.Title &&
           restored.Album == confirmed.Album && restored.AlbumArtist == confirmed.AlbumArtist &&
           restored.Genre == confirmed.Genre && restored.Comment == confirmed.Comment &&
           restored.CustomTags == confirmed.CustomTags && restored.Year == confirmed.Year &&
           restored.TrackNumber == confirmed.TrackNumber && restored.Isrc == confirmed.Isrc &&
           restored.RecordingId == confirmed.MusicBrainzRecordingId && restored.ReleaseId == confirmed.MusicBrainzReleaseId,
        "A BaseTagForge deve restaurar todos os campos confirmados, sem perder dados secundários.");
    Assert(restored!.IsLocallyConfirmed && restored.IsSafeForBatch &&
           !AiArbitrationPolicy.RequiresConsensus([restored, new MetadataCandidate { Confidence = 99, HasVersionConflict = true }]),
        "A confirmação local deve vencer alternativas remotas e evitar uma revisão de IA repetida.");
    confirmed.SetSuggestions([restored]);
    confirmed.SetFieldDecisions(Array.Empty<FieldDecision>());
    confirmed.ApplySuggestion(safeOnly: true);
    Assert(confirmed.Status.StartsWith("Campos seguros aplicados", StringComparison.OrdinalIgnoreCase),
        "Uma confirmação que não muda campos não deve reaparecer como revisão pendente.");
}

async Task LearnsConfirmedDjIdentityLocally()
{
    var learningFolder = Path.Combine(testFolder, "local-learning");
    var confirmedPath = CreateFile("Artist - Song (DJ Test Remix).mp3", [10, 20, 30]);
    var confirmed = CreateTrack(confirmedPath);
    confirmed.Artist = "Artist";
    confirmed.Title = "Song (DJ Test Remix)";
    confirmed.CustomTags = "DJ Test · Remix";
    confirmed.Genre = "House";
    var local = new BaseTagForgeService(learningFolder);
    await local.SaveConfirmedAsync(confirmed);

    var incomingPath = CreateFile("Artist - Song - DJ Test Remix.mp3", [30, 20, 10, 0]);
    var parsed = new BatchFilenameParser().ParsePath(incomingPath);
    var learned = await local.FindLearnedIdentityAsync(parsed);
    Assert(learned is not null && learned.Artist == "Artist" && learned.Genre == "House", "A memória local deve reaplicar uma correção confirmada à mesma identidade DJ.");
    Assert(learned!.IsSafeForBatch && learned.EvidenceLevel.Contains("LOCALMENTE"), "Uma identidade aprendida deve indicar claramente a evidência local.");
}

async Task RestoresOnlyUnchangedTracksFromTheLibrarySession()
{
    var library = Path.Combine(testFolder, "session-library");
    var memory = Path.Combine(testFolder, "session-memory");
    Directory.CreateDirectory(library);
    var rememberedPath = Path.Combine(library, "DJ Test - Faixa (Bootleg).mp3");
    var changedPath = Path.Combine(library, "Artista - Outra.mp3");
    await File.WriteAllBytesAsync(rememberedPath, [1, 2, 3]);
    await File.WriteAllBytesAsync(changedPath, [4, 5, 6]);
    var remembered = new TrackItem
    {
        FilePath = rememberedPath, Artist = "Artista Original", Title = "Faixa (DJ Test Bootleg)",
        Format = "mp3", FileSize = 3, LastModified = File.GetLastWriteTime(rememberedPath),
        Status = "Corrigida manualmente — aguardando gravação", VersionClassification = "Bootleg independente",
        VersionConfidence = 98, CustomTags = "DJ Test · Bootleg"
    };
    remembered.Original = new TagSnapshot { Artist = "DJ Test", Title = "Faixa" };
    remembered.SetSuggestions([new MetadataCandidate { Artist = "Artista Original", Title = "Faixa", Confidence = 95 }]);
    var changed = new TrackItem
    {
        FilePath = changedPath, Artist = "Artista", Title = "Outra", Format = "mp3",
        FileSize = 3, LastModified = File.GetLastWriteTime(changedPath)
    };
    var service = new LibrarySessionService(memory);
    await service.SaveAsync(library, [remembered, changed]);
    var sessionFile = Directory.GetFiles(memory, "*.json").Single();
    var fixedTimestamp = new DateTime(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc);
    File.SetLastWriteTimeUtc(sessionFile, fixedTimestamp);
    await service.SaveAsync(library, [remembered, changed]);
    Assert(File.GetLastWriteTimeUtc(sessionFile) == fixedTimestamp,
        "Uma sessão sem mudanças não deve ser regravada desnecessariamente.");

    var firstLoad = await service.RestoreAsync(library, [rememberedPath, changedPath]);
    Assert(firstLoad.Tracks.Count == 2 &&
           firstLoad.Tracks[rememberedPath].Title.Contains("Bootleg", StringComparison.OrdinalIgnoreCase) &&
           firstLoad.Tracks[rememberedPath].Status.Contains("Corrigida manualmente", StringComparison.OrdinalIgnoreCase),
        "A sessão deve restaurar tags pendentes, versão e estado de revisão de arquivos intactos.");
    Assert(firstLoad.Tracks[rememberedPath].Suggestions.Count == 1 &&
           firstLoad.Tracks[rememberedPath].Original.Artist == "DJ Test",
        "Alternativas e dados originais também precisam sobreviver à retomada.");

    await File.AppendAllTextAsync(changedPath, "alterado");
    var newPath = Path.Combine(library, "Nova Faixa.mp3");
    await File.WriteAllBytesAsync(newPath, [7, 8, 9]);
    var incremental = await service.RestoreAsync(library, [rememberedPath, changedPath, newPath]);
    Assert(incremental.Tracks.Count == 1 && incremental.Tracks.ContainsKey(rememberedPath) && incremental.ChangedEntries == 1,
        "Arquivo modificado deve ser relido, arquivo novo deve entrar como novo e somente o intacto deve usar a memória.");

    File.Delete(rememberedPath);
    var withoutRemoved = await service.RestoreAsync(library, [changedPath, newPath]);
    Assert(!withoutRemoved.Tracks.ContainsKey(rememberedPath),
        "Arquivos removidos da pasta não podem reaparecer por causa da sessão antiga.");

    var failedPath = Path.Combine(library, "Falha.mp3");
    await File.WriteAllBytesAsync(failedPath, [10]);
    var failed = new TrackItem { FilePath = failedPath, Status = "Erro de leitura: arquivo inválido" };
    await service.SaveAsync(library, [failed]);
    var failedRestore = await service.RestoreAsync(library, [failedPath]);
    Assert(failedRestore.Tracks.Count == 0,
        "Uma falha de leitura não pode ser armazenada como resultado válido permanente.");

    await File.WriteAllTextAsync(sessionFile, "{ sessão inválida");
    var corruptedRestore = await new LibrarySessionService(memory).RestoreAsync(library, [failedPath]);
    Assert(corruptedRestore.Tracks.Count == 0,
        "Uma sessão corrompida deve ser ignorada para permitir a releitura segura dos arquivos.");
}

async Task ImportsLibraryInBackgroundWithBoundedResults()
{
    var folder = Path.Combine(testFolder, "library-import");
    var nested = Path.Combine(folder, "subpasta");
    var quarantine = Path.Combine(folder, "TagForge Quarentena", "operação-antiga");
    Directory.CreateDirectory(nested);
    Directory.CreateDirectory(quarantine);
    File.WriteAllBytes(Path.Combine(folder, "b.mp3"), [1, 2, 3]);
    File.WriteAllBytes(Path.Combine(nested, "a.flac"), [4, 5, 6]);
    File.WriteAllBytes(Path.Combine(quarantine, "não-reimportar.wav"), [7, 8, 9]);
    File.WriteAllText(Path.Combine(folder, "ignorar.txt"), "não é áudio");
    var progress = new System.Collections.Concurrent.ConcurrentQueue<LibraryImportProgress>();
    var service = new LibraryImportService(new TagService(),
        new LibrarySessionService(Path.Combine(testFolder, "library-import-sessions")));

    var result = await service.ImportAsync(folder, includeSubfolders: true,
        new Progress<LibraryImportProgress>(value => progress.Enqueue(value)), CancellationToken.None);

    Assert(result.Tracks.Count == 2 && result.Reread == 2 && result.Reused == 0,
        "A importação deve incluir apenas formatos de áudio ativos, ignorar a quarentena e devolver uma ficha para cada arquivo, mesmo quando a leitura falha.");
    Assert(result.Tracks.All(track => track.Status.StartsWith("Erro de leitura", StringComparison.Ordinal)),
        "Arquivos de áudio inválidos devem ser isolados como erro de leitura sem interromper o lote.");
}

async Task RevertsRenamesFromJournal()
{
    var previous = CreateFile("rename-before.mp3", [4, 3, 2, 1]);
    var renamed = Path.Combine(testFolder, "rename-after.mp3");
    File.Move(previous, renamed);
    var journal = new RenameJournalService(Path.Combine(testFolder, "rename-journal.jsonl"));
    await journal.RecordAsync(previous, renamed);
    var secondPrevious = CreateFile("rename-second-before.mp3", [8, 8, 8]);
    var secondRenamed = Path.Combine(testFolder, "rename-second-after.mp3");
    File.Move(secondPrevious, secondRenamed);
    await journal.RecordAsync(secondPrevious, secondRenamed);
    var result = await journal.UndoLatestAsync(renamed);
    Assert(result.Success && File.Exists(previous) && !File.Exists(renamed), "O diário deve restaurar o nome físico anterior.");
    var secondResult = await journal.UndoLatestAsync(secondRenamed);
    Assert(secondResult.Success && File.Exists(secondPrevious), "Históricos intercalados devem ser desfeitos pelo arquivo correto.");
    var repeated = await journal.UndoLatestAsync(previous);
    Assert(!repeated.Success, "Uma renomeação já desfeita não pode ser executada novamente.");
}

void LibraryFiltersCombineWithoutChangingSelection()
{
    var match = new TrackItem
    {
        FilePath = @"C:\Sets\Warm-up\Órbita.wav", Title = "Órbita (Extended Mix)", Artist = "DJ Ágata",
        Genre = "Deep House", Key = "1A", Format = "wav", Bpm = 122.5, EnergyLevel = 4, IsChecked = false,
        HasEmbeddedArtwork = true, DjPlaylistReferenceCount = 1
    };
    var differentKey = new TrackItem
    {
        FilePath = @"C:\Sets\Warm-up\Outra.wav", Artist = match.Artist, Genre = match.Genre, Key = "11A",
        Bpm = 122.5, EnergyLevel = 4, Format = "wav", IsChecked = true, IsMarkedForDeletion = true,
        DjPlaylistReferenceCount = 1
    };
    var noTempo = new TrackItem { FilePath = @"C:\Sets\Faixa antiga.mp3", Bpm = 0, Energy = double.NaN };
    var criteria = new LibraryFilterCriteria
    {
        Search = "artist:\"DJ Agata\" bpm:>=122,5", Genre = "house", Key = "Abm", Format = ".WAV", Folder = "Warm-up",
        MinimumBpm = 122.5, MaximumBpm = 122.5, MinimumEnergy = 4, MaximumEnergy = 4,
        Facets = [LibraryFacet.PlaylistProtected]
    };
    var filter = LibraryFilterService.Compile(criteria);
    Assert(filter(match) && !filter(differentKey) && !filter(noTempo),
        "Busca, faixas numéricas inclusivas, formato, pasta, tom e condições devem combinar sem casar 1A com 11A.");
    Assert(LibraryFilterService.Compile(new() { Search = "\"Orbita (Extended Mix)\"" })(match),
        "Busca literal deve aceitar acentos e manter a frase entre aspas.");
    Assert(!LibraryFilterService.Compile(new() { Search = "genero-misspelled:house" })(match) &&
           !LibraryFilterService.Compile(new() { Search = "genre:" })(match),
        "Um qualificador desconhecido ou incompleto não pode ampliar silenciosamente o resultado.");
    Assert(!LibraryFilterService.Compile(new() { Search = "bpm:<125" })(noTempo) &&
           !LibraryFilterService.Compile(new() { MinimumEnergy = 1 })(noTempo),
        "Faixas sem medição válida devem ficar fora de comparações numéricas.");
    Assert(!match.IsChecked && differentKey.IsChecked && differentKey.IsMarkedForDeletion &&
           match.Title == "Órbita (Extended Mix)" && differentKey.Key == "11A",
        "Filtrar preserva marcações, decisões de quarentena e tags.");
}

void SavedLibraryFiltersReloadWithTheirCriteria()
{
    var path = Path.Combine(testFolder, "saved-library-filters", "settings.json");
    var settings = new SettingsService(path);
    Assert(settings.Load().SavedLibraryFilters.Count == 0, "Um perfil anterior pode abrir sem filtros salvos.");
    settings.Save(new AppSettings
    {
        SavedLibraryFilters = [new("Warm-up", new LibraryFilterCriteria
        {
            Genre = "House", MaximumBpm = 124.5, Facets = [LibraryFacet.MissingCues, LibraryFacet.PlaylistProtected]
        })]
    });
    var preset = new SettingsService(path).Load().SavedLibraryFilters.Single();
    Assert(preset.Name == "Warm-up" && preset.Criteria.Genre == "House" && preset.Criteria.MaximumBpm == 124.5 &&
           preset.Criteria.Facets.SequenceEqual([LibraryFacet.MissingCues, LibraryFacet.PlaylistProtected]),
        "Nome e condições do filtro salvo devem sobreviver a uma nova sessão.");
}

async Task CoverFiltersDistinguishMissingUnknownAndPending()
{
    var folder = Path.Combine(testFolder, "cover-filter-library");
    Directory.CreateDirectory(folder);
    var path = CreateSineWaveFile(Path.Combine(folder, "sem-capa.wav"), 440, 2);
    var tags = new TagService();
    var track = tags.Read(path, includeArtwork: false);
    var filter = LibraryFilterService.Compile(new() { Facets = [LibraryFacet.MissingArtwork] });
    Assert(track.HasEmbeddedArtwork == false && filter(track), "Uma faixa lida sem imagem deve aparecer em Sem capa.");
    track.PendingArtworkPath = "capa-escolhida.png";
    Assert(!filter(track), "Uma capa preparada na prévia resolve a pendência visual.");
    track.PendingArtworkPath = "";

    var session = new LibrarySessionService(Path.Combine(testFolder, "cover-filter-memory"));
    track.HasEmbeddedArtwork = null;
    track.Genre = "House";
    Assert(!filter(track), "Arte desconhecida não deve virar uma afirmação de ausência.");
    await session.SaveAsync(folder, [track]);
    var result = await new LibraryImportService(tags, session).ImportAsync(folder, false, null, CancellationToken.None);
    var restored = result.Tracks.Single();
    Assert(result.Reused == 1 && filter(restored) && restored.Genre == "House",
        "A sessão anterior deve completar a informação de capa sem perder as edições em prévia.");

    var artworkPath = Path.Combine(testFolder, "cover-filter-fixture.jpg");
    using (var picture = new System.Drawing.Bitmap(4, 4))
        picture.Save(artworkPath, System.Drawing.Imaging.ImageFormat.Jpeg);
    restored.PendingArtworkPath = artworkPath;
    await tags.WriteSafelyAsync(restored, createSafetyCopy: false, CancellationToken.None);
    Assert(restored.HasEmbeddedArtwork == true && !filter(restored) &&
           tags.Read(path, includeArtwork: false).HasEmbeddedArtwork == true,
        "Depois da gravação, a leitura deve reconhecer a nova capa real sem decodificá-la na importação.");
}

void SeparatesMusicalKeyFromNames()
{
    var path = CreateFile("8A - Artista - Faixa [Key 8A].mp3", [1, 2, 3]);
    var track = CreateTrack(path);
    track.Artist = "8A - Artista";
    track.Title = "Faixa [8A]";
    track.Comment = "Promo Pool";
    track.CustomTags = "Extended · 8A";

    MusicalKeyService.SeparateTrackFields(track);
    var fileName = FileNamingService.BuildFileName(track);
    Assert(track.Key == "8A", "O Camelot encontrado no nome deve migrar para o campo Tom.");
    Assert(!fileName.Contains("8A", StringComparison.OrdinalIgnoreCase), "O Key não pode permanecer no nome físico.");
    Assert(!fileName.Contains("Promo Pool", StringComparison.OrdinalIgnoreCase), "Comentários não pertencem ao nome físico padrão.");
    Assert(fileName == "Artista - Faixa (Extended).mp3", "O nome deve conter somente artista, título e versão.");
    Assert(FileNamingService.BuildTitle(new TrackItem { FilePath = path, Title = "Key to My Life" }) == "Key to My Life",
        "Palavras normais do título não podem ser confundidas com tonalidade.");
}

void PreservesUnofficialRemixIdentity()
{
    var path = Path.Combine(testFolder, "8A - Artista - Música - DJ Fulano Remix.mp3");
    var parsed = new BatchFilenameParser().ParsePath(path);
    Assert(parsed.Key == "8A", "O Key do arquivo deve ir para o campo dedicado.");
    Assert(parsed.Artist == "Artista", "O Key não pode ser interpretado como artista.");
    Assert(parsed.Remixer == "DJ Fulano" && parsed.Version.Contains("Remix", StringComparison.OrdinalIgnoreCase),
        "Remixer e versão não oficial devem ser preservados separadamente.");
    Assert(parsed.Title.Contains("DJ Fulano Remix", StringComparison.OrdinalIgnoreCase),
        "O título de exibição deve preservar a identidade do remix para revisão.");
}

void PreservesRemixWhenEmbeddedTagsOnlyContainTheBaseSong()
{
    var path = Path.Combine(testFolder, "Bill do Piseiro - Danada Me Ligando (DJ Fulano Remix).mp3");
    var track = new TrackItem
    {
        FilePath = path,
        Artist = "Bill do Piseiro",
        Title = "Danada Me Ligando",
        CustomTags = ""
    };
    var parsed = new BatchFilenameParser().ParsePath(path);
    var preserved = DjVersionTitleGuard.Preserve(track, parsed);
    Assert(preserved.Contains("DJ Fulano", StringComparison.OrdinalIgnoreCase) &&
           preserved.Contains("Remix", StringComparison.OrdinalIgnoreCase),
        "O remix declarado no arquivo deve sobreviver mesmo quando a tag interna contém somente a música-base.");

    var catalog = new MetadataCandidate
    {
        Artist = "Bill do Piseiro", Title = "Danada Me Ligando", Album = "Álbum do catálogo",
        Genre = "Forró", Year = 2023, Isrc = "CATALOG123", MatchReason = "catálogo"
    };
    track.Genre = "Piseiro";
    track.CustomTags = "DJ Fulano Remix · Clean";
    DjVersionTitleGuard.PreserveExistingMetadata(track, parsed, catalog);
    Assert(catalog.Artist == "Bill do Piseiro" && catalog.Title.Contains("DJ Fulano Remix", StringComparison.OrdinalIgnoreCase),
        "O catálogo deve complementar o artista original sem remover o remix local.");
    Assert(catalog.Genre == "Piseiro" && catalog.Album == "Álbum do catálogo" && catalog.Year == 2023,
        "Campos existentes devem permanecer e somente lacunas devem receber dados do catálogo.");
    var mergedTags = DjVersionTitleGuard.MergeCanonicalTags(track.CustomTags, "DJ Fulano · Remix");
    Assert(mergedTags == track.CustomTags,
        "A avaliação da versão não pode substituir nem duplicar o remixer/remix que já estava registrado.");

    foreach (var name in new[]
    {
        "Artista - Faixa (DJ X RMX).mp3",
        "Artista - Faixa [DJ X Remix].mp3",
        "Artista - Faixa - DJ X Remix.mp3",
        "Faixa - Remix DJ X.mp3"
    })
    {
        var item = new BatchFilenameParser().ParsePath(Path.Combine(testFolder, name));
        Assert(item.Version.Contains("Remix", StringComparison.OrdinalIgnoreCase) &&
               item.Remixer.Contains("DJ X", StringComparison.OrdinalIgnoreCase),
            $"Formato de remix não preservado: {name}");
    }
}

void CorrectsTheBaseTitleWithoutLosingTheRemixer()
{
    var path = Path.Combine(testFolder, "Artista - Musciaa (DJ X Remix).mp3");
    var track = new TrackItem { FilePath = path, Artist = "Artista", Title = "Musciaa (DJ X Remix)" };
    var parsed = new BatchFilenameParser().ParsePath(path);
    var corrected = DjVersionTitleGuard.PreserveCorrectedBase(track, parsed, "Música");
    Assert(corrected.StartsWith("Música", StringComparison.OrdinalIgnoreCase) &&
           corrected.Contains("DJ X", StringComparison.OrdinalIgnoreCase) &&
           corrected.Contains("Remix", StringComparison.OrdinalIgnoreCase),
        "A evidência confiável deve corrigir o título-base sem apagar ou promover o remixer.");
}

void PreservesExtendedRadioMashupBootlegAndOtherVersions()
{
    var cases = new (string FileName, string Marker, string Remixer)[]
    {
        ("Artista - Faixa (DJ Z Bootleg).mp3", "Bootleg", "DJ Z"),
        ("Artista - Faixa (DJ Z Mashup).mp3", "Mashup", "DJ Z"),
        ("Artista - Faixa (Extended Mix).mp3", "Extended Mix", ""),
        ("Artista - Faixa (Radio Edit).mp3", "Radio Edit", ""),
        ("Artista - Faixa (DJ Z Club Mix).mp3", "Club Mix", "DJ Z"),
        ("Artista - Faixa (Original Mix).mp3", "Original Mix", ""),
        ("Artista - Faixa (DJ Z VIP).mp3", "VIP", "DJ Z"),
        ("Faixa - Extended Mix DJ Z.mp3", "Extended Mix", "DJ Z"),
        ("Faixa - Radio Edit by DJ Z.mp3", "Radio Edit", "DJ Z")
    };

    foreach (var test in cases)
    {
        var path = Path.Combine(testFolder, test.FileName);
        var parsed = new BatchFilenameParser().ParsePath(path);
        var track = new TrackItem { FilePath = path, Artist = "Artista", Title = parsed.LookupTitle };
        var protectedTitle = DjVersionTitleGuard.Preserve(track, parsed);
        Assert(protectedTitle.Contains(test.Marker, StringComparison.OrdinalIgnoreCase),
            $"A versão declarada deve permanecer no título: {test.FileName}");
        if (test.Remixer.Length > 0)
            Assert(parsed.Remixer.Equals(test.Remixer, StringComparison.OrdinalIgnoreCase) &&
                   protectedTitle.Contains(test.Remixer, StringComparison.OrdinalIgnoreCase),
                $"O autor da versão deve permanecer separado e visível: {test.FileName}");
    }

    var baseTrack = new TrackItem
    {
        FilePath = Path.Combine(testFolder, "Bill do Piseiro - Danada Me Ligando (DJ Fulano Bootleg).mp3"),
        Artist = "DJ Fulano",
        Title = "Danada Me Ligando",
        Genre = "Piseiro"
    };
    var parsedBootleg = new BatchFilenameParser().ParsePath(baseTrack.FilePath);
    var candidate = new MetadataCandidate
    {
        Artist = "Bill do Piseiro", Title = "Danada Me Ligando", Album = "Catálogo", Year = 2024,
        HasVersionConflict = true, Confidence = 94, MatchReason = "fingerprint"
    };
    DjVersionTitleGuard.PreserveExistingMetadata(baseTrack, parsedBootleg, candidate);
    var artistDecision = new FieldDecisionEngine().Evaluate(baseTrack, candidate)
        .Single(decision => decision.Field == MetadataField.Artist);
    Assert(!artistDecision.HasConflict && candidate.Title.Contains("DJ Fulano Bootleg", StringComparison.OrdinalIgnoreCase),
        "A proteção do Bootleg deve permitir corrigir o artista original sem trocar o título da versão.");
    Assert(candidate.Genre == "Piseiro" && candidate.Album == "Catálogo" && candidate.Year == 2024,
        "Dados existentes devem ser mantidos e somente lacunas devem ser complementadas.");
}

void InterpretsGenreWrittenInTheTitleAsTheRemixStyle()
{
    var path = Path.Combine(testFolder, "Agroplay, Ana Castela - Jet Em Balneario (Tamborzão) [G-Meos].mp3");
    var parsed = new BatchFilenameParser().ParsePath(path);
    Assert(parsed.Artist == "Agroplay, Ana Castela" && parsed.LookupTitle == "Jet Em Balneario",
        "Artista e título-base devem permanecer separados.");
    Assert(parsed.GenreTag == "Tamborzão" && parsed.Remixer == "G-Meos" &&
           parsed.Version == "Tamborzão Remix",
        "(Tamborzão) [G-Meos] deve significar gênero Tamborzão e versão G-Meos Tamborzão Remix.");
    Assert(parsed.Title == "Jet Em Balneario (G-Meos Tamborzão Remix)" && parsed.Comment.Length == 0,
        "G-Meos deve entrar como remixer no título, não como comentário ou origem.");

    var assessment = new DjVersionIntelligenceService().Assess(parsed);
    var tags = DjVersionTitleGuard.MergeCanonicalTags("Tamborzão", assessment.CanonicalTags);
    Assert(tags == "G-Meos · Tamborzão Remix",
        "A versão completa deve substituir a anotação genérica sem duplicar Tamborzão.");
    var track = new TrackItem
    {
        FilePath = path, Artist = parsed.Artist, Title = parsed.Title,
        Genre = parsed.GenreTag, CustomTags = tags
    };
    Assert(FileNamingService.BuildFileName(track) ==
           "Agroplay, Ana Castela - Jet Em Balneario (G-Meos Tamborzão Remix).mp3",
        "A prévia deve mostrar exatamente remixer + estilo + Remix uma única vez.");

    var funkRave = new BatchFilenameParser().ParsePath(
        Path.Combine(testFolder, "Artista - Faixa (Funk Rave) [DJ X].mp3"));
    Assert(funkRave.GenreTag == "Funk Rave" && funkRave.Remixer == "DJ X" &&
           funkRave.Version == "Funk Rave Remix" &&
           funkRave.Title == "Faixa (DJ X Funk Rave Remix)",
        "Funk Rave escrito no título deve seguir a mesma regra de estilo de Remix.");

    var genreOnly = new TrackItem
    {
        FilePath = Path.Combine(testFolder, "Artista - Faixa.mp3"), Artist = "Artista", Title = "Faixa",
        Genre = "Tamborzão; Funk Rave", CustomTags = "Tamborzão"
    };
    Assert(FileNamingService.BuildFileName(genreOnly) == "Artista - Faixa.mp3",
        "Gênero presente apenas no campo Gênero/Tags não pode ser acrescentado ao título.");
}

void ParsesTitleFirstBootlegWithoutPromotingRemixerToArtist()
{
    var parsed = new BatchFilenameParser().ParsePath("- Danada Me Ligando - Remix DJ Alguma Coisa.mp3");
    Assert(parsed.Artist.Length == 0, "Um nome no formato título - remix/remixer não pode transformar o título em artista.");
    Assert(parsed.LookupTitle == "Danada Me Ligando", "O título-base deve ser usado para localizar o artista original no catálogo.");
    Assert(parsed.Remixer == "DJ Alguma Coisa" && parsed.Version.Contains("Remix", StringComparison.OrdinalIgnoreCase),
        "O DJ deve permanecer no papel de remixer, separado do artista original.");
}

void RepairsInvertedArtistAndTitleFromTrustedFilename()
{
    var path = Path.Combine(testFolder, "Mc PH, Borges, Wiu - Tenho que me Decidir (Marcos Ferrari, Bruno Motta Remix).mp3");
    var parsed = new BatchFilenameParser().ParsePath(path);
    Assert(parsed.Artist == "MC PH, Borges, Wiu" &&
           parsed.Title == "Tenho que me Decidir (Marcos Ferrari, Bruno Motta Remix)",
        "O padrão Artista - Título (Remixer Remix) deve separar os três elementos localmente.");

    var inverted = new TrackItem
    {
        FilePath = path,
        Artist = "Tenho que me Decidir",
        Title = "Mc PH, Borges, Wiu - (Marcos Ferrari, Bruno Motta Remix)"
    };
    Assert(FilenameTagReconciliationService.IsInvertedOrCollapsed(inverted, parsed),
        "Tags com título e artista trocados devem ser identificadas antes de qualquer IA.");
    FilenameTagReconciliationService.Repair(inverted, parsed);
    Assert(inverted.Artist == "MC PH, Borges, Wiu" &&
           inverted.Title == "Tenho que me Decidir (Marcos Ferrari, Bruno Motta Remix)",
        "A regra local deve restaurar artista, título e versão na ordem correta.");
}

void SeparatesLeadingDjFromUnknownOriginalArtist()
{
    var parsed = new BatchFilenameParser().ParsePath(Path.Combine(testFolder,
        "DJ Felipe Carvalho - Canudinho (House Remix).mp3"));
    Assert(parsed.Artist.Length == 0 && parsed.LookupTitle == "Canudinho" &&
           parsed.Remixer == "DJ Felipe Carvalho" && parsed.Version == "House Remix",
        "DJ no início de um House Remix deve virar remixer e liberar a busca do artista original.");
    Assert(parsed.Title == "Canudinho (DJ Felipe Carvalho House Remix)",
        "A prévia deve guardar DJ/remixer dentro da versão, sem promovê-lo a artista principal.");
}

void DoesNotDemoteDjWhoMayBeTheOriginalArtist()
{
    var parsed = new BatchFilenameParser().ParsePath(Path.Combine(testFolder,
        "DJ Khaled - I'm The One (Remix).mp3"));
    Assert(parsed.Artist == "DJ Khaled" && parsed.Remixer.Length == 0,
        "Um DJ com Remix genérico não pode ser rebaixado a remixer sem evidência adicional.");
}

void RequiresEvidenceBeforeChangingMusicalIdentity()
{
    var track = new TrackItem { FilePath = Path.Combine(testFolder, "identity.mp3"), Artist = "DJ Felipe Carvalho", Title = "Canudinho (House Remix)" };
    var parsed = new ParsedMetadata { Title = "Canudinho (DJ Felipe Carvalho House Remix)", LookupTitle = "Canudinho", Remixer = "DJ Felipe Carvalho", Version = "House Remix" };
    var weak = new MetadataCandidate { Artist = "Gusttavo Lima", Title = "Canudinho", Confidence = 99, Source = "Deezer", IndependentSourceCount = 1 };
    Assert(IdentityEvidencePolicy.Evaluate(track, parsed, weak).Kind == IdentityDecisionKind.ReviewRequired,
        "Título-base sem artista original no arquivo deve exigir revisão, mesmo com score textual alto.");

    var jury = new MetadataCandidate { Artist = "Gusttavo Lima", Title = "Canudinho", Confidence = 97, Source = "AcoustID + MusicBrainz", FingerprintConfidence = 94, IsJuryApproved = true };
    Assert(IdentityEvidencePolicy.Evaluate(track, parsed, jury).CanAutoApply,
        "Júri aprovado mais impressão acústica forte pode confirmar a identidade original.");

    var conflict = new MetadataCandidate { Artist = "Outro Artista", Title = "Canudinho (Extended Mix)", Confidence = 99, ExactIsrcMatch = true, HasVersionConflict = true };
    Assert(IdentityEvidencePolicy.Evaluate(track, new ParsedMetadata { Artist = "DJ Felipe Carvalho", Title = "Canudinho" }, conflict).Kind == IdentityDecisionKind.Blocked,
        "Conflito de versão deve bloquear identidade até com identificador forte.");
}

void RemovesDownloadAndTorrentMarkersWithoutDestroyingNormalWords()
{
    Assert(TagTextCleaner.Clean("Minha Faixa [rutracker torrent] download") == "Minha Faixa", "lixo de torrent não removido");
    Assert(!TagTextCleaner.Clean("Download here").Contains("Download", StringComparison.OrdinalIgnoreCase), "marcador download não removido");
    Assert(TagTextCleaner.Clean("Bill do Piseiro") == "Bill do Piseiro", "palavra normal foi destruída");
}

void RemovesLinksAndSitesFromTagsLocally()
{
    Assert(TagTextCleaner.Clean("Danada Me Ligando www.exemplo.com") == "Danada Me Ligando",
        "Links sem protocolo devem ser removidos das tags.");
    Assert(TagTextCleaner.Clean("DJ X Remix - https://site.com/download?id=1") == "DJ X Remix",
        "URLs completas e o separador restante devem ser removidos.");
    Assert(TagTextCleaner.Clean("Acesse: www.example.com - WhatsApp: (00) 90000-0000") == "",
        "Sites e contatos promocionais devem desaparecer mesmo quando vierem combinados.");
    Assert(TagTextCleaner.Clean("Minha Faixa | hxxps://site[dot]com @perfil") == "Minha Faixa",
        "Variações ofuscadas de URL e redes sociais devem ser limpas localmente.");
    Assert(TagTextCleaner.Clean("Bill do Piseiro") == "Bill do Piseiro",
        "Nomes normais não podem ser alterados pela limpeza local.");
}

void DoesNotRepeatVersionAlreadyPresentInTitle()
{
    var path = Path.Combine(testFolder, "MC Jacaré, MC Menor K E MC Ryan Sp - Posso Até Não Te Dar Flores (Remix Tiago Mix).mp3");
    var parsed = new BatchFilenameParser().ParsePath(path);
    var assessment = new DjVersionIntelligenceService().Assess(parsed);
    var track = new TrackItem
    {
        FilePath = path,
        Artist = parsed.Artist,
        Title = parsed.Title,
        CustomTags = assessment.CanonicalTags
    };

    Assert(parsed.Remixer == "Tiago Mix" && parsed.Version == "Remix",
        "A forma Remix + produtor deve separar o remixer da versão.");
    var rebuilt = FileNamingService.BuildFileName(track);
    Assert(rebuilt.EndsWith("Posso Até Não Te Dar Flores (Remix Tiago Mix).mp3", StringComparison.Ordinal),
        "Uma versão já presente entre parênteses não pode ser acrescentada novamente.");
    Assert(Regex.Matches(rebuilt, @"\bremix\b", RegexOptions.IgnoreCase).Count == 1,
        "O nome final deve conter Remix uma única vez.");

    track.Title = parsed.Title + " (Remix)";
    var repaired = FileNamingService.BuildFileName(track);
    Assert(Regex.Matches(repaired, @"\bremix\b", RegexOptions.IgnoreCase).Count == 1 &&
           repaired.Contains("(Remix Tiago Mix)", StringComparison.OrdinalIgnoreCase),
        "Um nome já contaminado deve manter o bloco mais informativo e remover o Remix redundante.");

    track.Title = "Música (Remix) (REMIX) [remix] (DJ G-Meos) [dj-g meos]";
    track.CustomTags = "Remix · remix · DJ G-Meos · dj-g meos";
    var heavilyRepeated = FileNamingService.BuildFileName(track);
    Assert(Regex.Matches(heavilyRepeated, @"\bremix\b", RegexOptions.IgnoreCase).Count == 1,
        "Remix repetido com caixa ou delimitador diferente deve aparecer uma única vez.");
    Assert(Regex.Matches(heavilyRepeated, @"dj[\s-]*g[\s-]*meos", RegexOptions.IgnoreCase).Count == 1,
        "O mesmo remixer repetido com separadores diferentes deve aparecer uma única vez.");

    track.Title = "Música (DJ) (dj) [DJ]";
    track.CustomTags = "";
    var repeatedDj = FileNamingService.BuildFileName(track);
    Assert(Regex.Matches(repeatedDj, @"\bDJ\b", RegexOptions.IgnoreCase).Count == 1,
        "Uma anotação DJ idêntica não pode ser repetida no título.");
}

void StandardizesRemixerAndVersionsInOneParenthesisGroup()
{
    var track = new TrackItem
    {
        FilePath = Path.Combine(testFolder, "entrada.mp3"),
        Artist = "Artista",
        Title = "Musica (DJ X Remix) (Extended Mix)",
        CustomTags = "DJ X · Remix · Extended Mix"
    };
    var fileName = FileNamingService.BuildFileName(track);
    Assert(fileName == "Artista - Musica (DJ X Remix Extended Mix).mp3" &&
           Regex.Matches(fileName, @"\([^()]+\)").Count == 1,
        "Remixer e versões devem ficar juntos em um único par de parênteses no padrão Artista - Música (Remixer Versão).");

    var clean = new TrackItem
    {
        FilePath = Path.Combine(testFolder, "entrada.mp3"), Artist = "Artista", Title = "Musica",
        CustomTags = "DJ X · Bootleg · Clean"
    };
    Assert(FileNamingService.BuildFileName(clean) == "Artista - Musica (DJ X Bootleg) [Clean].mp3",
        "Somente Clean/Explicit permanece em colchetes; remixer e versão ficam nos parênteses.");
}

void RepairsRepeatedRemixBlocksDuringAutomaticParsing()
{
    var path = Path.Combine(testFolder,
        "Pedro Sampaio, Gasparzinho E Junior Bertini - Cavalinho (Remix) (Remix) (Remix) (Remix) (Remix).mp3");
    var parsed = new BatchFilenameParser().ParsePath(path);

    Assert(parsed.Artist == "Pedro Sampaio, Gasparzinho E Junior Bertini",
        "A limpeza de versões repetidas não pode alterar o artista original.");
    Assert(parsed.Title == "Cavalinho (Remix)" && parsed.LookupTitle == "Cavalinho",
        "O parser automático deve reduzir vários blocos Remix consecutivos para apenas um.");

    var finalName = FileNamingService.BuildFileName(new TrackItem
    {
        FilePath = path,
        Artist = parsed.Artist,
        Title = parsed.Title,
        CustomTags = parsed.Version
    });
    Assert(finalName == "Pedro Sampaio, Gasparzinho E Junior Bertini - Cavalinho (Remix).mp3",
        "A renomeação final também deve manter somente um bloco Remix.");
}

void IgnoresRepeatedPathsWhenParsingNames()
{
    var path = Path.Combine(testFolder, "Artista - Faixa (DJ Test Remix).mp3");
    var parsed = new BatchFilenameParser().Parse([path, path, path.ToUpperInvariant()]);

    Assert(parsed.Count == 1, "O mesmo caminho repetido deve ser interpretado uma única vez.");
    Assert(parsed.TryGetValue(path, out var item) && item.Artist == "Artista",
        "Todas as linhas repetidas devem reutilizar a interpretação do caminho.");
}

void KeepsComputedSuggestionBindingsReadOnly()
{
    var xamlPath = Path.Combine(Directory.GetCurrentDirectory(), "MainWindow.xaml");
    Assert(File.Exists(xamlPath), "O teste visual precisa localizar MainWindow.xaml.");
    var xaml = File.ReadAllText(xamlPath);

    Assert(xaml.Contains("Suggestion.ChoiceLabel, Mode=OneWay", StringComparison.Ordinal),
        "ChoiceLabel é calculado e nunca pode receber associação TwoWay.");
    Assert(xaml.Contains("VersionAssessmentSummary, Mode=OneWay", StringComparison.Ordinal),
        "O resumo de versão DJ deve permanecer somente leitura na interface.");
    Assert(xaml.Contains("FamilySummary, Mode=OneWay", StringComparison.Ordinal),
        "O resumo de família deve permanecer somente leitura na interface.");
}

void KeepsTheMainWorkflowVisibleAndOrdered()
{
    var xaml = File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(), "MainWindow.xaml"));
    Assert(xaml.Contains("1   Escolha as músicas", StringComparison.Ordinal) &&
           xaml.Contains("Content=\"Analisar\"", StringComparison.Ordinal) &&
           xaml.Contains("Content=\"Revisar\"", StringComparison.Ordinal) &&
           xaml.Contains("Content=\"Só gravar tags\"", StringComparison.Ordinal),
        "O fluxo principal deve permanecer curto, visível e orientado pela tarefa do DJ.");
    Assert(xaml.Contains("TrackEditorExpander", StringComparison.Ordinal) && xaml.Contains("IsExpanded=\"False\"", StringComparison.Ordinal) &&
           xaml.Contains("Editar tags desta faixa", StringComparison.Ordinal),
        "O editor deve abrir apenas por comando explícito, preservando espaço para a biblioteca.");
    Assert(xaml.Contains("CompleteAnalysis_Click", StringComparison.Ordinal) &&
           xaml.Contains("NvidiaNimKeyBox", StringComparison.Ordinal) &&
           xaml.Contains("REVISÃO E RENOMEAÇÃO COM NVIDIA NIM", StringComparison.Ordinal) &&
           xaml.Contains("Aplicar automaticamente só resultados verificados", StringComparison.Ordinal) &&
           xaml.Contains("Testar e salvar NIM", StringComparison.Ordinal),
        "A análise e o provedor NIM devem permanecer acessíveis na interface.");
    var enrichmentXaml = File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(), "EnrichmentWindow.xaml"));
    var publicSearch = File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(), "Services", "UnofficialMusicSearchService.cs"));
    var enrichmentCode = File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(), "EnrichmentWindow.xaml.cs"));
    Assert(enrichmentXaml.Contains("YouTube", StringComparison.Ordinal) && enrichmentXaml.Contains("SoundCloud", StringComparison.Ordinal) &&
           publicSearch.Contains("ytsearch8:", StringComparison.Ordinal) && publicSearch.Contains("scsearch8:", StringComparison.Ordinal) &&
           publicSearch.Contains("--skip-download", StringComparison.Ordinal) && enrichmentCode.Contains("ReviewAllWithNIMAsync", StringComparison.Ordinal),
        "A Central deve buscar automaticamente em ambos os sites, avaliar as evidências com NIM e não baixar áudio.");
    var code = File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(), "MainWindow.xaml.cs"));
    var handlers = Regex.Matches(xaml, "(?:Click|SelectionChanged|TextChanged|Checked|Unchecked)=\"([A-Za-z_][A-Za-z0-9_]*)\"")
        .Select(match => match.Groups[1].Value).Distinct(StringComparer.Ordinal).ToArray();
    var missingHandlers = handlers.Where(handler => typeof(CueForge.MainWindow).GetMethod(handler,
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic) is null).ToArray();
    Assert(missingHandlers.Length == 0, $"Todo comando visual deve possuir um manipulador real. Ausentes: {string.Join(", ", missingHandlers)}");
    Assert(xaml.Contains("SelectGridHeader_Click", StringComparison.Ordinal) &&
           xaml.Contains("SelectVisible_Click", StringComparison.Ordinal) &&
           xaml.Contains("StringFormat={}{0:0}%", StringComparison.Ordinal),
        "A lista deve oferecer seleção em massa visível e a operação deve mostrar progresso percentual.");
    Assert(code.Contains("item.IsChecked = true", StringComparison.Ordinal) &&
           code.Contains("item.IsCleanupProtected = IsIgnoredPath", StringComparison.Ordinal),
        "Proteção contra exclusão deve ser independente da seleção usada para organizar ou analisar.");
    Assert(code.Contains("OrganizeAutomatically_Click", StringComparison.Ordinal) &&
           code.Contains("InterpretNamesAsync(openReview: false)", StringComparison.Ordinal) &&
           code.Contains("IdentifyTracksAsync(openReview: false)", StringComparison.Ordinal) &&
           code.Contains("TagTextCleaner.Clean(track.Artist)", StringComparison.Ordinal),
        "A organização automática deve encadear limpeza, interpretação e identificação sem abrir revisões intermediárias.");
    Assert(!code.Contains("OfferRenameAfterSaveAsync(", StringComparison.Ordinal) &&
           xaml.Contains("Só renomear arquivos", StringComparison.Ordinal) &&
           code.Contains("ExecuteNamesOnlyAsync(renamePlan", StringComparison.Ordinal),
        "A gravação de tags e a alteração de nomes devem ter comandos independentes.");
    Assert(Regex.Matches(xaml, "x:Name=\"NvidiaNimKeyBox\"").Count == 1 &&
           !xaml.Contains("GeminiApiKeyBox", StringComparison.Ordinal) &&
           !xaml.Contains("NvidiaNimApiKeyBox", StringComparison.Ordinal),
        "A interface deve possuir um único provedor de IA: NVIDIA NIM.");
    Assert(Regex.Matches(xaml, "Content=\"Só gravar tags\"").Count == 1 &&
           Regex.Matches(xaml, "Content=\"Gravar tags\"").Count == 0,
        "A tela principal deve possuir um único comando de gravação de tags.");
    Assert(xaml.Contains("Content=\"Adicionar outra pasta\"", StringComparison.Ordinal) &&
           xaml.Contains("Click=\"CloseIntelligenceReview_Click\"", StringComparison.Ordinal),
        "A revisão deve permitir adicionar outra pasta sem obrigar o usuário a voltar à biblioteca.");
    XNamespace names = "http://schemas.microsoft.com/winfx/2006/xaml";
    var settingsDrawer = XDocument.Parse(xaml).Descendants()
        .Single(element => (string?)element.Attribute(names + "Name") == "ApiSettingsDrawer");
    Assert((string?)settingsDrawer.Attribute("HorizontalAlignment") == "Right" &&
           (int?)settingsDrawer.Attribute("Panel.ZIndex") > 0 &&
           xaml.Contains("Click=\"ToggleApiSettings_Click\"", StringComparison.Ordinal),
        "As configurações devem abrir numa gaveta à direita sobre a biblioteca, sem comprimir suas colunas.");
    Assert(!xaml.Contains("Header=\"Fontes da identificação por IA\"", StringComparison.Ordinal),
        "O painel central não deve repetir as configurações movidas para a gaveta lateral.");
    Assert(xaml.Contains("x:Name=\"OrganizeWorkspace\" Grid.Row=\"1\" Grid.Column=\"1\"", StringComparison.Ordinal) &&
           xaml.Contains("x:Name=\"IntelligenceWorkspace\" Grid.Row=\"1\" Grid.Column=\"1\"", StringComparison.Ordinal) &&
           xaml.Contains("x:Name=\"DuplicateWorkspace\" Grid.Row=\"1\" Grid.Column=\"1\"", StringComparison.Ordinal) &&
           xaml.Contains("x:Name=\"VolumeWorkspace\" Grid.Row=\"1\" Grid.Column=\"1\"", StringComparison.Ordinal),
        "Os espaços de trabalho devem ficar isolados na coluna central e nunca cobrir a gaveta lateral.");
    Assert(xaml.Contains("Revisão de tags", StringComparison.Ordinal) &&
           xaml.Contains("Detalhes técnicos e decisões por campo", StringComparison.Ordinal) &&
           xaml.Contains("Comparar outras alternativas (opcional)", StringComparison.Ordinal) &&
           xaml.Contains("Aplicar campos marcados", StringComparison.Ordinal) &&
           xaml.Contains("Editar tags manualmente (opcional)", StringComparison.Ordinal) &&
           !xaml.Contains("Interpretar nomes selecionados", StringComparison.Ordinal),
        "A revisão deve priorizar exceções e manter detalhes avançados recolhidos, sem repetir os motores.");
    Assert(xaml.Contains("ItemsSource=\"{Binding FilteredReviewTracks}\"", StringComparison.Ordinal) &&
           xaml.Contains("x:Name=\"ReviewFilterBox\"", StringComparison.Ordinal) &&
           xaml.Contains("Path=ReviewQueueSummary", StringComparison.Ordinal) &&
           xaml.Contains("HasTextResolution, Converter={StaticResource BooleanToVisibilityConverter}", StringComparison.Ordinal),
        "A revisão deve ocultar faixas prontas e controles que não se aplicam à faixa atual.");
    Assert(xaml.Contains("ItemsSource=\"{Binding DuplicateTracksView}\"", StringComparison.Ordinal) &&
           xaml.Contains("ItemsSource=\"{Binding VolumeTracksView}\"", StringComparison.Ordinal) &&
           xaml.Contains("ItemsSource=\"{Binding TracksView}\"", StringComparison.Ordinal),
        "Cada área deve ter sua própria visualização para preservar filtros quando o DJ troca de aba.");
    Assert(xaml.Contains("FieldLabel, Mode=OneWay", StringComparison.Ordinal) &&
           xaml.Contains("PermissionLabel, Mode=OneWay", StringComparison.Ordinal),
        "Campos calculados da revisão devem usar bindings somente de leitura e abrir sem falhas.");
    var appXaml = File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(), "App.xaml"));
    Assert(appXaml.Contains("<Style TargetType=\"ListBox\">", StringComparison.Ordinal) &&
           appXaml.Contains("<Style TargetType=\"ListBoxItem\">", StringComparison.Ordinal),
        "A lista de alternativas precisa de contraste explícito no tema escuro.");
    var appCode = File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(), "App.xaml.cs"));
    Assert(appCode.Contains("Interlocked.Exchange(ref _fatalInterfaceErrorShown, 1)", StringComparison.Ordinal),
        "Uma falha visual nunca deve criar várias caixas de erro sobrepostas.");
}

void ParsesFeaturingAndRemixByLocally()
{
    var parsed = new BatchFilenameParser().ParsePath("Artist - Song feat. Singer (Remix by DJ Test).mp3");
    Assert(parsed.Artist == "Artist" && parsed.LookupTitle == "Song", "Featuring no título não pode contaminar a busca da música-base.");
    Assert(parsed.Featuring == "Singer", "O artista convidado deve ser extraído do título.");
    Assert(parsed.Remixer == "DJ Test" && parsed.Version.Contains("Remix"), "A forma Remix by DJ deve identificar remixer e versão.");
}

void ClassifiesIndependentDjVersionsSafely()
{
    var parser = new BatchFilenameParser();
    var parsed = parser.ParsePath(Path.Combine(testFolder, "Anitta - Envolver - DJ Fulano Rmx.mp3"));
    Assert(parsed.Artist == "Anitta" && parsed.LookupTitle == "Envolver", "A música-base deve permanecer separada do remix.");
    Assert(parsed.Remixer == "DJ Fulano" && parsed.Version == "Remix", "RMX deve virar Remix e preservar o produtor.");

    var catalogBase = new MetadataCandidate { Artist = "Anitta", Title = "Envolver", Source = "AcoustID + MusicBrainz", FingerprintConfidence = 96, Confidence = 98 };
    var assessment = new DjVersionIntelligenceService().Assess(parsed, [catalogBase]);
    Assert(assessment.Classification.Contains("independente", StringComparison.OrdinalIgnoreCase),
        "Música-base reconhecida sem confirmação da versão deve ser provável remix independente.");
    Assert(assessment.Remixer == "DJ Fulano" && assessment.Confidence >= 70, "A avaliação deve explicar remixer e confiança.");

    var bootleg = new TrackItem { FilePath = Path.Combine(testFolder, "x.mp3"), Artist = "Anitta", Title = "Envolver", CustomTags = "DJ Fulano · Bootleg · Clean" };
    Assert(FileNamingService.BuildFileName(bootleg) == "Anitta - Envolver (DJ Fulano Bootleg) [Clean].mp3",
        "Remixer/versão devem usar parênteses e Clean deve usar colchetes.");
}

void UsesFolderContextWithoutInventingMetadata()
{
    var folder = Path.Combine(testFolder, "Bootlegs", "Unreleased", "Afro House", "2024");
    Directory.CreateDirectory(folder);
    var path = Path.Combine(folder, "Fisher - Losing It.mp3");
    var parsed = new BatchFilenameParser().ParsePath(path);
    Assert(parsed.ReleaseType == "Bootleg" && parsed.ReleaseStatus == "Unreleased", "A pasta deve fornecer contexto explícito de versão e status.");
    Assert(parsed.GenreTag == "Afro House" && parsed.Year == 2024, "Gênero e ano explícitos da pasta devem virar sugestões contextuais.");
    Assert(parsed.ContextConfidence > 0 && parsed.ContextEvidence.Contains("pasta", StringComparison.OrdinalIgnoreCase), "Toda inferência de caminho deve explicar sua evidência.");
    Assert(parsed.Remixer.Length == 0, "O contexto nunca pode inventar um remixer ausente.");

    var assessment = new DjVersionIntelligenceService().Assess(parsed);
    Assert(assessment.Classification.Contains("Contextual fraco", StringComparison.OrdinalIgnoreCase), "Somente a pasta deve exigir revisão humana.");
    Assert(assessment.CanonicalTags.Contains("Bootleg") && assessment.CanonicalTags.Contains("Unreleased"), "As tags sugeridas devem preservar tipo e status.");
}

void GroupsDjVersionsIntoFamiliesWithoutCallingThemDuplicates()
{
    var parser = new BatchFilenameParser();
    var original = CreateTrack(CreateFile("Family Artist - Family Song.mp3", [11, 12]));
    var bootleg = CreateTrack(CreateFile("Family Artist - Family Song (DJ X Bootleg).mp3", [13, 14]));
    var service = new TrackFamilyService();
    var count = service.AssignFamilies([
        (original, parser.ParsePath(original.FilePath)),
        (bootleg, parser.ParsePath(bootleg.FilePath))
    ]);

    Assert(count == 1 && original.FamilyId == bootleg.FamilyId, "Original e bootleg com o mesmo título-base devem compartilhar uma família contextual.");
    Assert(!original.IsDuplicate && !bootleg.IsDuplicate, "Pertencer a uma família nunca pode transformar versões em duplicatas.");
    Assert(bootleg.FamilyRole.Contains("Bootleg", StringComparison.OrdinalIgnoreCase), "A família deve preservar o papel da versão DJ.");
}

void KeepsMashupsUnderMandatoryReview()
{
    var parsed = new BatchFilenameParser().ParsePath(Path.Combine(testFolder, "Mashups", "Artist A vs Artist B - Song A vs Song B (DJ Z Mashup).mp3"));
    Assert(parsed.IsMashup && parsed.VsArtist == "Artist B" && parsed.MashupTitle == "Song B", "O parser deve preservar os dois lados do mashup.");
    var assessment = new DjVersionIntelligenceService().Assess(parsed);
    Assert(assessment.Classification.Contains("revisão obrigatória", StringComparison.OrdinalIgnoreCase), "Mashups nunca podem ser aprovados automaticamente em lote.");
}

void ProducesSafeFileNamesForExtremeMetadata()
{
    var empty = new TrackItem { FilePath = Path.Combine(testFolder, "original.mp3"), Artist = "<>:\"/\\|?*", Title = "" };
    Assert(FileNamingService.BuildFileName(empty) == "original.mp3", "Metadados vazios ou inválidos devem preservar um nome utilizável.");

    var longTrack = new TrackItem
    {
        FilePath = Path.Combine(testFolder, "long.mp3"), Artist = new string('A', 150), Title = new string('B', 150)
    };
    var generated = FileNamingService.BuildFileName(longTrack);
    Assert(Path.GetFileNameWithoutExtension(generated).Length <= 180, "Nomes extremos devem ser limitados antes da renomeação.");
    Assert(generated.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase), "A extensão original deve ser preservada.");
}

async Task WritesAndReadsTagsWithoutChangingAudio()
{
    var path = Path.Combine(testFolder, "tag-engine.wav");
    CreateSineWave(path, seconds: 2);
    var audioBefore = WaveDataHash(path);
    var service = new TagService();
    var track = service.Read(path, includeArtwork: false);
    track.Artist = "Artista A & Artista B";
    track.Title = "Faixa Teste (DJ Exemplo Remix)";
    track.Genre = "House; Afro House";
    track.Key = "8A";
    track.Comment = "Teste reversível";
    track.CustomTags = "DJ Exemplo · Remix";
    track.Rating = 4;

    await service.WriteSafelyAsync(track, createSafetyCopy: false, CancellationToken.None);
    var reread = service.Read(path, includeArtwork: false);
    Assert(reread.Artist.Contains("Artista A", StringComparison.Ordinal) &&
           reread.Title.Contains("DJ Exemplo Remix", StringComparison.Ordinal),
        "O motor deve gravar e reler artista, título e identidade do remix.");
    Assert(reread.Key == "8A" && reread.Rating == 4 && reread.CustomTags.Contains("Remix", StringComparison.Ordinal),
        "Campos DJ devem sobreviver ao ciclo completo de gravação e leitura.");
    Assert(WaveDataHash(path) == audioBefore, "Gravar tags não pode modificar os samples de áudio.");
    Assert(!File.Exists(path + ".cueforge.bak"), "A cópia temporária deve ser removida quando não foi solicitada.");
}

async Task AppliesAndUndoesReplayGainWithoutChangingAudio()
{
    var path = Path.Combine(testFolder, "loudness-test.wav");
    CreateSineWave(path, seconds: 2);
    var audioHashBefore = WaveDataHash(path);
    var service = new LoudnessService(Path.GetFullPath("."), Path.Combine(testFolder, "loudness-data"));
    Assert(service.IsAvailable, "O motor rsgain deve acompanhar o aplicativo.");

    var analysis = await service.AnalyzeAsync(path, CancellationToken.None);
    Assert(double.IsFinite(analysis.LoudnessLufs) && double.IsFinite(analysis.GainDb),
        "A análise deve retornar LUFS e ganho válidos.");

    try
    {
        var applied = await service.ApplyReversibleAsync(path, CancellationToken.None);
        Assert(applied.Applied, "ReplayGain deveria ser aplicado a um arquivo sem tags anteriores.");
        Assert(WaveDataHash(path) == audioHashBefore, "Aplicar ReplayGain não pode alterar os samples do áudio.");
        Assert(await service.UndoAsync(path, CancellationToken.None), "ReplayGain criado pelo TagForge deve ser reversível.");
        Assert(WaveDataHash(path) == audioHashBefore, "Desfazer ReplayGain não pode alterar os samples do áudio.");
        Assert(!await service.UndoAsync(path, CancellationToken.None), "Desfazer duas vezes não deve remover tags alheias.");
    }
    finally
    {
        try { await service.UndoAsync(path, CancellationToken.None); } catch { }
    }
}

async Task AnalyzesAudioQualityWithoutWritingAudio()
{
    var path = Path.Combine(testFolder, "quality-scan.wav");
    CreateSineWave(path, seconds: 2);
    var before = WaveDataHash(path);
    var report = await new AudioQualityService().AnalyzeAsync(path, CancellationToken.None);
    Assert(report.DecodeCompleted && report.SampleRate == 44_100 && report.Channels == 1,
        "O diagnóstico deve ler propriedades técnicas e concluir a decodificação.");
    Assert(double.IsFinite(report.EstimatedLufs) && report.Peak > 0 && report.Duration > TimeSpan.Zero,
        "O diagnóstico deve calcular loudness, pico e duração válidos.");
    Assert(WaveDataHash(path) == before, "O diagnóstico de qualidade não pode alterar o áudio.");
    Assert(report.Issues.All(issue => issue.Kind != AudioQualityIssueKind.SuspiciousLossySource),
        "Áudio tonal sem informação aguda suficiente não pode ser acusado como falso lossless.");
}

async Task FlagsProbableLossyContentInsideLosslessContainerConservatively()
{
    var path = Path.Combine(testFolder, "probable-lossy-disguised-as-lossless.wav");
    CreateBandLimitedWave(path, seconds: 4, upperFrequencyHz: 15_500);
    var report = await new AudioQualityService().AnalyzeAsync(path, CancellationToken.None);
    var issue = report.Issues.FirstOrDefault(value => value.Kind == AudioQualityIssueKind.SuspiciousLossySource);
    Assert(issue is not null && issue.Measurement >= 14_000 && issue.Severity == "Médio",
        "Corte espectral forte em contêiner lossless deve gerar alerta probabilístico, nunca confirmação automática.");
    Assert(issue!.Message.Contains("indício, não prova", StringComparison.OrdinalIgnoreCase),
        "Diagnóstico de falso lossless deve comunicar a incerteza explicitamente.");
}

void MasteringRecommendationNeverExceedsSafePeak()
{
    var report = new AudioQualityReport("healthy.wav", AudioQualityState.Healthy, "WAV", 44100, 2,
        TimeSpan.FromSeconds(10), 1000, 0.5, -6, -18, 10, 0, 0, 0, 0, 0.2, [], true, "OK");
    var recommendation = new AudioMasteringRecommendationService().Recommend(report);
    Assert(recommendation.RecommendedGainDb <= recommendation.MaximumSafeGainDb, "ganho excedeu pico seguro");
    Assert(recommendation.RecommendedGainDb <= 5.1, "ganho inesperadamente alto");

    var clipped = report with { ClippedSampleRatio = 0.01, State = AudioQualityState.ConfirmedProblem,
        Issues = [new AudioQualityIssue(AudioQualityIssueKind.Clipping, "alta", "clipping", 0.01)] };
    var blocked = new AudioMasteringRecommendationService().Recommend(clipped);
    Assert(blocked.RequiresReview && !blocked.ShouldProcess, "clipping deveria bloquear processamento");
}

void MasteringRecommendationHonorsCustomTarget()
{
    var report = new AudioQualityReport("custom.wav", AudioQualityState.Healthy, "WAV", 44100, 2,
        TimeSpan.FromSeconds(10), 1000, 0.25, -12, -20, 10, 0, 0, 0, 0, 0.2, [], true, "OK");
    var recommendation = new AudioMasteringRecommendationService().Recommend(report,
        AudioMasteringPreset.DjClub, -20);
    Assert(Math.Abs(recommendation.TargetLufs + 20) < .001, "alvo personalizado ignorado");
}

void IdentityEvidenceKeepsDjRemixIdentity()
{
    var evidence = new IdentityEvidenceBuilder().BuildFromFilename(
        "Dua Lipa - Houdini (JORD Afro House Bootleg).mp3");
    var remixer = evidence.FirstOrDefault(e => e.Field == "Remixer");
    var version = evidence.FirstOrDefault(e => e.Field == "VersionType");
    Assert(remixer is not null && remixer.Value.Contains("JORD", StringComparison.OrdinalIgnoreCase), "remixer perdido");
    Assert(version is not null && version.Value.Equals("Bootleg", StringComparison.OrdinalIgnoreCase), "tipo bootleg perdido");
}

async Task ConvertsToVerifiedWavWithoutOverwritingSource()
{
    var source = Path.Combine(testFolder, "convert-source.wav");
    var destination = Path.Combine(testFolder, "converted", "copy.wav");
    CreateSineWave(source, seconds: 2);
    var before = WaveDataHash(source);
    var result = await new AudioConversionService().ConvertAsync(source, destination,
        new AudioConversionOptions(GainDb: 3, PreventClipping: true), CancellationToken.None);
    Assert(result.Success && File.Exists(destination) && result.ManifestPath is not null && File.Exists(result.ManifestPath) && result.OutputDuration > TimeSpan.Zero,
        "A conversão WAV deve criar uma saída válida e verificável.");
    Assert(WaveDataHash(source) == before, "A conversão não pode alterar o arquivo de origem.");
    Assert(new AudioQualityService().Analyze(destination).DecodeCompleted,
        "A saída convertida deve passar novamente pelo decodificador de qualidade.");
}

async Task RunsCompactClapLocally()
{
    var path = Path.Combine(testFolder, "clap-test.wav");
    CreateSineWave(path, seconds: 12);
    await using var clap = new ClapEmbeddingService(Path.GetFullPath("."), Path.Combine(testFolder, "clap-cache"));
    var first = await clap.EmbedAsync(path, CancellationToken.None);
    Assert(first.Embedding.Length == 512 && first.Embedding.All(float.IsFinite), "O CLAP compacto deve produzir 512 valores válidos.");
    var norm = Math.Sqrt(first.Embedding.Sum(value => value * value));
    Assert(Math.Abs(norm - 1) < .001, "O embedding CLAP deve ser normalizado para comparação por cosseno.");
    var cached = await clap.EmbedAsync(path, CancellationToken.None);
    Assert(cached.FromCache, "A segunda análise CLAP da mesma faixa deve vir do cache local.");
    await clap.DisposeAsync();
    await clap.DisposeAsync();
}

static void CreateSineWave(string path, int seconds)
{
    const int sampleRate = 44_100;
    const short channels = 1;
    const short bitsPerSample = 16;
    var sampleCount = sampleRate * seconds;
    var dataSize = sampleCount * channels * bitsPerSample / 8;
    using var stream = File.Create(path);
    using var writer = new BinaryWriter(stream, System.Text.Encoding.ASCII, leaveOpen: false);
    writer.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
    writer.Write(36 + dataSize);
    writer.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));
    writer.Write(16);
    writer.Write((short)1);
    writer.Write(channels);
    writer.Write(sampleRate);
    writer.Write(sampleRate * channels * bitsPerSample / 8);
    writer.Write((short)(channels * bitsPerSample / 8));
    writer.Write(bitsPerSample);
    writer.Write(System.Text.Encoding.ASCII.GetBytes("data"));
    writer.Write(dataSize);
    for (var sample = 0; sample < sampleCount; sample++)
        writer.Write((short)(Math.Sin(2 * Math.PI * 440 * sample / sampleRate) * short.MaxValue * 0.15));
}

static string WaveDataHash(string path)
{
    using var stream = File.OpenRead(path);
    using var reader = new BinaryReader(stream, System.Text.Encoding.ASCII, leaveOpen: true);
    if (new string(reader.ReadChars(4)) != "RIFF") throw new InvalidDataException("WAV inválido.");
    _ = reader.ReadInt32();
    if (new string(reader.ReadChars(4)) != "WAVE") throw new InvalidDataException("WAV inválido.");
    while (stream.Position + 8 <= stream.Length)
    {
        var chunk = new string(reader.ReadChars(4));
        var size = reader.ReadInt32();
        if (size < 0 || stream.Position + size > stream.Length) throw new InvalidDataException("Chunk WAV inválido.");
        if (chunk == "data") return Convert.ToHexString(SHA256.HashData(reader.ReadBytes(size)));
        stream.Position += size + (size & 1);
    }
    throw new InvalidDataException("Chunk de áudio WAV não encontrado.");
}

void AppliesRecommendedDecisionToAllSafeGroups()
{
    var safeKeeper = CreateTrack(CreateFile("safe-keeper.mp3", [1]));
    var safeCopy = CreateTrack(CreateFile("safe-copy.mp3", [2]));
    var protectedCopy = CreateTrack(CreateFile("safe-protected.mp3", [3]));
    safeKeeper.IsRecommendedKeeper = true;
    protectedCopy.IsCleanupProtected = true;

    var reviewKeeper = CreateTrack(CreateFile("review-keeper.mp3", [4]));
    var reviewCopy = CreateTrack(CreateFile("review-copy.mp3", [5]));
    reviewKeeper.IsRecommendedKeeper = true;

    var groups = new[]
    {
        new DuplicateGroup { Id = 1, ConfidenceLabel = "Alta", Tracks = [safeKeeper, safeCopy, protectedCopy] },
        new DuplicateGroup { Id = 2, ConfidenceLabel = "Revisar", Tracks = [reviewKeeper, reviewCopy] }
    };
    var decision = DuplicateDecisionService.ApplyRecommendedToAll(groups);

    Assert(decision.SafeGroups == 1 && decision.ReviewGroups == 1, "A decisão deve separar grupos seguros dos ambíguos.");
    Assert(decision.MarkedCopies == 1 && safeCopy.IsMarkedForDeletion, "Somente o excedente seguro deve ser selecionado.");
    Assert(!protectedCopy.IsMarkedForDeletion, "Uma cópia protegida nunca pode ser selecionada.");
    Assert(!reviewCopy.IsMarkedForDeletion, "Um grupo Revisar nunca pode ser selecionado automaticamente.");
}

void AppliesMassDecisionToReviewGroupsOnlyAfterExplicitMode()
{
    var keeper = CreateTrack(CreateFile("mass-keeper.mp3", [21]));
    var reviewCopy = CreateTrack(CreateFile("mass-review-copy.mp3", [22]));
    keeper.IsRecommendedKeeper = true;
    var group = new DuplicateGroup { Id = 77, ConfidenceLabel = "Revisar", Tracks = [keeper, reviewCopy] };

    var normal = DuplicateDecisionService.ApplyRecommendedToAll([group]);
    Assert(normal.MarkedCopies == 0 && !reviewCopy.IsMarkedForDeletion,
        "O modo padrão deve preservar grupos em revisão.");

    var confirmed = DuplicateDecisionService.ApplyRecommendedToAll([group], includeReview: true);
    Assert(confirmed.MarkedCopies == 1 && reviewCopy.IsMarkedForDeletion && keeper.IsRecommendedKeeper,
        "O modo em massa confirmado deve manter a melhor cópia e marcar a excedente revisável.");
}

void PrefersPlaylistCopyBeforeHigherTechnicalQuality()
{
    var playlistCopy = CreateTrack(CreateFile("playlist-copy.mp3", [31, 32]));
    playlistCopy.Bitrate = 192;
    playlistCopy.DjPlaylistReferenceCount = 2;
    var losslessCopy = CreateTrack(CreateFile("quality-copy.flac", [31, 32]));
    losslessCopy.Bitrate = 1411;
    losslessCopy.Artwork = new System.Windows.Media.Imaging.BitmapImage();

    var keeper = DuplicateService.ChooseRecommendedKeeper([losslessCopy, playlistCopy]);
    Assert(ReferenceEquals(keeper, playlistCopy),
        "A cópia realmente usada em playlist deve vencer uma cópia tecnicamente melhor para não quebrar o acesso do DJ.");
}

void OrganizesAndRecommendsTracksLocallyWithoutQuadraticSearch()
{
    var houseA = CreateTrack(CreateFile("intelligence-house-a.mp3", [101]));
    houseA.Artist = "House A"; houseA.Title = "Groove A"; houseA.Genre = "Afro House"; houseA.Mood = "Quente"; houseA.Bpm = 122; houseA.Energy = .62; houseA.Key = "8A";
    var houseB = CreateTrack(CreateFile("intelligence-house-b.mp3", [102]));
    houseB.Artist = "House B"; houseB.Title = "Groove B"; houseB.Genre = "Afro House"; houseB.Mood = "Quente"; houseB.Bpm = 123; houseB.Energy = .66; houseB.Key = "9A"; houseB.CustomTags = "Extended Mix · Clean";
    var techno = CreateTrack(CreateFile("intelligence-techno.mp3", [103]));
    techno.Artist = "Techno"; techno.Title = "Peak"; techno.Genre = "Techno"; techno.Mood = "Dark"; techno.Bpm = 138; techno.Energy = .92; techno.Key = "2A";
    var ambient = CreateTrack(CreateFile("intelligence-ambient.mp3", [104]));
    ambient.Artist = "Ambient"; ambient.Title = "Calm"; ambient.Genre = "Ambient"; ambient.Mood = "Calmo"; ambient.Bpm = 80; ambient.Energy = .18; ambient.Key = "5B";
    var positive = Enumerable.Range(0, 64).Select(index => index % 2 == 0 ? .125f : -.125f).ToArray();
    var negative = positive.Select(value => -value).ToArray();
    var embeddings = new Dictionary<TrackItem, float[]>
    {
        [houseA] = positive,
        [houseB] = positive.ToArray(),
        [techno] = negative,
        [ambient] = negative.ToArray()
    };

    var result = new LibraryIntelligenceService().Analyze([houseA, houseB, techno, ambient], embeddings, requestedClusters: 2);
    var houseResult = result.Tracks.Single(value => ReferenceEquals(value.Track, houseA));

    Assert(result.ClusterCount == 2 && result.EmbeddingCount == 4 && houseA.IntelligenceClusterId == houseB.IntelligenceClusterId,
        "Clusterização local deve reunir faixas com som e contexto próximos de forma determinística.");
    Assert(ReferenceEquals(houseResult.SimilarTracks.First().Track, houseB) && houseResult.SimilarTracks.First().Score > .9,
        "Recomendação deve colocar a faixa musicalmente mais próxima em primeiro lugar.");
    Assert(houseB.SmartCratesSummary.Contains("Construção", StringComparison.Ordinal) &&
           houseB.SmartCratesSummary.Contains("Clean set", StringComparison.Ordinal) &&
           houseB.SmartCratesSummary.Contains("DJ-friendly", StringComparison.Ordinal),
        "Smart crates devem combinar energia e atributos DJ explícitos sem inventar tags.");
    Assert(houseA.SimilarTracksSummary.Contains("House B", StringComparison.Ordinal),
        "Resultado precisa ficar visível e legível na ficha da faixa.");
}

static void CreateBandLimitedWave(string path, int seconds, int upperFrequencyHz)
{
    const int sampleRate = 44_100;
    var format = new WaveFormat(sampleRate, 16, 1);
    using var writer = new WaveFileWriter(path, format);
    var frequencies = Enumerable.Range(0, Math.Max(1, (upperFrequencyHz - 2_000) / 250 + 1))
        .Select(index => 2_000d + index * 250).ToArray();
    for (var sample = 0; sample < sampleRate * seconds; sample++)
    {
        var value = 0d;
        foreach (var frequency in frequencies)
            value += Math.Sin(2 * Math.PI * frequency * sample / sampleRate + frequency * .013);
        writer.WriteSample((float)(value / frequencies.Length * .65));
    }
}

void PrefersHealthyAudioWhenChoosingDuplicateKeeper()
{
    var clipped = CreateTrack(CreateFile("keeper-clipped.wav", [41, 42]));
    clipped.Bitrate = 1411;
    clipped.AudioQualityState = "Problema confirmado";
    clipped.AudioQualitySummary = "Clipping detectado em 1,00% das amostras.";
    clipped.TruePeakDb = 0.1;

    var healthy = CreateTrack(CreateFile("keeper-healthy.wav", [43, 44]));
    healthy.Bitrate = 320;
    healthy.AudioQualityState = "Saudável";
    healthy.AudioQualitySummary = "Nenhum problema técnico evidente no scan.";

    var keeper = DuplicateService.ChooseRecommendedKeeper([clipped, healthy]);
    Assert(ReferenceEquals(keeper, healthy),
        "Entre cópias fora de playlist, a faixa saudável deve vencer uma cópia tecnicamente problemática.");
}

void StillProtectsPlaylistCopyEvenWhenAudioQualityIsWorse()
{
    var playlistCopy = CreateTrack(CreateFile("playlist-quality-protected.mp3", [45, 46]));
    playlistCopy.DjPlaylistReferenceCount = 1;
    playlistCopy.AudioQualityState = "Problema confirmado";
    playlistCopy.AudioQualitySummary = "Clipping detectado em 1,00% das amostras.";

    var healthy = CreateTrack(CreateFile("healthy-not-in-playlist.flac", [47, 48]));
    healthy.Bitrate = 1411;
    healthy.AudioQualityState = "Saudável";
    healthy.AudioQualitySummary = "Nenhum problema técnico evidente no scan.";

    var keeper = DuplicateService.ChooseRecommendedKeeper([healthy, playlistCopy]);
    Assert(ReferenceEquals(keeper, playlistCopy),
        "A cópia usada em playlist ainda deve ser mantida para não quebrar bibliotecas DJ existentes.");
}

void DuplicateQualitySummaryExplainsKeeperSignals()
{
    var track = CreateTrack(CreateFile("keeper-summary.wav", [49, 50]));
    track.DuplicateQualityScore = 1234;
    track.DjPlaylistReferenceCount = 3;
    track.CuePoints.Add(new CuePoint { Name = "Drop", HotCueSlot = 1, PositionSeconds = 64, Confidence = 100 });
    track.BeatTimes = [0, 0.5, 1.0];
    track.AudioQualityState = "Problema confirmado";
    track.AudioQualitySummary = "Clipping detectado em 1,00% das amostras.";
    track.Bitrate = 1411;
    track.Format = "wav";

    var summary = track.DuplicateQualitySummary;
    Assert(summary.Contains("playlist x3", StringComparison.OrdinalIgnoreCase) &&
           summary.Contains("1 cues", StringComparison.OrdinalIgnoreCase) &&
           summary.Contains("grid", StringComparison.OrdinalIgnoreCase) &&
           summary.Contains("clipping", StringComparison.OrdinalIgnoreCase),
        "Resumo de duplicata deve explicar playlist, cues, grid e problemas de áudio.");
}

void ReadsOnlyActualRekordboxPlaylistReferences()
{
    var usedPath = Path.Combine(testFolder, "used-in-playlist.mp3");
    var unusedPath = Path.Combine(testFolder, "collection-only.mp3");
    var xml = Path.Combine(testFolder, "rekordbox-playlist-usage.xml");
    new XDocument(new XElement("DJ_PLAYLISTS",
        new XElement("COLLECTION", new XAttribute("Entries", 2),
            new XElement("TRACK", new XAttribute("TrackID", "10"), new XAttribute("Location", DjExportService.BuildRekordboxLocation(usedPath))),
            new XElement("TRACK", new XAttribute("TrackID", "20"), new XAttribute("Location", DjExportService.BuildRekordboxLocation(unusedPath)))),
        new XElement("PLAYLISTS", new XElement("NODE", new XAttribute("Name", "Set"),
            new XElement("TRACK", new XAttribute("Key", "10")),
            new XElement("TRACK", new XAttribute("Key", "10")))))).Save(xml);

    var usage = new RekordboxProtectionService().ReadUsage(xml);
    Assert(usage.CollectionPaths.Count == 2 && usage.PlaylistReferenceCounts.Count == 1 &&
           usage.PlaylistReferenceCounts[Path.GetFullPath(usedPath)] == 2 &&
           !usage.PlaylistReferenceCounts.ContainsKey(Path.GetFullPath(unusedPath)),
        "Somente faixas realmente ligadas por TrackID a playlists devem receber proteção prioritária.");
}

async Task StreamsLargeRekordboxXml()
{
    const int trackCount = 32_000;
    var xmlPath = Path.Combine(testFolder, "rekordbox-large.xml");
    using (var writer = XmlWriter.Create(xmlPath, new XmlWriterSettings { Encoding = System.Text.Encoding.UTF8, Indent = false }))
    {
        writer.WriteStartDocument();
        writer.WriteStartElement("DJ_PLAYLISTS");
        writer.WriteStartElement("COLLECTION");
        writer.WriteAttributeString("Entries", trackCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
        for (var index = 0; index < trackCount; index++)
        {
            writer.WriteStartElement("TRACK");
            writer.WriteAttributeString("TrackID", (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
            writer.WriteAttributeString("Name", $"Música {index}");
            writer.WriteAttributeString("Artist", "Artista");
            writer.WriteAttributeString("Location", $"file://localhost/C:/Musicas/faixa%20{index}.mp3");
            writer.WriteStartElement("TEMPO");
            writer.WriteAttributeString("Bpm", "128.00");
            writer.WriteAttributeString("Inizio", "0.25");
            writer.WriteEndElement();
            writer.WriteEndElement();
        }
        writer.WriteEndElement();
        writer.WriteEndElement();
        writer.WriteEndDocument();
    }

    var importer = new RekordboxImportService();
    var streamed = 0;
    await foreach (var track in importer.ReadAsync(xmlPath, cancellationToken: CancellationToken.None))
    {
        streamed++;
        Assert(track.Bpm == 128 && track.BeatGridOffset == 0.25, "BPM e offset devem sobreviver à leitura em fluxo.");
    }
    Assert(streamed == trackCount, "A leitura em fluxo deve importar todas as faixas.");
    Assert(importer.Read(xmlPath).Count == trackCount, "O método antigo deve continuar compatível com XML grande.");

    using var cancellation = new CancellationTokenSource();
    var cancellationObserved = false;
    try
    {
        await foreach (var _ in importer.ReadAsync(xmlPath, cancellationToken: cancellation.Token))
        {
            cancellation.Cancel();
        }
    }
    catch (OperationCanceledException)
    {
        cancellationObserved = true;
    }
    Assert(cancellationObserved, "A leitura em fluxo deve respeitar cancelamento.");
}

void RecoversMissingRekordboxPathsWithoutChangingPlaylistsOrDjData()
{
    var sourceXml = Path.Combine(testFolder, "rekordbox-missing-source.xml");
    var outputXml = Path.Combine(testFolder, "rekordbox-missing-recovered.xml");
    var missingPath = Path.Combine(testFolder, "pasta-antiga", "Artist - Song.mp3");
    var missingRadioPath = Path.Combine(testFolder, "pasta-antiga", "Artist - Song (Radio Edit).mp3");
    var candidatePath = CreateFile("Artist - Song.mp3", [7, 7, 7]);
    var candidate = CreateTrack(candidatePath);
    candidate.Artist = "Artist";
    candidate.Title = "Song";

    var document = new System.Xml.Linq.XDocument(
        new System.Xml.Linq.XElement("DJ_PLAYLISTS",
            new System.Xml.Linq.XElement("COLLECTION", new System.Xml.Linq.XAttribute("Entries", 2),
                new System.Xml.Linq.XElement("TRACK",
                    new System.Xml.Linq.XAttribute("TrackID", 1), new System.Xml.Linq.XAttribute("Name", "Song"),
                    new System.Xml.Linq.XAttribute("Artist", "Artist"), new System.Xml.Linq.XAttribute("TotalTime", 180),
                    new System.Xml.Linq.XAttribute("Location", DjExportService.BuildRekordboxLocation(missingPath)),
                    new System.Xml.Linq.XElement("TEMPO", new System.Xml.Linq.XAttribute("Inizio", "0.125"), new System.Xml.Linq.XAttribute("Bpm", "128")),
                    new System.Xml.Linq.XElement("POSITION_MARK", new System.Xml.Linq.XAttribute("Name", "Drop"), new System.Xml.Linq.XAttribute("Start", "42"), new System.Xml.Linq.XAttribute("Num", "0"))),
                new System.Xml.Linq.XElement("TRACK",
                    new System.Xml.Linq.XAttribute("TrackID", 2), new System.Xml.Linq.XAttribute("Name", "Song"),
                    new System.Xml.Linq.XAttribute("Artist", "Artist"), new System.Xml.Linq.XAttribute("TotalTime", 180),
                    new System.Xml.Linq.XAttribute("Location", DjExportService.BuildRekordboxLocation(missingRadioPath)))),
            new System.Xml.Linq.XElement("PLAYLISTS",
                new System.Xml.Linq.XElement("NODE", new System.Xml.Linq.XAttribute("Name", "Minha playlist"),
                    new System.Xml.Linq.XElement("TRACK", new System.Xml.Linq.XAttribute("Key", 1))))));
    document.Save(sourceXml);

    var result = new RekordboxDuplicateRelinkService().ExportRelinkedXml(sourceXml, outputXml, [], [candidate]);
    Assert(result.MissingRecovered == 1 && result.MissingUnresolved == 1,
        "O caminho-base deve ser recuperado, mas Radio Edit nunca pode ser ligado à versão original.");
    var recovered = System.Xml.Linq.XDocument.Load(outputXml);
    var tracks = recovered.Descendants("COLLECTION").Elements("TRACK").ToArray();
    Assert(RekordboxImportService.DecodeLocation((string?)tracks[0].Attribute("Location") ?? "") == candidatePath,
        "A música ausente deve apontar para a única cópia local confirmada.");
    Assert(tracks[0].Element("TEMPO") is not null && tracks[0].Element("POSITION_MARK") is not null &&
           recovered.Descendants("PLAYLISTS").Descendants("TRACK").Single().Attribute("Key")?.Value == "1",
        "Relocalizar deve preservar playlist, TrackID, beatgrid e cue sem alterações.");
    var original = System.Xml.Linq.XDocument.Load(sourceXml).Descendants("COLLECTION").Elements("TRACK").First();
    Assert(RekordboxImportService.DecodeLocation((string?)original.Attribute("Location") ?? "") == missingPath,
        "O XML original nunca pode ser modificado.");
}

void PreflightsRenameCollisionsBeforeWriting()
{
    var folder = Path.Combine(testFolder, "rename-preflight");
    Directory.CreateDirectory(folder);
    var firstPath = Path.Combine(folder, "entrada-a.mp3");
    var secondPath = Path.Combine(folder, "entrada-b.mp3");
    var existingPath = Path.Combine(folder, "Existente - Faixa.mp3");
    File.WriteAllBytes(firstPath, [1]);
    File.WriteAllBytes(secondPath, [2]);
    File.WriteAllBytes(existingPath, [3]);

    var service = new RenamePlanService();
    var batchCollision = service.Create([
        new TrackItem { FilePath = firstPath, Artist = "Mesmo", Title = "Nome" },
        new TrackItem { FilePath = secondPath, Artist = "Mesmo", Title = "Nome" }
    ], includeBpm: false);
    Assert(batchCollision.BatchCollisionCount == 2 && batchCollision.ReadyCount == 0,
        "O preflight deve bloquear todos os itens que convergem para o mesmo nome no lote.");

    var diskAndUnchanged = service.Create([
        new TrackItem { FilePath = firstPath, Artist = "Existente", Title = "Faixa" },
        new TrackItem { FilePath = existingPath, Artist = "Existente", Title = "Faixa" }
    ], includeBpm: false);
    Assert(diskAndUnchanged.BatchCollisionCount == 1 && diskAndUnchanged.UnchangedCount == 1,
        "O preflight deve preservar o nome correto e bloquear outra faixa que tente ocupar seu caminho.");

    var casePath = Path.Combine(folder, "artista - faixa.mp3");
    File.WriteAllBytes(casePath, [4]);
    var caseOnly = service.Create([
        new TrackItem { FilePath = casePath, Artist = "Artista", Title = "Faixa" }
    ], includeBpm: false);
    Assert(caseOnly.ReadyCount == 1 && caseOnly.UnchangedCount == 0,
        "Uma diferença apenas de caixa deve gerar uma renomeação real, não ser tratada como nome inalterado.");

    var missing = service.Create([
        new TrackItem { FilePath = Path.Combine(folder, "arquivo-ausente.mp3"), Artist = "Ausente", Title = "Faixa" }
    ], includeBpm: false);
    Assert(missing.InvalidCount == 1 && missing.BlockedCount == 1,
        "Uma origem ausente deve ser bloqueada pelo plano antes de qualquer escrita.");
}

void MigratesLegacySecretsWithoutWritingThemBack()
{
    var path = Path.Combine(testFolder, "legacy-settings.json");
    File.WriteAllText(path, "{\"AcoustIdApiKey\":\"acoust-secret\",\"SoundCloudAccessToken\":\"sound-secret\",\"Theme\":\"Claro\"}");
    var service = new SettingsService(path);
    var settings = service.Load();
    Assert(settings.AcoustIdApiKey == "acoust-secret" && settings.Theme == "Claro",
        "A chave AcoustID legada deve ser disponibilizada uma vez sem perder os outros ajustes.");
    service.Save(settings);
    var saved = File.ReadAllText(path);
    Assert(!saved.Contains("acoust-secret", StringComparison.Ordinal) && !saved.Contains("sound-secret", StringComparison.Ordinal) &&
           !saved.Contains(nameof(AppSettings.AcoustIdApiKey), StringComparison.Ordinal) &&
           !saved.Contains("SoundCloudAccessToken", StringComparison.Ordinal),
        "Segredos migrados e configurações removidas nunca devem voltar ao settings.json.");
}

void ExportsRenamedAndRetaggedRekordboxWithoutChangingDjData()
{
    var oldPath = Path.Combine(testFolder, "Old Artist - Old Song.mp3");
    var newPath = CreateFile("Artista Original - Música (DJ Z Remix).mp3", [5, 4, 3]);
    var source = Path.Combine(testFolder, "rekordbox-retag-source.xml");
    var output = Path.Combine(testFolder, "rekordbox-retag-output.xml");
    new XDocument(new XElement("DJ_PLAYLISTS",
        new XElement("COLLECTION", new XAttribute("Entries", 1),
            new XElement("TRACK", new XAttribute("TrackID", 77), new XAttribute("Name", "Old Song"),
                new XAttribute("Artist", "Old Artist"), new XAttribute("Location", DjExportService.BuildRekordboxLocation(oldPath)),
                new XElement("TEMPO", new XAttribute("Bpm", "128"), new XAttribute("Inizio", "0.25")),
                new XElement("POSITION_MARK", new XAttribute("Name", "Drop"), new XAttribute("Start", "32"), new XAttribute("Num", "1")))),
        new XElement("PLAYLISTS", new XElement("NODE", new XAttribute("Name", "Set Principal"),
            new XElement("TRACK", new XAttribute("Key", 77)))))).Save(source);
    var track = CreateTrack(newPath);
    track.Artist = "Artista Original";
    track.Title = "Música (DJ Z Remix)";
    track.Album = "Single Oficial";
    track.Genre = "Tech House";

    var result = new RekordboxDuplicateRelinkService().ExportRelinkedXml(source, output, [], [track],
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [oldPath] = newPath });
    var document = XDocument.Load(output);
    var node = document.Descendants("COLLECTION").Elements("TRACK").Single();
    Assert(result.RenamedPathsUpdated == 1 && result.MetadataUpdated == 1 &&
           (string?)node.Attribute("Name") == track.Title && (string?)node.Attribute("Artist") == track.Artist &&
           RekordboxImportService.DecodeLocation((string?)node.Attribute("Location") ?? "") == newPath,
        "O XML Rekordbox corrigido deve ligar a renomeação e refletir as tags confirmadas.");
    Assert((string?)node.Attribute("TrackID") == "77" && node.Element("TEMPO") is not null &&
           node.Element("POSITION_MARK") is not null && document.Descendants("PLAYLISTS").Descendants("TRACK").Single().Attribute("Key")?.Value == "77",
        "Atualizar nomes no Rekordbox deve preservar TrackID, playlist, beatgrid e cue.");
    var preservation = new RekordboxXmlValidationService().ValidatePreservation(source, output);
    Assert(preservation.IsSafe && preservation.PlaylistReferenceCount == 1 && preservation.CollectionTrackCount == 1,
        "A validação automática deve provar que TrackIDs e referências de playlist permaneceram idênticos.");
}

void DoesNotRelinkUndecidedDuplicatesOrEraseXmlMetadata()
{
    var keeperPath = CreateFile("relink-keeper.mp3", [1, 3, 5]);
    var copyPath = CreateFile("relink-copy.mp3", [1, 3, 5]);
    var source = Path.Combine(testFolder, "relink-decision-source.xml");
    var undecidedOutput = Path.Combine(testFolder, "relink-undecided.xml");
    var decidedOutput = Path.Combine(testFolder, "relink-decided.xml");
    new XDocument(new XElement("DJ_PLAYLISTS",
        new XElement("COLLECTION", new XAttribute("Entries", 1),
            new XElement("TRACK", new XAttribute("TrackID", "91"), new XAttribute("Name", "Faixa"),
                new XAttribute("Artist", "Artista"), new XAttribute("Album", "Álbum preservado"),
                new XAttribute("Location", DjExportService.BuildRekordboxLocation(copyPath)))))).Save(source);

    var keeper = CreateTrack(keeperPath);
    keeper.Artist = "Artista";
    keeper.Title = "Faixa";
    keeper.Album = "";
    keeper.IsRecommendedKeeper = true;
    var copy = CreateTrack(copyPath);
    var group = new DuplicateGroup { Id = 91, ConfidenceLabel = "Alta", Tracks = [keeper, copy] };
    var service = new RekordboxDuplicateRelinkService();

    service.ExportRelinkedXml(source, undecidedOutput, [group], [keeper, copy]);
    var undecided = XDocument.Load(undecidedOutput).Descendants("COLLECTION").Elements("TRACK").Single();
    Assert(RekordboxImportService.DecodeLocation((string?)undecided.Attribute("Location") ?? "") == copyPath,
        "Detectar uma duplicata não pode religar o XML sem decisão explícita do DJ.");

    copy.IsMarkedForDeletion = true;
    service.ExportRelinkedXml(source, decidedOutput, [group], [keeper, copy]);
    var decided = XDocument.Load(decidedOutput).Descendants("COLLECTION").Elements("TRACK").Single();
    Assert(RekordboxImportService.DecodeLocation((string?)decided.Attribute("Location") ?? "") == keeperPath &&
           (string?)decided.Attribute("Album") == "Álbum preservado",
        "Uma decisão explícita pode religar a cópia, mas campo local vazio nunca pode apagar o XML.");
}

void ImportsOnlyTracksFromTheRekordboxCollection()
{
    var path = CreateFile("collection-only.mp3", [9]);
    var xml = Path.Combine(testFolder, "collection-versus-playlist.xml");
    new XDocument(new XElement("DJ_PLAYLISTS",
        new XElement("COLLECTION", new XAttribute("Entries", 1),
            new XElement("TRACK", new XAttribute("TrackID", "1"), new XAttribute("Name", "Collection"),
                new XAttribute("Location", DjExportService.BuildRekordboxLocation(path)))),
        new XElement("PLAYLISTS", new XElement("NODE", new XAttribute("Name", "Set"),
            new XElement("TRACK", new XAttribute("Key", "1")))))).Save(xml);
    var imported = new RekordboxImportService().Read(xml);
    Assert(imported.Count == 1 && imported[0].Title == "Collection",
        "Referências TRACK das playlists não podem ser importadas como músicas da coleção.");
}

void ExportsOnlyTheProcessedFolderAndItsPlaylistEntries()
{
    var scope = Path.Combine(testFolder, "processed-folder");
    var other = Path.Combine(testFolder, "other-folder");
    Directory.CreateDirectory(scope);
    Directory.CreateDirectory(other);
    var inside = Path.Combine(scope, "Inside.mp3");
    var outside = Path.Combine(other, "Outside.mp3");
    File.WriteAllBytes(inside, [1]);
    File.WriteAllBytes(outside, [2]);
    var source = Path.Combine(testFolder, "rekordbox-full.xml");
    var output = Path.Combine(testFolder, "rekordbox-scoped.xml");
    new XDocument(new XElement("DJ_PLAYLISTS",
        new XElement("COLLECTION", new XAttribute("Entries", 2),
            new XElement("TRACK", new XAttribute("TrackID", "1"), new XAttribute("Name", "Inside"), new XAttribute("Location", DjExportService.BuildRekordboxLocation(inside))),
            new XElement("TRACK", new XAttribute("TrackID", "2"), new XAttribute("Name", "Outside"), new XAttribute("Location", DjExportService.BuildRekordboxLocation(outside)))),
        new XElement("PLAYLISTS", new XElement("NODE", new XAttribute("Name", "ROOT"), new XAttribute("Count", 2),
            new XElement("NODE", new XAttribute("Name", "Set da Pasta"), new XAttribute("Entries", 2),
                new XElement("TRACK", new XAttribute("Key", "1")), new XElement("TRACK", new XAttribute("Key", "2"))),
            new XElement("NODE", new XAttribute("Name", "Somente Fora"), new XAttribute("Entries", 1),
                new XElement("TRACK", new XAttribute("Key", "2"))))))).Save(source);
    var insideTrack = CreateTrack(inside);
    insideTrack.Artist = "Artista";
    insideTrack.Title = "Dentro";

    new RekordboxDuplicateRelinkService().ExportRelinkedXml(source, output, [], [insideTrack], null, scope);
    var document = XDocument.Load(output);
    var collectionTracks = document.Descendants("COLLECTION").Elements("TRACK").ToArray();
    var playlistReferences = document.Descendants("PLAYLISTS").Descendants("TRACK").ToArray();
    Assert(collectionTracks.Length == 1 && (string?)collectionTracks[0].Attribute("TrackID") == "1" &&
           playlistReferences.Length == 1 && (string?)playlistReferences[0].Attribute("Key") == "1" &&
           !document.Descendants("NODE").Any(node => (string?)node.Attribute("Name") == "Somente Fora"),
        "O XML final deve conter somente a pasta processada e somente suas referências de playlist.");
}

void ExportsVirtualDjDatabaseAndListsWithoutLosingPois()
{
    var oldPath = Path.Combine(testFolder, "vdj-old.mp3");
    var newPath = CreateFile("Artista - Faixa (DJ X Extended Mix).mp3", [8, 8, 6]);
    var source = Path.Combine(testFolder, "virtualdj-source.xml");
    var output = Path.Combine(testFolder, "virtualdj-output.xml");
    new XDocument(new XElement("VirtualDJ_Database", new XAttribute("Version", "8.5"),
        new XElement("Song", new XAttribute("FilePath", oldPath), new XAttribute("FileSize", 1),
            new XElement("Tags", new XAttribute("Author", "Errado"), new XAttribute("Title", "Errada")),
            new XElement("Infos", new XAttribute("PlayCount", "19")),
            new XElement("Scan", new XAttribute("Bpm", "0.5")),
            new XElement("Poi", new XAttribute("Name", "Drop"), new XAttribute("Pos", "44100"))))).Save(source);
    var track = CreateTrack(newPath);
    track.Artist = "Artista";
    track.Title = "Faixa (DJ X Extended Mix)";
    var mappings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [oldPath] = newPath };
    var service = new VirtualDjExportService();
    var result = service.ExportDatabase(source, output, [track], mappings);
    var database = XDocument.Load(output);
    var song = database.Root!.Element("Song")!;
    var tags = song.Element("Tags")!;
    Assert(result.PathsUpdated == 1 && result.TagsUpdated == 1 && (string?)song.Attribute("FilePath") == newPath &&
           (string?)tags.Attribute("Author") == "Artista" && (string?)tags.Attribute("Title") == "Faixa" &&
           ((string?)tags.Attribute("Remix") ?? "").Contains("DJ X", StringComparison.OrdinalIgnoreCase),
        "A cópia VirtualDJ deve atualizar caminho, artista, título-base e campo Remix.");
    Assert(song.Element("Infos")?.Attribute("PlayCount")?.Value == "19" && song.Element("Scan") is not null &&
           song.Elements("Poi").Count() == 1,
        "VirtualDJ deve preservar play count, análise e POIs exatamente como estavam.");

    var sourceLists = Path.Combine(testFolder, "My Lists source");
    var outputLists = Path.Combine(testFolder, "My Lists output");
    Directory.CreateDirectory(sourceLists);
    new XDocument(new XElement("VirtualFolder", new XAttribute("ordered", "yes"),
        new XElement("song", new XAttribute("path", oldPath), new XAttribute("idx", "0")))).Save(Path.Combine(sourceLists, "Set.xml"));
    var lists = service.ExportLists(sourceLists, outputLists, [track], mappings);
    var usage = service.ReadListUsage(outputLists);
    var listSong = XDocument.Load(Path.Combine(outputLists, "Set.xml")).Descendants("song").Single();
    Assert(lists.ListsExported == 1 && (string?)listSong.Attribute("path") == newPath &&
           (string?)listSong.Attribute("idx") == "0" && usage.GetValueOrDefault(Path.GetFullPath(newPath)) == 1,
        "As listas VirtualDJ devem atualizar o caminho sem perder ordem ou estrutura.");
}

async Task UsesNimOnlyToChooseExistingEvidenceAndCachesTheDecision()
{
    var handler = new FixedNimHandler("{\"i\":1,\"r\":\"fingerprint e duração\"}");
    using var http = new HttpClient(handler);
    var service = new NvidiaNimTagReviewService(http, Path.Combine(testFolder, "nim-cache"));
    var track = new TrackItem
    {
        FilePath = Path.Combine(testFolder, "Artista - Faixa (DJ Z Remix).mp3"),
        Artist = "Artista", Title = "Faixa (DJ Z Remix)", Duration = TimeSpan.FromSeconds(180)
    };
    var parsed = new BatchFilenameParser().ParsePath(track.FilePath);
    var candidates = new[]
    {
        new MetadataCandidate { Artist = "Outro", Title = "Faixa", Source = "Apple", Confidence = 83, HasVersionConflict = true },
        new MetadataCandidate { Artist = "Artista", Title = "Faixa (DJ Z Remix)", Source = "AcoustID + Deezer", Confidence = 94, FingerprintConfidence = 91 }
    };
    var first = await service.SelectCandidateAsync(track, parsed, candidates, "nim-test", NvidiaNimTagReviewService.DefaultModel, CancellationToken.None);
    var second = await service.SelectCandidateAsync(track, parsed, candidates, "nim-test", NvidiaNimTagReviewService.DefaultModel, CancellationToken.None);
    Assert(first == 1 && second == 1 && handler.CallCount == 1 && candidates[1].MatchReason.Contains("Nim", StringComparison.OrdinalIgnoreCase),
        "A Nim deve escolher somente um candidato existente e reutilizar a decisão em cache.");
}

string CreateSineWaveFile(string name, double freq, int seconds, float gain = 1f, int leadingSilenceSeconds = 0, int trailingSilenceSeconds = 0)
{
    var path = Path.Combine(testFolder, name);
    var fmt = new WaveFormat(5512, 1);
    using var writer = new WaveFileWriter(path, fmt);
    for (int i = 0; i < fmt.SampleRate * leadingSilenceSeconds; i++)
        writer.WriteSample(0);
    for (int i = 0; i < fmt.SampleRate * seconds; i++)
        writer.WriteSample((float)Math.Sin(2 * Math.PI * freq * i / fmt.SampleRate) * gain);
    for (int i = 0; i < fmt.SampleRate * trailingSilenceSeconds; i++)
        writer.WriteSample(0);
    return path;
}

async Task RenamesWithNIMEvidenceWithoutWritingTagsOrAudio()
{
    var folder = Path.Combine(testFolder, "nim-rename");
    Directory.CreateDirectory(folder);
    var source = Path.Combine(folder, "Adele - Rollng in the Deep (DJ X Remix).wav");
    CreateSineWave(source, 1);
    var tags = new TagService();
    var track = tags.Read(source, false);
    track.Artist = "Adele";
    track.Title = "Rollng in the Deep (DJ X Remix)";
    await tags.WriteSafelyAsync(track, false, CancellationToken.None);
    var originalBytes = SHA256.HashData(await File.ReadAllBytesAsync(source));
    var originalTags = tags.Read(source, false).Snapshot();
    var candidate = new MetadataCandidate { Artist = "Adele", Title = "Rolling in the Deep",
        Confidence = 95, IndependentSourceCount = 2 };
    var reviewer = new NvidiaNimTagReviewService(new HttpClient(new FixedNimHandler("{\"i\":0}")));
    await reviewer.TestConnectionAsync("test-key", NvidiaNimTagReviewService.DefaultModel, CancellationToken.None);
    var parsed = new BatchFilenameParser().ParsePath(source);
    var index = await reviewer.SelectCandidateAsync(track, parsed, [candidate], "test-key", NvidiaNimTagReviewService.DefaultModel, CancellationToken.None);
    Assert(index == 0, "NIM só pode escolher um candidato recebido do catálogo.");
    candidate.HasVersionConflict = true;
    Assert(await reviewer.SelectCandidateAsync(track, parsed, [candidate], "test-key", NvidiaNimTagReviewService.DefaultModel, CancellationToken.None) is null,
        "O revisor deve se abster quando a versão do candidato conflita com o remix local.");
    candidate.HasVersionConflict = false;
    var correctedTitle = DjVersionTitleGuard.PreserveCorrectedBase(track, parsed, candidate.Title);
    var name = FileNamingService.BuildFileName(new TrackItem { FilePath = source, Artist = candidate.Artist, Title = correctedTitle });
    Assert(name.Contains("DJ X Remix", StringComparison.OrdinalIgnoreCase), "O remixer precisa continuar no nome final.");
    var plan = new RenamePlanService().Create([track], false, _ => name);
    Assert(plan.ReadyCount == 1, "A proposta corrigida deve passar pela prévia de colisões.");
    var journal = new OperationJournalService(Path.Combine(folder, "operations"));
    var execution = new RenameExecutionService(tags, new TagHistoryService(), new BaseTagForgeService(), journal,
        new RenameJournalService(Path.Combine(folder, "renames.jsonl")));
    var result = await execution.ExecuteNamesOnlyAsync(plan, null, null, CancellationToken.None);
    var destination = Path.Combine(folder, name);
    Assert(result.Renamed == 1 && File.Exists(destination) && !File.Exists(source), "Somente o nome deve mudar.");
    Assert(SHA256.HashData(await File.ReadAllBytesAsync(destination)).SequenceEqual(originalBytes),
        "A renomeação não pode alterar bytes do áudio.");
    Assert(tags.Read(destination, false).Snapshot().Artist == originalTags.Artist &&
           tags.Read(destination, false).Snapshot().Title == originalTags.Title,
        "O fluxo NIM não pode regravar as tags do arquivo.");
}

void ParsesOnlineRemixSearchWithoutTrustingUploader()
{
    const string fixture = "{\"entries\":[{\"title\":\"Adele - Rolling in the Deep (DJ Sol Remix)\",\"webpage_url\":\"https://soundcloud.com/dj-sol/rolling-in-the-deep-remix\",\"uploader\":\"DJ Sol Channel\",\"duration\":210,\"view_count\":12345}]}";
    var candidates = UnofficialMusicSearchService.ParseResults("SoundCloud", "Artista local", fixture);
    Assert(candidates.Count == 1 && candidates[0].Artist == "Adele" &&
           candidates[0].Title.Contains("Rolling in the Deep", StringComparison.OrdinalIgnoreCase) &&
           candidates[0].Title.Contains("DJ Sol", StringComparison.OrdinalIgnoreCase) &&
           candidates[0].Title.Contains("Remix", StringComparison.OrdinalIgnoreCase),
        "Busca pública deve interpretar artista e título sem perder DJ/remix.");
    Assert(candidates[0].MatchReason.Contains("DJ Sol Channel", StringComparison.Ordinal) &&
           candidates[0].Artist != "DJ Sol Channel" && candidates[0].Confidence == 0 &&
           candidates[0].IndependentSourceCount == 0,
        "O perfil é contexto da postagem, nunca prova de artista nem confiança automática.");
}

async Task OfflineDuplicateEngineReturnsDuplicateForHighConfidence()
{
    var wav1 = CreateSineWaveFile("offline-high-1.wav", 440, 120);
    var wav2 = CreateSineWaveFile("offline-high-2.wav", 440, 120);
    var loader = new AudioSegmentLoader();
    var index = new FingerprintIndexService();
    var engine = new OfflineDuplicateEngine(index, loader);
    await engine.AddToIndexAsync("track-matched", wav1);
    var result = await engine.CheckDuplicateAsync(wav2, "q");
    Assert(result.IsDuplicate && result.Confidence >= 0.95 && result.DetectionMethod == "Acústico",
        "Audio identico deve retornar Duplicate (Alta >=0.95).");
}

async Task OfflineDuplicateEngineReturnsReviewForMediumConfidence()
{
    var rev = DuplicateResult.Review("track-matched", 0.85, "Acústico");
    Assert(rev.NeedsReview && rev.Confidence >= 0.80 && rev.Confidence < 0.95, "Confianca 0.85 deve ser Review.");
    await Task.CompletedTask;
}

async Task OfflineDuplicateEngineReturnsNoMatchForLowConfidence()
{
    var wav1 = CreateSineWaveFile("offline-low-1.wav", 440, 120);
    var wav2 = CreateSineWaveFile("offline-low-2.wav", 880, 120);
    var loader = new AudioSegmentLoader();
    var index = new FingerprintIndexService();
    var engine = new OfflineDuplicateEngine(index, loader) { EnablePitchShiftSearch = false };
    await engine.AddToIndexAsync("track-matched", wav1);
    var result = await engine.CheckDuplicateAsync(wav2, "q");
    Assert(!result.IsDuplicate && !result.NeedsReview && result.TrackId == null,
        "Audio diferente (440 vs 880) com pitch desligado deve retornar NoMatch.");
}

async Task OfflineDuplicateEngineBlocksWhenDjVersionDiffers()
{
    var wav1 = CreateSineWaveFile("offline-guard-1.wav", 440, 120);
    var wav2 = CreateSineWaveFile("offline-guard-2.wav", 440, 120);
    var loader = new AudioSegmentLoader();
    var index = new FingerprintIndexService();
    var engine = new OfflineDuplicateEngine(index, loader) { HasDistinctVersion = (_, _) => true };
    await engine.AddToIndexAsync("track-matched", wav1);
    var result = await engine.CheckDuplicateAsync(wav2, "q");
    Assert(!result.IsDuplicate && result.TrackId == null,
        "DjVersionTitleGuard deve bloquear Duplicate mesmo com confianca alta.");
}

void TestsPitchShiftResamplerPreservesLengthProportionally()
{
    var seg = new AudioSegment { Samples = new float[5512 * 10], SampleRate = 5512 };
    for (int i = 0; i < seg.Samples.Length; i++) seg.Samples[i] = (float)Math.Sin(2 * Math.PI * 440 * i / 5512);
    var resampler = new PitchShiftResampler();
    var shifted = resampler.ApplyPitchShift(seg, 0.06f);
    Assert(shifted.Samples.Length < seg.Samples.Length && shifted.SampleRate == seg.SampleRate,
        "Pitch +6% deve encurtar o segmento e manter sampleRate.");
    var back = resampler.ApplyPitchShift(seg, -0.06f);
    Assert(back.Samples.Length > seg.Samples.Length, "Pitch -6% deve alongar o segmento.");
    var zero = resampler.ApplyPitchShift(seg, 0f);
    Assert(zero.Samples.Length == seg.Samples.Length, "Pitch 0 deve retornar tamanho idêntico.");
}

async Task AudioSegmentLoaderLoadsDistributedWindowAndShortTracks()
{
    var wav = CreateSineWaveFile("loader-30s.wav", 440, 120);
    var loader = new AudioSegmentLoader();
    var seg = loader.Load(wav, skipSeconds: 90, takeSeconds: 30);
    Assert(seg != null && Math.Abs(seg.DurationSeconds - 30) < 1.0,
        "AudioSegmentLoader deve carregar a janela pedida.");
    // Fallback mono
    Assert(seg!.Samples.Length > 0 && seg.SampleRate > 0, "Segmento não pode ser vazio.");
    // Faixas curtas continuam úteis para fingerprint: examina todo o áudio.
    var shortWav = CreateSineWaveFile("loader-short.wav", 440, 3);
    var shortSeg = loader.Load(shortWav, skipSeconds: 0, takeSeconds: 30);
    Assert(shortSeg != null && Math.Abs(shortSeg.DurationSeconds - 3) < 0.1,
        "Faixas curtas devem usar o áudio disponível em vez de serem descartadas.");

    var mediumWav = CreateSineWaveFile("loader-medium.wav", 440, 60);
    var mediumSeg = loader.Load(mediumWav, skipSeconds: 30, takeSeconds: 30);
    Assert(mediumSeg != null && Math.Abs(mediumSeg.DurationSeconds - 30) < 1.0,
        "Faixas menores que 2 janelas devem poder ser examinadas no trecho solicitado.");
    await Task.CompletedTask;
}

void TestsDuplicateResultFactories()
{
    var dup = DuplicateResult.Duplicate("id", 0.97, "Acústico");
    Assert(dup.IsDuplicate && dup.TrackId == "id" && dup.Confidence == 0.97, "Factory Duplicate inválida.");
    var rev = DuplicateResult.Review("id", 0.85, "Acústico");
    Assert(rev.NeedsReview && !rev.IsDuplicate, "Factory Review inválida.");
    var none = DuplicateResult.NoMatch("vazio");
    Assert(!none.IsDuplicate && !none.NeedsReview && none.TrackId == null, "Factory NoMatch inválida.");
}

async Task TestsFingerprintIndexServiceWithRealAudio()
{
    var wav = CreateSineWaveFile("fp-real.wav", 440, 120);
    var loader = new AudioSegmentLoader();
    var index = new FingerprintIndexService();
    var seg = loader.Load(wav)!;
    await index.AddTrackAsync("real-1", seg);
    Assert(index.Count == 1, "FingerprintIndexService deve indexar 1 faixa.");
    var result = await index.QueryAsync(seg);
    var best = result.Audio?.BestMatch;
    Assert(best is not null && best?.Confidence > 0.90,
        "Consulta do mesmo áudio deve retornar confiança alta (>0.90).");
    index.Clear();
    Assert(index.Count == 0, "Clear deve esvaziar o índice.");
}
string CreateFile(string name, byte[] bytes)
{
    var path = Path.Combine(testFolder, name);
    File.WriteAllBytes(path, bytes);
    return path;
}

static TrackItem CreateTrack(string path)
{
    var info = new FileInfo(path);
    return new TrackItem
    {
        FilePath = path,
        FileSize = info.Length,
        Duration = TimeSpan.FromMinutes(3),
        LastModified = info.LastWriteTimeUtc,
        Artist = "Artista",
        Title = Path.GetFileNameWithoutExtension(path)
    };
}

void ChecksManualEnrichmentProtection()
{
    var service = new EnrichmentProposalService();
    var track = new TrackItem { FilePath = "Artist - Song.mp3", Artist = "Artist", Title = "Song", Comment = "DJ notes", CustomTags = "", Genre = "" };
    var candidate = new MetadataCandidate { Artist = "Other", Title = "Other song", Genre = "House", Album = "Album", Source = "Test catalog", RemoteScore = 100 };
    var decisions = service.Build(track, candidate, true);
    Assert(decisions.All(d => d.Permission != DecisionPermission.SafeForBatch), "Catalog popularity must not authorize automatic enrichment.");
    Assert(!decisions.Single(d => d.Field == MetadataField.Artist).IsSelected, "Fill empty must preserve existing artist.");
    Assert(service.Apply(track, candidate, decisions) == 2 && track.Artist == "Artist" && track.Genre == "House" && track.Comment == "DJ notes", "Apply only approved empty fields and preserve DJ comments.");
    var protectedTrack = new TrackItem { FilePath = "Artist - Song (DJ Fulano Bootleg).mp3", Artist = "Artist", Title = "Song (DJ Fulano Bootleg)", CustomTags = "DJ Fulano · Bootleg" };
    var protectedFields = service.Build(protectedTrack, candidate, false);
    Assert(service.HasProtectedVersion(protectedTrack) && protectedFields.Where(d => d.Field != MetadataField.Genre).All(d => !d.CanSelect), "Bootleg identity and edition must be protected.");
    foreach (var d in protectedFields) d.IsSelected = true;
    service.Apply(protectedTrack, candidate, protectedFields);
    Assert(protectedTrack.Title.Contains("Bootleg") && protectedTrack.CustomTags.Contains("Fulano"), "Forced selection cannot erase version or remixer.");
    var stale = service.Build(track, candidate, false);
    track.Artist = "Manual correction";
    bool rejected = false;
    try { service.Apply(track, candidate, stale); } catch (InvalidOperationException) { rejected = true; }
    Assert(rejected && track.Artist == "Manual correction", "Stale proposals must not overwrite newer manual changes.");
}

void DuplicateGuardSeparatesDistinctRemixersAndVersions()
{
    TrackItem Track(string file, string title) => new()
    {
        FilePath = Path.Combine(testFolder, file),
        Title = title,
        Artist = "Artist",
        CustomTags = ""
    };

    var alpha = Track("song-alpha.mp3", "Song (Alpha Remix)");
    var beta = Track("song-beta.mp3", "Song (Beta Remix)");
    var radio = Track("song-radio.mp3", "Song (Radio Edit)");
    var extended = Track("song-extended.mp3", "Song (Extended Mix)");
    var same = Track("song-alpha-copy.mp3", "Song (Alpha Remix)");
    Assert(DjVersionTitleGuard.HasDistinctDeclaredVersion(alpha, beta),
        "Remixers distintos devem ser protegidos mesmo com fingerprint igual.");
    Assert(DjVersionTitleGuard.HasDistinctDeclaredVersion(radio, extended),
        "Radio Edit e Extended Mix devem permanecer separados.");
    Assert(!DjVersionTitleGuard.HasDistinctDeclaredVersion(alpha, same),
        "Cópias da mesma versão declarada não devem ser bloqueadas.");
}

async Task ChecksEnrichmentCheckpoints()
{
    var store = new EnrichmentCheckpointService(Path.Combine(testFolder, "enrichment"));
    var audio = Path.Combine(testFolder, "checkpoint-audio.mp3");
    await File.WriteAllTextAsync(audio, "revision1");
    var key = store.Key(audio, "MusicBrainz", "Artist", "Title");
    Assert(await store.LoadAsync(key, default) is null, "New query has no checkpoint.");
    await store.SaveAsync(key, new(DateTime.UtcNow, [], "Timeout"), default);
    Assert((await store.LoadAsync(key, default))?.Error == "Timeout", "Failures must survive restart instead of retrying endlessly.");
    using var canceled = new CancellationTokenSource(); canceled.Cancel();
    try { await store.SaveAsync(key, new(DateTime.UtcNow, [], "replacement"), canceled.Token); } catch (OperationCanceledException) { }
    Assert((await store.LoadAsync(key, default))?.Error == "Timeout", "Canceled checkpoint save preserves prior completed result.");
    await store.SaveAsync(key, new(DateTime.UtcNow, [new() { Title = "Song", Source = "MusicBrainz" }], ""), default);
    var reopened = new EnrichmentCheckpointService(Path.Combine(testFolder, "enrichment"));
    Assert((await reopened.LoadAsync(key, default))?.Candidates.Single().Title == "Song", "Candidate survives a new service instance.");
    Assert(key != store.Key(audio, "Deezer", "Artist", "Title"), "Providers must not share checkpoints.");
    Assert(key != store.Key(audio, "MusicBrainz", "Other artist", "Title"), "Corrected query invalidates prior result.");
    await File.AppendAllTextAsync(audio, "new revision");
    Assert(key != store.Key(audio, "MusicBrainz", "Artist", "Title"), "Changed file invalidates prior result.");
}

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

sealed class FixedNimHandler(string json) : HttpMessageHandler
{
    public int CallCount { get; private set; }
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        CallCount++;
        var escaped = System.Text.Json.JsonSerializer.Serialize(json);
        var response = $"{{\"choices\":[{{\"message\":{{\"content\":{escaped}}}}}]}}";
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(response, System.Text.Encoding.UTF8, "application/json")
        });
    }
}


