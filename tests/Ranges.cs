using DiscShelf;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;

partial class Tests
{
    sealed class RangeSource(byte[] data) : HttpMessageHandler
    {
        public string Mode = "";
        public int Full, Parts, Active, Peak;
        public void Reset(string mode)
        {
            Mode = mode;
            Full = Parts = Active = Peak = 0;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken token)
        {
            var interval = req.Headers.Range?.Ranges.Single();
            int start = (int)(interval?.From ?? 0), end = (int)(interval?.To ?? data.Length - 1);
            bool partial = interval != null && Mode != "ignored";
            var tag = new EntityTagHeaderValue("\"release-1\"");
            if (interval == null) Full++;
            else
            {
                if (!tag.Equals(req.Headers.IfRange?.EntityTag)) throw new Exception("Missing If-Range");
                Parts++;
                Peak = Math.Max(Peak,++Active);
                await Task.Delay(20,token);
                Active--;
            }
            var reply = new HttpResponseMessage(partial ? HttpStatusCode.PartialContent : HttpStatusCode.OK)
                { RequestMessage = req };
            if (Mode != "single") reply.Headers.AcceptRanges.Add("bytes");
            reply.Headers.ETag = Mode == "weak" ? new EntityTagHeaderValue(tag.Tag,true) :
                partial && Mode == "changed" ? new EntityTagHeaderValue("\"release-2\"") : tag;
            reply.Content = partial ? new ByteArrayContent(data, start, end-start+1) : new ByteArrayContent(data);
            if (partial)
            {
                reply.Content.Headers.ContentRange = new ContentRangeHeaderValue(start,end,data.Length+(Mode=="wrong" ? 1 : 0));
                if (Mode=="truncated")
                {
                    reply.Content = new ByteArrayContent(data,start,end-start);
                    reply.Content.Headers.ContentLength = end-start+1;
                    reply.Content.Headers.ContentRange = new ContentRangeHeaderValue(start,end,data.Length);
                }
            }
            return reply;
        }
    }

    static async Task ExerciseRanges(string root)
    {
        var data = new byte[32 * 1024 * 1024 + 2048];
        new Random(122).NextBytes(data);
        "CD001"u8.CopyTo(data.AsSpan(32769));
        var sha = Convert.ToHexStringLower(SHA256.HashData(data));
        const string name="nixos-graphical-26.11.3996.02a9f7a576ed-x86_64-linux.iso";
        var release = new Release("26.11.3996",name,"https://releases.nixos.org/nixos/test/"+name,sha);
        var source = new RangeSource(data);
        using var client = new HttpClient(source);
        string drive=Directory.CreateDirectory(Path.Combine(root,"Ranges")).FullName;
        var lib = new Library(drive,()=>"test") { Client=client, DownloadFolder=Path.Combine(root,"RangeCache") };
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var ct=deadline.Token;
        string pc=lib.PcFile(release);
        bool Clean() => !File.Exists(pc) && !Directory.EnumerateFiles(lib.DownloadFolder,"*.part",SearchOption.AllDirectories).Any() &&
            !Directory.EnumerateFileSystemEntries(drive).Any();
        var sink = new Sink();
        bool verified=false;
        long done=0;
        sink.Tick = m =>
        {
            if (m.Step=="Downloading to PC")
            {
                if (m.Bytes<done || m.Bytes>data.Length || m.Total!=data.Length) throw new Exception("Incorrect aggregate progress");
                done=m.Bytes;
            }
            if (m.Step=="Verifying PC copy" && m.Bytes==data.Length) verified=true;
        };
        await lib.DownloadToPc(release,sink,ct);
        Assert(source.Full==1 && source.Parts==3 && source.Peak==3 && done==data.Length && verified &&
            File.ReadAllBytes(pc).SequenceEqual(data),"Four simultaneous HTTP responses assemble a complete, verified ISO with aggregate progress");
        File.Delete(pc);
        sink.Tick=null;
        foreach (string mode in new[]{"single","weak","ignored","wrong","changed"})
        {
            source.Reset(mode);
            await lib.DownloadToPc(release,sink,ct);
            Assert(source.Full==1 && source.Parts==(mode is "single" or "weak" ? 0 : 3) &&
                File.ReadAllBytes(pc).SequenceEqual(data), $"Reuse the original stream when splitting is unsafe ({mode})");
            File.Delete(pc);
        }
        source.Reset("truncated");
        await Fails(()=>lib.DownloadToPc(release,sink,ct),"Reject a truncated ISO range");
        Assert(Clean(),"A failed range leaves no partial cache entry or drive writes");
        source.Reset("");
        data[^1]^=1;
        await Fails(()=>lib.DownloadToPc(release,sink,ct),"Verify the last piece against the publisher hash");
        data[^1]^=1;
        Assert(Clean(),"A bad assembled checksum leaves the drive unchanged");
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(ct);
        sink.Tick=m=>{if (m.Step=="Downloading to PC") lib.Pause.Pause();};
        var paused=lib.DownloadToPc(release,sink,cancel.Token);
        while(!lib.Pause.Paused) await Task.Delay(10,ct);
        Assert(!paused.IsCompleted,"All four downloads respect pause");
        cancel.Cancel();
        await Fails(()=>paused.WaitAsync(TimeSpan.FromSeconds(3)),"Cancel all paused pieces");
        lib.Pause.Resume();
        Assert(Clean(),"Canceled parallel download cleans up");

        lib.Options=new TransferOptions(0,false,false);
        bool checkedPC=false;
        sink.Tick=m=>{
            if (m.Step=="Downloading to PC" && m.Bytes==0) lib.Pause.Pause();
            if (m.Step=="Verifying PC copy") checkedPC=true;
        };
        var resumeJob=lib.DownloadToPc(release,sink,ct);
        while(!lib.Pause.Paused) await Task.Delay(10,ct);
        lib.Pause.Resume();
        await resumeJob;
        Assert(!checkedPC && File.ReadAllBytes(pc).SequenceEqual(data),"Resume all ranges with the optional download check disabled");
        File.Delete(pc);
        sink.Tick=null;
        var windows = release with { Name=December, Size=data.Length, Hash=new string('0',64),
            Windows=new("https://massgrave.dev/windows_11_links",Landing,"https://files.rg-adguard.net/") };
        await Fails(()=>lib.DownloadToPc(windows,sink,ct),"Parallel Windows downloads always check the assembled ISO");
        Assert(!File.Exists(lib.PcFile(windows)) && Clean(),"A bad parallel Windows image cannot enter the PC cache");
    }
}
