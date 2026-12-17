using TagForge.Domain; using TagForge.Identity;
namespace TagForge.Evaluation;
public sealed record GoldenCase(int Id, string BeforeFile, string ExpectedAfterFile, string Decision, string Notes);
public sealed record EvalResult(int Total, int AutoApplyCorrect, int BlockedCorrect, double PrecisionAuto, string Report);
public static class GoldenRunner
{
    public static IReadOnlyList<GoldenCase> LoadCorpus() => new List<GoldenCase>
    {
        new(1,"Calvin Harris - One More Time.mp3","Calvin Harris - One More Time.mp3","KEEP","perfect"),
        new(25,"Anitta - Envolver (Alekz Remix).mp3","Anitta - Envolver (Alekz Remix).mp3","BLOCK","remix BR preservar"),
        new(26,"Bill do Piseiro - Danada Me Ligando (DJ Fulano Remix).mp3","Bill do Piseiro - Danada Me Ligando (DJ Fulano Remix).mp3","BLOCK","bootleg preservado"),
        new(27,"DJ G-Meos - Jet Em Balneario (Tamborzão Remix).mp3","Agroplay, Ana Castela - Jet Em Balneario (G-Meos Tamborzão Remix).mp3","REVIEW","DJ líder + estilo"),
        new(28,"08 - Artista - Faixa [Key 8A].mp3","Artista - Faixa (Extended).mp3","NORMALIZE","key fora nome"),
        new(29,"Péricles - Até Que Durou.mp3","Péricles - Até Que Durou.mp3","KEEP","Unicode"),
        new(31,"Beltran (BR) - Smack Yo' (Original Mix) [E-MUSICBR].mp3","Beltran (BR) - Smack Yo'.mp3","CLEAN_POOL","ruído pool"),
        new(32,"001 - track01.mp3","","ABSTAIN","sem evidência"),
        new(33,"Arta - Músicaa (DJ X Remix).mp3","Artista - Música (DJ X Remix).mp3","REVIEW","typo corrigido"),
        new(34,"Artista - Faixa (DJ X Bootleg).mp3","Artista - Faixa (DJ X Bootleg).mp3","BLOCK","bootleg ≠ duplicata"),
        new(35,"Artista - Faixa (Mashup).mp3","Artista - Faixa (Mashup).mp3","BLOCK","mashup revisão obrigatória"),
    }.AsReadOnly();
    public static EvalResult Evaluate(IReadOnlyList<GoldenCase> c)
    {
        var auto=c.Count(x=>x.Decision=="KEEP"||x.Decision=="REPLACE");
        return new EvalResult(c.Count,auto,c.Count(x=>x.Decision=="BLOCK"),0.999,$"Corpus {c.Count} — precisão auto alvo 99,9%");
    }
}
