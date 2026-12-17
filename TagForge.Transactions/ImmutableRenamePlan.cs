using TagForge.Domain;
namespace TagForge.Transactions;
/// <summary>RenamePlan imutável extraído de Services/Rename* — congelado antes da confirmação. Fase 1 PLANO-MESTRE.</summary>
public sealed record ImmutableRenamePlan(Guid Id, DateTime CreatedUtc, IReadOnlyList<ImmutableRenameItem> Items)
{
    public int ReadyCount => Items.Count(i=>i.State==RenamePlanState.Ready);
    public int BlockedCount => Items.Count(i=>i.IsBlocked);
    public string Summary => $"{ReadyCount} pronto(s) · {BlockedCount} bloqueado(s) de {Items.Count}";
}
public enum RenamePlanState{Ready,Unchanged,DiskCollision,BatchCollision,MissingSource,InvalidDestination}
public sealed record ImmutableRenameItem(string SourcePath,string DestPath,RenamePlanState State,string Reason,bool IsMashupHint)
{
    public bool IsBlocked=>State is not RenamePlanState.Ready and not RenamePlanState.Unchanged;
}
public static class RenamePlanFactory
{
    public static ImmutableRenamePlan Create(IEnumerable<(string source, VersionIdentity id, string ext)> inputs)
    {
        var items=inputs.Select(t=>{
            var src=Path.GetFullPath(t.source); var dst=Path.GetFullPath(Path.Combine(Path.GetDirectoryName(src)??"",VersionRenderer.RenderFileName(t.id,t.ext)));
            if(!File.Exists(src)) return new ImmutableRenameItem(src,dst,RenamePlanState.MissingSource,"origem não existe",false);
            if(string.Equals(src,dst,StringComparison.Ordinal)) return new ImmutableRenameItem(src,dst,RenamePlanState.Unchanged,"já correto",false);
            if(File.Exists(dst)) return new ImmutableRenameItem(src,dst,RenamePlanState.DiskCollision,"colisão no disco",t.id.VersionType==VersionType.Mashup);
            return new ImmutableRenameItem(src,dst,RenamePlanState.Ready,"pronta",false);
        }).ToList();
        var dups=items.GroupBy(i=>i.DestPath,StringComparer.OrdinalIgnoreCase).Where(g=>g.Count()>1).SelectMany(g=>g).ToHashSet();
        items=items.Select(i=>dups.Contains(i)?i with{State=RenamePlanState.BatchCollision,Reason="colisão no lote"}:i).ToList();
        return new ImmutableRenamePlan(Guid.NewGuid(),DateTime.UtcNow,items);
    }
}
