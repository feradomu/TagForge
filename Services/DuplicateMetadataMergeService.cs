using CueForge.Models;

namespace CueForge.Services;

/// <summary>
/// Consolida somente lacunas da cópia escolhida. Nenhuma tag, cue ou grade já
/// existente é substituída automaticamente.
/// </summary>
public static class DuplicateMetadataMergeService
{
    public static void FillMissing(TrackItem target, TrackItem source)
    {
        if (string.IsNullOrWhiteSpace(target.Artist)) target.Artist = source.Artist;
        if (string.IsNullOrWhiteSpace(target.Title)) target.Title = source.Title;
        if (string.IsNullOrWhiteSpace(target.Album)) target.Album = source.Album;
        if (string.IsNullOrWhiteSpace(target.AlbumArtist)) target.AlbumArtist = source.AlbumArtist;
        if (string.IsNullOrWhiteSpace(target.Genre)) target.Genre = source.Genre;
        if (string.IsNullOrWhiteSpace(target.Comment)) target.Comment = source.Comment;
        if (string.IsNullOrWhiteSpace(target.Grouping)) target.Grouping = source.Grouping;
        if (string.IsNullOrWhiteSpace(target.Label)) target.Label = source.Label;
        if (string.IsNullOrWhiteSpace(target.Mood)) target.Mood = source.Mood;
        target.CustomTags = DjVersionTitleGuard.MergeCanonicalTags(target.CustomTags, source.CustomTags);
        if (string.IsNullOrWhiteSpace(target.Isrc)) target.Isrc = source.Isrc;
        if (string.IsNullOrWhiteSpace(target.MusicBrainzRecordingId)) target.MusicBrainzRecordingId = source.MusicBrainzRecordingId;
        if (string.IsNullOrWhiteSpace(target.MusicBrainzReleaseId)) target.MusicBrainzReleaseId = source.MusicBrainzReleaseId;
        if (string.IsNullOrWhiteSpace(target.Key)) target.Key = source.Key;
        if (target.Year == 0) target.Year = source.Year;
        if (target.TrackNumber == 0) target.TrackNumber = source.TrackNumber;
        if (target.Bpm <= 0) target.Bpm = source.Bpm;
        if (target.Energy <= 0) target.Energy = source.Energy;
        if (target.Rating == 0) target.Rating = source.Rating;
        if (target.Artwork is null) target.Artwork = source.Artwork;

        foreach (var cue in source.CuePoints.OrderBy(value => value.PositionSeconds))
        {
            var duplicatePosition = target.CuePoints.Any(existing =>
                Math.Abs(existing.PositionSeconds - cue.PositionSeconds) <= .025 &&
                (existing.HotCueSlot == cue.HotCueSlot || existing.HotCueSlot < 0 || cue.HotCueSlot < 0));
            var occupiedHotSlot = cue.HotCueSlot >= 0 && target.CuePoints.Any(existing => existing.HotCueSlot == cue.HotCueSlot);
            if (!duplicatePosition && !occupiedHotSlot) target.CuePoints.Add(cue.Clone());
        }

        if (target.BeatTimes.Count == 0 && source.BeatTimes.Count > 0) target.BeatTimes = source.BeatTimes.ToList();
        if (target.DownbeatTimes.Count == 0 && source.DownbeatTimes.Count > 0) target.DownbeatTimes = source.DownbeatTimes.ToList();
        if (target.GridDecision == GridDecision.Review && source.GridDecision != GridDecision.Review)
        {
            target.GridDecision = source.GridDecision;
            target.GridJuryConfidence = source.GridJuryConfidence;
            target.BeatGridOffset = source.BeatGridOffset;
        }
        if (target.StructureConfidence <= 0 && source.StructureConfidence > 0)
        {
            target.StructureConfidence = source.StructureConfidence;
            target.StructureSummary = source.StructureSummary;
        }
        if (target.AnalysisSource == "Ainda não analisada" && source.AnalysisSource != "Ainda não analisada")
            target.AnalysisSource = source.AnalysisSource;
    }
}
