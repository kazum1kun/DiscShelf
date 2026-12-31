using System.Security.Cryptography;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace DiscShelf;

internal sealed record DefinitionSource(string Url, byte[] File, string Fingerprint, string Digest, DefinitionSet Set)
{
    internal string? ETag { get; init; }
    internal bool Online => Url.Length != 0;
    internal int Added => Set.Replacements.Values.Count(p=>p.Definition!.Original == null);
    internal string Summary => Set.Full ? Set.Summary :
        $"Revision {Set.Revision}   ·   {Added} added   ·   {Set.Replacements.Count-Added} updated";
}

// The cache contains the exact reviewed file, including the signature for a
// subscription. Never write a candidate until it has passed all validation.
internal sealed class DefinitionStore(string path, HttpClient? client = null)
{
    const int Limit = 1_048_576;
    sealed record Cache(string Url, byte[] File, string? ETag = null);
    sealed record Envelope(string PublicKey, string Signature, JsonElement Catalog);
    static readonly HttpClient Remote = new(new HttpClientHandler { UseCookies=false, AllowAutoRedirect=false })
        { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize=Limit };

    internal static string SourceUrl(string text)
    {
        var address = IsoDefinition.Address(text.Trim());
        if (address.Query.Length!=0 || !address.AbsolutePath.EndsWith(".json",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Use a public JSON file without a query or access token.");
        if (address.Host != "github.com") return address.AbsoluteUri;
        var match = Regex.Match(address.AbsolutePath, @"^/([\w.-]+)/([\w.-]+)/blob/(.+\.json)$");
        if (!match.Success) throw new InvalidDataException("Paste a GitHub file link or a raw JSON URL.");
        return $"https://raw.githubusercontent.com/{match.Groups[1]}/{match.Groups[2]}/{match.Groups[3]}";
    }

    internal static DefinitionSource Read(byte[] file, string url="", DefinitionSource? previous=null)
    {
        if (file.Length is 0 or > Limit) throw new InvalidDataException("Select a catalog up to 1 MiB.");
        string text = new UTF8Encoding(false,true).GetString(file).TrimStart('\uFEFF');
        using var document = JsonDocument.Parse(text, new() { MaxDepth=12, AllowDuplicateProperties=false });
        if (document.RootElement.ValueKind!=JsonValueKind.Object) throw new InvalidDataException("Expected a JSON catalog.");
        string fingerprint = "";
        if (url!="" || document.RootElement.TryGetProperty("catalog", out _))
        {
            if (url!="") url=SourceUrl(url);
            if (!document.RootElement.TryGetProperty("catalog", out _))
                throw new InvalidDataException("Online catalogs require a signed file. Local JSON can be imported directly.");
            var envelope=JsonSerializer.Deserialize<Envelope>(text, DefinitionSet.Options)!;
            if (envelope.PublicKey is not {Length:124} || envelope.Signature is not {Length:88})
                throw new InvalidDataException("Incomplete catalog signature.");
            using var key=ECDsa.Create();
            var bytes=Convert.FromBase64String(envelope.PublicKey);
            key.ImportSubjectPublicKeyInfo(bytes, out int used);
            text=envelope.Catalog.GetRawText().Replace("\r\n","\n");
            if (used!=bytes.Length || key.ExportParameters(false).Curve.Oid.Value!=ECCurve.NamedCurves.nistP256.Oid.Value ||
                !key.VerifyData(Encoding.UTF8.GetBytes(text),Convert.FromBase64String(envelope.Signature),HashAlgorithmName.SHA256,
                    DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
                throw new InvalidDataException("Invalid catalog signature. The existing catalog was kept.");
            fingerprint=Convert.ToHexString(SHA256.HashData(bytes));
        }
        string digest=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        var set=DefinitionSet.Parse(text);
        if (url!="" && previous?.Url == url)
        {
            if (fingerprint != previous.Fingerprint)
                throw new InvalidDataException("The catalog signing key changed. Verify the publisher before reconnecting.");
            if (set.Revision < previous.Set.Revision || set.Revision==previous.Set.Revision && digest!=previous.Digest)
                throw new InvalidDataException("The catalog is older or reuses a revision number. The existing catalog was kept.");
        }
        return new(url,file,fingerprint,digest,set);
    }

    static byte[] ReadSmallFile(string file, int limit)
    {
        using var stream=System.IO.File.OpenRead(file);
        if (stream.Length is 0 || stream.Length > limit) throw new InvalidDataException("The catalog file is empty or too large.");
        var bytes=new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    internal static DefinitionSource Local(string file) => Read(ReadSmallFile(file,Limit));
    internal DefinitionSource? Load()
    {
        if (!System.IO.File.Exists(path)) return null;
        var cache=JsonSerializer.Deserialize<Cache>(ReadSmallFile(path,2*Limit),DefinitionSet.Options);
        if (cache?.File == null || cache.Url==null) throw new InvalidDataException("The catalog cache is invalid.");
        return Read(cache.File,cache.Url) with { ETag=cache.ETag };
    }

    internal void Save(DefinitionSource? source)
    {
        if (source == null) { if (System.IO.File.Exists(path)) System.IO.File.Delete(path); return; }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using (var stream=new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream,new Cache(source.Url,source.File,source.ETag),DefinitionSet.Options);
                stream.Flush(true);
            }
            System.IO.File.Move(temp,path,true);
        }
        finally { System.IO.File.Delete(temp); }
    }

    internal async Task<DefinitionSource> Fetch(string address, DefinitionSource? previous, CancellationToken token)
    {
        string url=SourceUrl(address);
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        using var request=new HttpRequestMessage(HttpMethod.Get,url);
        request.Headers.UserAgent.ParseAdd("DiscShelf/"+Web.AppVersion);
        if (previous?.Url==url && previous.ETag is { Length:<=512 } value &&
            EntityTagHeaderValue.TryParse(value,out var tag) && tag.Tag!="*")
            request.Headers.IfNoneMatch.Add(tag);
        using var reply=await (client??Remote).SendAsync(request,HttpCompletionOption.ResponseHeadersRead,deadline.Token).ConfigureAwait(false);
        if (reply.StatusCode==HttpStatusCode.NotModified && request.Headers.IfNoneMatch.Count!=0)
            return previous!;
        reply.EnsureSuccessStatusCode();
        if (reply.Content.Headers.ContentLength > Limit) throw new InvalidDataException("The online catalog exceeds 1 MiB.");
        await reply.Content.LoadIntoBufferAsync(Limit,deadline.Token).ConfigureAwait(false);
        var bytes=await reply.Content.ReadAsByteArrayAsync(deadline.Token).ConfigureAwait(false);
        var source=Read(bytes,url,previous);
        return source with { ETag=reply.Headers.ETag?.ToString() is { Length:<=512 } etag ? etag : null };
    }
}
