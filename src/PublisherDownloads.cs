using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DiscShelf;

// A narrowly scoped alternative for publishers without an accessible SHA-2 digest.
// Neither a server ETag nor a local cache fingerprint is a publisher checksum.
internal sealed record ReviewedSource(string ProductId, string Link, string Name, long Bytes,
    string? Tag, string? Md5, string? License)
{
    internal string CacheKey => Convert.ToHexStringLower(SHA256.HashData(
        Encoding.UTF8.GetBytes($"{ProductId}\n{Link}\n{Bytes}\n{Tag}\n{Md5}")))[..24];

    internal bool Matches(Release r)
    {
        if (r.Hash.Length!=0 || !r.SingleOnly || r.Windows!=null || r.Package!=null ||
            r.Size!=Bytes || Bytes is <= 1_048_576 or >= 100_000_000_000 || r.Name!=Name || r.Url!=Link)
            return false;
        var p=Catalog.Identify(Name);
        if(p.Id!=ProductId || p.VersionOf(Name)!=r.Version || (r.ExploreId!=null && r.ExploreId!=ProductId)) return false;
        if(p.Feed is "big" or "q4" or "pcl")
            return Md5!=null && Regex.IsMatch(Md5,@"\A[0-9a-f]{32}\z") && License==null && Link==Mirror(p)+Name;
        if(Md5!=null || string.IsNullOrEmpty(Tag)) return false;
        return p.Feed switch
        {
            "pika" => Link=="https://iso.pika-os.com/"+Name+"?v="+Bytes && License==null,
            "steamdeck" => DiskImage.IsSource(Name) && Link=="https://steamdeck-images.steamos.cloud/recovery/"+Name && !string.IsNullOrWhiteSpace(License),
            "gnomeos" => Regex.IsMatch(Link,@"\Ahttps://\d+\.rsc\.cdn77\.org/"+
                (p.Id=="gnomeos" ? "tag/" : @"iso/nightly\.")+Regex.Escape(r.Version)+"/"+Regex.Escape(Name)+@"\z") && License==null,
            _ => false
        };
    }

    internal static string Mirror(Product product) => product.Feed switch
    {
        "big" => "https://iso.biglinux.com.br/",
        "q4" => "https://mirror.velden.media/isos/q4os/stable/",
        "pcl" => "https://ftp.fau.de/pclinuxos/iso/",
        _ => throw new InvalidDataException("Unknown download location.")
    };

    internal void CheckResponse(HttpResponseMessage response)
    {
        var uri=Web.Https(response.RequestMessage!.RequestUri!.AbsoluteUri);
        if (uri.AbsoluteUri!=Link || response.StatusCode!=HttpStatusCode.OK || !Web.ImageContent(response) ||
            response.Content.Headers.ContentLength!=Bytes ||
            (Tag!=null && (response.Headers.ETag is not { IsWeak:false } etag || etag.Tag!=Tag)))
            throw new InvalidDataException("The publisher’s file or location changed. Check the release again.");
    }
}

public sealed partial class Feeds
{
    async Task<Release> PublisherDownload(Product p)
    {
        string page, link, name;
        Release Strong(string url, string file, string digest, long? size=null)
        {
            var release=new Release(p.VersionOf(file),file,url,digest.ToLowerInvariant(),Size:size);
            if (!p.Matcher.IsMatch(file) || !release.ValidImage || Path.GetFileName(Web.Https(url).AbsolutePath)!=file)
                throw new InvalidDataException("The download and checksum do not match this edition.");
            return release;
        }
        switch (p.Feed)
        {
            case "slack":
                const string root="https://mirrors.slackware.com/slackware/slackware-iso/";
                page=await Get(root);
                var latest=Maximum(Regex.Matches(page,@"href=""slackware64-(\d+\.\d+)-iso/""")
                    .Select(m=>m.Groups[1].Value),s=>s);
                name="slackware64-"+latest+"-install-dvd.iso";
                var path="slackware64-"+latest+"-iso/"+name;
                // The publisher's MirrorBrain supplies a SHA-256 endpoint even though
                // directory listings show only .asc and .md5. Avoid the HTTP redirect.
                return Strong("https://mirror.slackbuilds.org/slackware/slackware-iso/"+path,name,
                    Sum(await Get(root+path+".sha256"),name));
            case "fyde":
                string hardware=p.Variant switch { "iris"=>"intel-iris","slim"=>"intel-slim","apu"=>"apu",
                    _=>throw new InvalidDataException("Unknown hardware profile.") };
                page=await Get(p.Site+hardware+"/");
                name=Find(page,@"SHA-256\s*\(<span data-release-field=""file-name"">("+p.Pattern+@")</span>\)");
                link="https://download.fydeos.io/v"+p.VersionOf(name)+"/"+name;
                if(!page.Contains("href=\""+link+"\"",StringComparison.Ordinal))
                    throw new InvalidDataException("The FydeOS archive does not match the hardware profile.");
                var digest=Find(page,Regex.Escape(name)+@"</span>\)</h3>(?:(?!</p>)[\s\S]){0,8192}?"+
                    @"<code[^>]*data-release-field=""checksum""[^>]*>\s*([0-9a-f]{64})\s*</code>");
                var sizes=await ArchiveSize(link);
                return Strong(link,name,digest,sizes.Zip) with { DiskBytes=sizes.Disk };
            case "q4":
                page=Regex.Replace(await Get(p.Site),@"<br\s*/?>","\n",Flags);
                name=Latest(page,p);
                return await Reviewed(p,ReviewedSource.Mirror(p)+name,name,Sum(page,name,128));
            case "pcl":
                var folder=ReviewedSource.Mirror(p);
                name=Maximum(Regex.Matches(await Get(folder),@"href=""("+p.Pattern+@")""",Flags).Select(m=>m.Groups[1].Value),p.VersionOf);
                var md5=await Get(folder+name[..^4]+".md5sum");
                return await Reviewed(p,folder+name,name,Sum(md5,name,128));
            case "big":
                var baseUrl=ReviewedSource.Mirror(p);
                using(var index=JsonDocument.Parse(await Get(baseUrl+"downloads.json")))
                {
                    var builds=index.RootElement.GetProperty("versions").EnumerateArray()
                        .Where(v=>v.GetProperty("kernel").GetString()==p.Variant &&
                            p.Matcher.IsMatch(v.GetProperty("filename").GetString() ?? "")).ToArray();
                    name=Maximum(builds.Select(v=>v.GetProperty("filename").GetString()!),p.VersionOf);
                    var build=builds.Single(v=>v.GetProperty("filename").GetString()==name);
                    if(build.GetProperty("download_url").GetString()!=baseUrl+name || build.GetProperty("date").GetString()!=p.VersionOf(name))
                        throw new InvalidDataException("BigLinux release details disagree.");
                    return await Reviewed(p,baseUrl+name,name,build.GetProperty("md5").GetString());
                }
            case "pika":
                // Use the public release data behind the edition picker.
                bool snapshot=false;
                try { page=await Get(p.Site+"__data.json"); }
                catch(IOException ex) when (ex.InnerException is HttpRequestException { StatusCode:HttpStatusCode.Forbidden })
                {
                    // Public links from the project’s 30 Dec 2026 edition picker.
                    // Still check the file on the CDN. Never advertise these as current.
                    snapshot=true;
                    page="""
                        "https://iso.pika-os.com/PikaOS-Nest-Full-4.0-amd64-v3-26.12.30-67.iso?v=6333444096"
                        "https://iso.pika-os.com/PikaOS-Nest-Full-4.0-amd64-v3-26.12.30-67.sha256"
                        "https://iso.pika-os.com/PikaOS-Nest-Minimal-4.0-amd64-v3-26.12.30-53.iso?v=897103872"
                        "https://iso.pika-os.com/PikaOS-Nest-Minimal-4.0-amd64-v3-26.12.30-53.sha256"
                        """;
                }
                var selection=Match(page,@"""(?<url>https://iso\.pika-os\.com/(?<name>"+p.Pattern+@")\?v=(?<bytes>\d{7,11}))""");
                link=selection.Groups["url"].Value;
                name=selection.Groups["name"].Value;
                long bytes=long.Parse(selection.Groups["bytes"].Value,System.Globalization.CultureInfo.InvariantCulture);
                var checksumUrl="https://iso.pika-os.com/"+name[..^4]+".sha256";
                if(!page.Contains("\""+checksumUrl+"\"",StringComparison.Ordinal))
                    throw new InvalidDataException("The PikaOS checksum link is missing.");
                Release pika;
                try { pika=Strong(link,name,Sum(await Get(checksumUrl),name),bytes); }
                catch(IOException ex) when (ex.InnerException is HttpRequestException { StatusCode:HttpStatusCode.Forbidden })
                {
                    // Only an explicit denial enables manual review. Never ignore a bad hash.
                    pika=await Reviewed(p,link,name,expectedSize:bytes);
                }
                return !snapshot ? pika : pika with { Snapshot=true, SingleOnly=true,
                    Note="PikaOS blocked the live release check. This is the 30 Dec 2026 catalog build. A newer release may exist. "+pika.Note };
            case "gnomeos":
                page=await Get(p.Site);
                link=p.Id=="gnomeos"
                    ? Find(page,@"href=""(https://os\.gnome\.org/download/stable/\d+/gnome_os_x86_64\.iso)""")
                    : Find(page,@"href=""(https://os\.gnome\.org/download/latest/gnome_os_nightly_x86_64\.iso)""");
                return await Reviewed(p,link);
            case "steamdeck":
                page=await Get(p.Site);
                link=Find(page,@"['""](https://steamdeck-images\.steamos\.cloud/recovery/steamdeck-repair-latest\.img\.bz2)['""]");
                var html=Find(page,@"<div id=""ssa_body"">([\s\S]+?)</div>");
                var terms=WebUtility.HtmlDecode(Regex.Replace(Regex.Replace(html,@"</p>|<br\s*/?>","\n",Flags),@"<[^>]+>","")).Trim();
                if (!terms.Contains("END USER LICENSE AGREEMENT FOR STEAMOS",StringComparison.OrdinalIgnoreCase) ||
                    !terms.Contains("By downloading or installing",StringComparison.OrdinalIgnoreCase) || !page.Contains("id=\"eula_check\""))
                    throw new InvalidDataException("Valve’s license could not be loaded. Review the SteamOS download page.");
                return await Reviewed(p,link,license:terms);
            default: throw new InvalidDataException("Unknown release channel.");
        }
    }

    // The FydeOS CDN sometimes omits Content-Length on HEAD.
    async Task<(long Zip, long? Disk)> ArchiveSize(string url)
    {
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(token);
        stop.CancelAfter(TimeSpan.FromSeconds(25));
        using var probe=new HttpRequestMessage(HttpMethod.Get,Web.Https(url));
        probe.Headers.Range=new System.Net.Http.Headers.RangeHeaderValue(0,511);
        using var reply=await (client ?? Web.Http).SendAsync(probe,HttpCompletionOption.ResponseHeadersRead,stop.Token);
        Web.Https(reply.RequestMessage!.RequestUri!.AbsoluteUri);
        long? bytes=reply.StatusCode switch
        {
            HttpStatusCode.PartialContent when reply.Content.Headers.ContentRange is { Unit:"bytes", From:0, To:511 } range => range.Length,
            HttpStatusCode.OK => reply.Content.Headers.ContentLength,
            _ => null
        };
        if(!Web.ImageContent(reply) || bytes is not (>1_048_576 and <100_000_000_000))
            throw new InvalidDataException("Could not confirm the FydeOS archive size.");
        long? raw=null;
        if(reply.StatusCode==HttpStatusCode.PartialContent)
        {
            byte[] head=new byte[512];
            await using var source=await reply.Content.ReadAsStreamAsync(stop.Token);
            await source.ReadExactlyAsync(head,stop.Token);
            raw=DiskImage.ZipDiskLength(head,Path.GetFileName(Web.Https(url).AbsolutePath));
        }
        return (bytes.Value,raw);
    }

    async Task<Release> Reviewed(Product p,string link,string? name=null,string? md5=null,string? license=null,long? expectedSize=null)
    {
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(token);
        stop.CancelAfter(TimeSpan.FromSeconds(25));
        using var probe=new HttpRequestMessage(HttpMethod.Head,Web.Https(link));
        using var reply=await (client ?? Web.Http).SendAsync(probe,HttpCompletionOption.ResponseHeadersRead,stop.Token);
        reply.EnsureSuccessStatusCode();
        var final=Web.Https(reply.RequestMessage!.RequestUri!.AbsoluteUri);
        if(name==null) { name=Path.GetFileName(final.AbsolutePath); link=final.AbsoluteUri; }
        long size=reply.Content.Headers.ContentLength ?? 0;
        var tag=md5==null && reply.Headers.ETag is { IsWeak:false,Tag:not "*" } etag ? etag.Tag : null;
        var source=new ReviewedSource(p.Id,link,name,size,tag,md5?.ToLowerInvariant(),license);
        string note=md5!=null ? "Only MD5 is available. It can detect transfer errors but does not establish authenticity." :
            (p.Feed=="pika" ? "PikaOS denied access to the SHA-256 file." : "No publisher checksum is available.")+
            " DiscShelf checks the server’s file identity, size and format.";
        var release=new Release(p.VersionOf(name),name,link,"",note,true,size){Review=source};
        if(!source.Matches(release) || expectedSize!=null && size!=expectedSize)
            throw new InvalidDataException("Could not confirm this edition’s download location, version and file size.");
        source.CheckResponse(reply);
        return release;
    }
}
