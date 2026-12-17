using CueForge.Models;

namespace CueForge.Services;

public static class DuplicateDecisionService
{
    /// <summary>
    /// Escolhe a melhor cópia de cada grupo. Revisões só entram na marcação em
    /// massa após a interface obter confirmação explícita do DJ.
    /// </summary>
    public static DuplicateDecisionSummary ApplyRecommendedToAll(IEnumerable<DuplicateGroup> groups, bool includeReview = false)
    {
        var safeGroups = 0;
        var reviewGroups = 0;
        var markedCopies = 0;
        DuplicateGroup? firstGroup = null;

        foreach (var group in groups)
        {
            firstGroup ??= group;
            var keeper = group.Keeper;
            var safe = group.CanAutoSelect;
            if (safe) safeGroups++;
            else reviewGroups++;

            foreach (var track in group.Tracks)
            {
                track.IsRecommendedKeeper = ReferenceEquals(track, keeper);
                track.IsMarkedForDeletion = (safe || includeReview) && !track.IsRecommendedKeeper && !track.IsCleanupProtected;
                if (track.IsMarkedForDeletion) markedCopies++;
                track.Status = track.IsRecommendedKeeper
                    ? $"Melhor cópia · manter · grupo {group.Id}"
                    : track.IsCleanupProtected
                        ? $"Protegida · grupo {group.Id}"
                        : safe || includeReview
                            ? $"Excedente selecionada · grupo {group.Id}"
                            : $"Revisar manualmente · grupo {group.Id}";
            }
        }

        return new DuplicateDecisionSummary(safeGroups, reviewGroups, markedCopies, firstGroup?.Keeper);
    }
}

public sealed record DuplicateDecisionSummary(
    int SafeGroups,
    int ReviewGroups,
    int MarkedCopies,
    TrackItem? FirstKeeper);
