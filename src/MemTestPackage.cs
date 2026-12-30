using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace DiscShelf;

// The CD page has no version. Inspect each actual Free package independently.
// Cache the small compressed archive for this check only, never the expanded disk.
internal sealed class MemTestPackage
{
    public const string IsoPage = "https://www.memtest86.com/tech_booting-cd-dvd.html";
    public const string UsbPage = "https://www.memtest86.com/download.htm";
    const int MaxZip = 32 * 1024 * 1024;
    const int MaxImage = 1024 * 1024 * 1024;
    const int ProbeSize = 16 * 1024 * 1024;
    readonly byte[] zip;
    readonly byte[] footer;
    readonly long rawLength;
    readonly string entryName;
    public bool Vhd => footer.Length != 0;
    public int ZipLength => zip.Length;
    public long Length => rawLength + footer.Length;
    public string Key { get; }
    public string Name { get; }
    public string Version { get; }
    public string Url { get; }

    internal static bool PreferVhd(string label) =>
        Regex.IsMatch(label.Trim(), @"^iodd(?:\b|_)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static async Task<Release> Fetch(bool vhd, HttpClient client, CancellationToken ct)
    {
        string page = vhd ? UsbPage : IsoPage;
        string file = vhd ? "memtest86-usb.zip" : "memtest86-iso.zip";
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        async Task<byte[]> Read(Uri url, int limit)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (limit == MaxZip) request.Headers.Referrer = new Uri(page);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            response.EnsureSuccessStatusCode();
            var final = response.RequestMessage?.RequestUri ?? url;
            if (response.StatusCode != HttpStatusCode.OK || final.GetLeftPart(UriPartial.Authority) != "https://www.memtest86.com" ||
                response.Content.Headers.ContentLength is long size && size > limit)
                throw new InvalidDataException("Unexpected response from PassMark.");
            await using var input = await response.Content.ReadAsStreamAsync(deadline.Token);
            using var data = new MemoryStream();
            var buffer = new byte[65536];
            while (true)
            {
                int n = await input.ReadAsync(buffer, deadline.Token);
                if (n == 0) break;
                if (data.Length + n > limit) throw new InvalidDataException("PassMark’s response exceeded the download limit.");
                data.Write(buffer, 0, n);
            }
            if (response.Content.Headers.ContentLength is long expected && expected != data.Length)
                throw new InvalidDataException("Incomplete response from PassMark.");
            return data.ToArray();
        }
        try
        {
            var html = Encoding.UTF8.GetString(await Read(new Uri(page), 1024 * 1024));
            // Match only the current Free link, excluding older versions, Pro and Desktop.
            var link = Regex.Match(html, """(?i)\bhref\s*=\s*["'](?<url>(?:https://www\.memtest86\.com/|/|\./)?downloads/""" +
                Regex.Escape(file) + """(?:\?[^"'#\s]*)?)["']""", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
            if (!link.Success) throw new InvalidDataException("PassMark’s MemTest86 Free link was not found. Open the publisher’s page to check it.");
            var uri = new Uri(new Uri(page), WebUtility.HtmlDecode(link.Groups["url"].Value));
            var data = await Read(uri, MaxZip);
            return Inspect(data, vhd, uri.AbsoluteUri, ct);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        { throw new IOException("PassMark took too long to return the MemTest86 package."); }
    }

    static Release Inspect(byte[] data, bool vhd, string url, CancellationToken ct)
    {
        using var archive = new ZipArchive(new MemoryStream(data, false), ZipArchiveMode.Read);
        string name = vhd ? "memtest86-usb.img" : "memtest86-iso.iso";
        // Open only the expected root file. No ZIP entry is used as a filesystem path.
        var entries = archive.Entries.Where(e => e.FullName.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (entries.Count != 1 || archive.Entries.Count > 128)
            throw new InvalidDataException("Expected one " + name + " in the MemTest86 Free package.");
        var entry = entries[0];
        if (entry.Length is < 1048576 or > MaxImage || entry.Length % (vhd ? 512 : 2048) != 0)
            throw new InvalidDataException("Invalid MemTest86 disk size or sector alignment.");
        using var disk = entry.Open();
        byte[] probe = new byte[Math.Min(ProbeSize, entry.Length)];
        int offset = 0;
        while (offset < probe.Length)
        {
            ct.ThrowIfCancellationRequested();
            int read = disk.Read(probe.AsSpan(offset, Math.Min(262144, probe.Length - offset)));
            if (read == 0) throw new InvalidDataException("Truncated MemTest86 image.");
            offset += read;
        }
        var prefix = probe.AsSpan();
        if (vhd ? prefix[510] != 0x55 || prefix[511] != 0xAA || !prefix[512..].StartsWith("EFI PART"u8)
                : !prefix[32769..].StartsWith("CD001"u8) || !prefix[34823..].StartsWith("EL TORITO SPECIFICATION"u8))
            throw new InvalidDataException("Invalid MemTest86 boot disk layout.");
        if (prefix.IndexOf("BOOTX64 EFI"u8) < 0)
            throw new InvalidDataException("The image has no recognizable x64 UEFI boot entry.");

        // PassMark embeds these UTF-16 version and build strings in its EFI payload.
        int banner = prefix.IndexOf(Encoding.Unicode.GetBytes("MemTest86 V"));
        int buildAt = prefix.IndexOf(Encoding.Unicode.GetBytes("\0%s %s (Build:"));
        if (banner < 0 || buildAt < 16) throw new InvalidDataException("Cannot identify the MemTest86 Free build.");
        var title = Encoding.Unicode.GetString(prefix.Slice(banner, Math.Min(100, probe.Length - banner)));
        var version = Regex.Match(title, @"^MemTest86 V(\d{1,4})(?:\.(\d{1,4}))? Free\b");
        var build = Regex.Match(Encoding.Unicode.GetString(prefix.Slice(buildAt - 16, 16)), @"\0(\d{1,6})$");
        if (!version.Success || !build.Success) throw new InvalidDataException("Unrecognized MemTest86 Free version or build.");
        string number = version.Groups[1].Value + "." + (version.Groups[2].Success ? version.Groups[2].Value : "0") + "." + build.Groups[1].Value;
        var pack = new MemTestPackage(data, entry, vhd, url, number);
        string note = vhd
            ? "DiscShelf converts PassMark’s USB image to a fixed VHD for virtual USB boot. Mount the VHD on your iODD."
            : "PassMark provides this UEFI ISO without support. Boot it with an ISO-capable loader. Copying it alone won’t make a USB stick bootable.";
        return new Release(number, pack.Name, url, "", note, Size: pack.Length) { Package = pack };
    }

    MemTestPackage(byte[] data, ZipArchiveEntry entry, bool vhd, string url, string number)
    {
        zip = data;
        entryName = entry.FullName;
        rawLength = entry.Length;
        var digest = SHA256.HashData(data);
        Key = Convert.ToHexStringLower(digest);
        Version = number;
        Name = "memtest86-" + number + (vhd ? ".vhd" : ".iso");
        Url = url;
        footer = vhd ? FixedVhd.Footer(rawLength, entry.LastWriteTime.DateTime, digest) : [];
    }

    public bool Matches(Release r) => r.Name == Name && r.Version == Version && r.Url == Url && r.Size == Length && r.Hash == "";

    // Expand straight into a PC staging file. For a cache hit, recompute the
    // reference digest directly from the ZIP without writing a second disk.
    public async Task<string?> Expand(Stream? output, bool verify, TransferPause gate, IProgress<Meter> progress, CancellationToken ct)
    {
        using var archive = new ZipArchive(new MemoryStream(zip, false), ZipArchiveMode.Read);
        var entry = archive.GetEntry(entryName)!;
        await using var source = entry.Open();
        using var sha = verify ? IncrementalHash.CreateHash(HashAlgorithmName.SHA256) : null;
        uint crc = uint.MaxValue;
        var watch = Stopwatch.StartNew();
        var buffer = new byte[512 * 1024];
        long bytes = 0, last = 0;
        string step = output == null ? "Checking MemTest86 package" : Vhd ? "Creating fixed VHD" : "Extracting ISO";
        progress.Report(new(step, 0, Length, 0));
        while (true)
        {
            await gate.WaitAsync(ct, watch);
            int n = await source.ReadAsync(buffer, ct);
            if (n == 0) break;
            bytes += n;
            if (bytes > rawLength) throw new InvalidDataException("Unexpected MemTest86 disk size.");
            if (verify)
            {
                for (int i = 0; i < n; i++) crc = (crc >> 8) ^ CrcTable[(crc ^ buffer[i]) & 255];
                sha!.AppendData(buffer, 0, n);
            }
            if (output != null) await output.WriteAsync(buffer.AsMemory(0, n), ct);
            if (watch.ElapsedMilliseconds - last > 150)
            {
                last = watch.ElapsedMilliseconds;
                progress.Report(new(step, bytes, Length, bytes / watch.Elapsed.TotalSeconds));
            }
        }
        if (bytes != rawLength || (verify && ~crc != entry.Crc32))
            throw new InvalidDataException("The MemTest86 ZIP failed its length or CRC check.");
        await gate.WaitAsync(ct, watch);
        if (Vhd)
        {
            if (output != null) await output.WriteAsync(footer, ct);
            sha?.AppendData(footer);
        }
        progress.Report(new(step, Length, Length, 0));
        return sha == null ? null : Convert.ToHexStringLower(sha.GetHashAndReset());
    }

    static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(i =>
    {
        uint n = (uint)i;
        for (int bit = 0; bit < 8; bit++) n = (n >> 1) ^ ((n & 1) == 0 ? 0 : 0xedb88320u);
        return n;
    }).ToArray();

    public void CheckLayout(FileStream file)
    {
        if (file.Length != Length) throw new InvalidDataException("MemTest86 file length changed. Remove the cached copy and retry.");
        if (!Vhd) return;
        Span<byte> end = stackalloc byte[FixedVhd.FooterSize];
        file.Position = rawLength;
        file.ReadExactly(end);
        if (!end.SequenceEqual(footer)) throw new InvalidDataException("The fixed VHD footer is damaged. Remove the cached copy and retry.");
    }
}
