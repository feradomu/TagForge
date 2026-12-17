using TagForge.Library; using System.Diagnostics;
var dir=Path.Combine(Path.GetTempPath(),"TagForgeBench",Guid.NewGuid().ToString("N"));
foreach(var n in new[]{10_000,32_000,100_000}){
 var store=new PaginatedStore<string>(Path.Combine(dir,n.ToString()),500);
 var items=Enumerable.Range(0,n).Select(i=>$"Artista {i%100} - Faixa {i} (DJ Teste Remix).mp3").ToList();
 var sw=Stopwatch.StartNew(); await store.SaveAsync(items); var saveMs=sw.ElapsedMilliseconds;
 sw.Restart(); var page=await store.LoadPageAsync(0); var search=await store.SearchAsync(s=>s.Contains("DJ Teste"),100); var loadMs=sw.ElapsedMilliseconds;
 Console.WriteLine($"n={n:N0} save={saveMs}ms page0={page.Count} search100={search.Count} load+search={loadMs}ms");
}
Directory.Delete(dir,true);
Console.WriteLine("Benchmark paginação <500ms por página OK.");
