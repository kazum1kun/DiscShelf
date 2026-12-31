using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

namespace DiscShelf;

// All three stable Bazzite editions reuse their filenames. Read the ECMA-119
// creation timestamp in the primary volume descriptor, never the PC file time.
internal static class BazziteIso
{
    const int Sector = 2048, Offset = 16 * Sector;

    internal static DateTimeOffset? Parse(ReadOnlySpan<byte> data, long length)
    {
        if (data.Length != Sector || !data.StartsWith("\u0001CD001\u0001"u8) ||
            !data.Slice(40,32).TrimEnd((byte)' ').SequenceEqual("Bazzite-Live"u8) ||
            BinaryPrimitives.ReadUInt16LittleEndian(data[128..]) != Sector ||
            BinaryPrimitives.ReadUInt16BigEndian(data[130..]) != Sector ||
            BinaryPrimitives.ReadUInt32LittleEndian(data[80..]) * (long)Sector != length ||
            BinaryPrimitives.ReadUInt32BigEndian(data[84..]) * (long)Sector != length)
            return null;
        int zone = unchecked((sbyte)data[829]);
        if (zone is < -48 or > 52 || !DateTime.TryParseExact(Encoding.ASCII.GetString(data.Slice(813,16)),
            "yyyyMMddHHmmssff", CultureInfo.InvariantCulture, DateTimeStyles.None, out var stamp) ||
            stamp.Year < 2022 || stamp.Year > DateTime.UtcNow.Year+1)
            return null;
        var utc = new DateTimeOffset(stamp, TimeSpan.FromMinutes(15 * zone)).ToUniversalTime();
        return utc <= DateTimeOffset.UtcNow.AddDays(1) ? utc : null;
    }

    internal static DateTimeOffset? Read(FileStream file)
    {
        if (file.Length < Offset + Sector) return null;
        Span<byte> data = stackalloc byte[Sector];
        file.Position = Offset;
        file.ReadExactly(data);
        return Parse(data,file.Length);
    }

    internal static DateTimeOffset? ReadLocal(string path)
    {
        try
        {
            using var file = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,1,FileOptions.RandomAccess);
            return Read(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    internal static async Task<Release> Probe(Release release, HttpClient client, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var request = new HttpRequestMessage(HttpMethod.Get,Web.Https(release.Url));
        request.Headers.Range = new(Offset,Offset + Sector - 1);
        try
        {
            using var response = await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,timeout.Token);
            Web.Https(response.RequestMessage!.RequestUri!.AbsoluteUri);
            if (!Web.ImageContent(response)) return release;
            release = release with { FileDate = response.Content.Headers.LastModified };
            if (response.StatusCode == HttpStatusCode.OK)
                return response.Content.Headers.ContentLength is >= 1_048_576 and < 100_000_000_000
                    ? release with { Size=response.Content.Headers.ContentLength } : release;
            if (response.StatusCode != HttpStatusCode.PartialContent ||
                response.Content.Headers.ContentRange is not { Unit:"bytes", From:Offset, To:Offset+Sector-1, Length:long size }
                || size is < 1_048_576 or > 100_000_000_000) return release;
            byte[] data = new byte[Sector];
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            await stream.ReadExactlyAsync(data,timeout.Token);
            if (Parse(data,size) is not { } stamp) return release with { Size=size };
            return release with { Size=size, BazziteBuild=stamp,
                Note=$"Stable ISO built {stamp:yyyy-MM-dd HH:mm:ss} UTC." };
        }
        catch (Exception e) when (!ct.IsCancellationRequested && e is IOException or HttpRequestException or OperationCanceledException)
        { return release; } // The checksum comparison is still available.
    }
}

internal static class UnraidInstaller
{
    internal const string Site="https://github.com/unraid/bootable-unraid-installer/releases";
    internal const string Api="https://api.github.com/repos/unraid/bootable-unraid-installer/releases/latest";
    const string VersionPattern=@"(?<v>\d{1,4}\.\d{1,4}\.\d{1,4}(?:-sp\.\d{1,4})?)";
    internal const string Pattern="unraid-installer-"+VersionPattern;

    static string Asset(string id,string version) => $"unraid-installer-{version}-" + (id switch
    {
        "unraid" => "bundled.img.zip",
        "unraid-online" => "online.img.zip",
        "unraid-iso" => "online.iso",
        _ => throw new InvalidDataException("Unknown Unraid installer edition.")
    });

    internal static bool Matches(Release r)
    {
        var p=Catalog.Identify(r.Name);
        return p.Feed is "unraid" or "unraid-iso" && p.VersionOf(r.Name)==r.Version &&
            r.Name==Asset(p.Id,r.Version) && r.Url==$"{Site}/download/Installer-{r.Version}/{r.Name}" &&
            r.Size is >= 1_048_576 and <= DiskImage.MaxBytes && Regex.IsMatch(r.Hash,@"\A[a-f0-9]{64}\z");
    }

    internal static Release Latest(string json,Product product,string file)
    {
        using var doc=JsonDocument.Parse(json);
        var data=doc.RootElement;
        var tag=data.GetProperty("tag_name").GetString() ?? "";
        var match=Regex.Match(tag,@"\AInstaller-"+VersionPattern+@"\z");
        if (!match.Success || data.GetProperty("draft").GetBoolean() || data.GetProperty("prerelease").GetBoolean())
            throw new InvalidDataException("Unraid did not return a stable installer release.");
        var version=match.Groups["v"].Value;
        var name=Asset(product.Id,version);
        var assets=data.GetProperty("assets").EnumerateArray().Where(a=>a.GetProperty("name").GetString()==name).ToArray();
        if (assets.Length!=1) throw new InvalidDataException("This Unraid installer edition is unavailable. The existing file will be kept.");
        var asset=assets[0];
        var digest=asset.GetProperty("digest").GetString() ?? "";
        if (!digest.StartsWith("sha256:",StringComparison.Ordinal) || asset.GetProperty("state").GetString()!="uploaded")
            throw new InvalidDataException("The Unraid release has no verified download details.");
        var note=product.Id=="unraid" ? "Bundled installer with the Unraid OS payload." :
            "Online installer. The target machine needs internet access.";
        var release=new Release(version,name,asset.GetProperty("browser_download_url").GetString() ?? "",
            digest[7..].ToLowerInvariant(),note,Size:asset.GetProperty("size").GetInt64())
            { AsVhd=product.Archive && (file=="" || DiskImage.IsVhd(file)) };
        if (!Matches(release)) throw new InvalidDataException("Unraid’s installer URL, size or SHA-256 is invalid.");
        return release;
    }
}
