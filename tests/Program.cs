using DiscShelf;
using System.Text.Json;
using System.Collections.Concurrent;
if (args.Length==0) { await Tests.Run(); return; }
if (args[0]=="--live-test") { await Live.Run();return; }
var token=CancellationToken.None;
var feeds=new Feeds(token);
string[] names=Directory.GetFiles("work/samples","*.txt").SelectMany(File.ReadLines).ToArray();
var results=new ConcurrentDictionary<string,Release>();
await Parallel.ForEachAsync(names,new ParallelOptions{MaxDegreeOfParallelism=7},async (file,t)=>{
    Product p=Catalog.Identify(file);
    if(args.Length>1 && !args.Skip(1).Contains(p.Id))return;
    var v=p.VersionOf(file);
    string key=p.Id+" "+v;
    if(!p.Check){Console.WriteLine(key+" Manual"); return;}
    try {
        var r=await feeds.Check(p,file);
        results[file]=r;
        string tag=p.Id.StartsWith("baz")?"Compare":Catalog.Compare(r.Version,v)>0?"NEW":"OK";
        string status="";
        if(r.Available && args[0]=="head"){
          using var lifetime=new CancellationTokenSource(18000);
          using var response=await Web.Http.SendAsync(new HttpRequestMessage(HttpMethod.Head,r.Url),HttpCompletionOption.ResponseHeadersRead,lifetime.Token);
          status=$"{response.StatusCode} {response.Content.Headers.ContentLength} {response.Content.Headers.ContentType} {response.RequestMessage!.RequestUri!.Host}";
        }
        Console.WriteLine($"{key} {tag} {r.Version} {r.Name} {status}");
    }catch(Exception e){Console.WriteLine($"{key} ERROR {e.Message} {e.StackTrace?.Split("Feeds.cs:line ").Last().Split('\n')[0]}");}
});
File.WriteAllText("work/test-results-"+args[0]+".json",JsonSerializer.Serialize(results,new JsonSerializerOptions {WriteIndented=true}));
