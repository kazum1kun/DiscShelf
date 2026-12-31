using System.Security.Cryptography;
using System.Net;

namespace DiscShelf;

public sealed partial class Library
{
    public string DownloadFolder { get; internal init; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DiscShelf", "Downloads");

    internal HttpClient Client { get; init; } = Web.Http;

    static void CheckPcSpace(DriveInfo pc, long length)
    {
        if (length < 1 || length > pc.AvailableFreeSpace - 256L * 1024 * 1024)
            throw new IOException($"Free some space on the PC. The download needs {Format(length)} plus 256 MiB on {pc.Name[..2]}.");
    }

    public string PcFile(Release r)
    {
        if (r.Package is { } pack)
        {
            if (!pack.Matches(r)) throw new InvalidDataException("MemTest86 package details changed.");
            return Path.Combine(DownloadFolder, pack.Key[..24], pack.Name);
        }
        if (!r.Available || !r.ValidImage)
            throw new InvalidDataException("The selected release has no usable checksum or file identity.");
        var key = r.Review?.CacheKey ?? r.Hash[..24].ToLowerInvariant();
        // A conversion made with the publisher check switched off must never
        // satisfy a later request for a verified download.
        if (r.AsVhd && r.Review==null && !Options.VerifyDownload) key += "-unchecked";
        return Path.Combine(DownloadFolder,key,r.CacheName);
    }

    void CheckLocalPath(string folder)
    {
        if (!Path.IsPathFullyQualified(folder) || !Path.GetFullPath(folder).StartsWith(
                Path.GetFullPath(DownloadFolder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Invalid PC download folder.");
        for (var dir = new DirectoryInfo(folder); dir != null; dir = dir.Parent)
        {
            if (dir.Exists && dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("The PC download location contains a linked folder. Choose a local copy instead.");
        }
    }

    DriveInfo CacheDrive(string folder)
    {
        var pc=new DriveInfo(Path.GetPathRoot(folder)!);
        if (pc.DriveType != DriveType.Fixed || (Same(pc.Name, Drive.Name) && !Same(pc.Name, Path.GetPathRoot(Environment.SystemDirectory))))
            throw new IOException("The PC cache must be on an internal drive. Check the local application data location.");
        CheckLocalPath(folder);
        return pc;
    }

    // This stage never opens a source or destination file on the removable drive.
    public async Task<string> DownloadToPc(Release r, IProgress<Meter> progress, CancellationToken ct) =>
        (await PreparePc(r, progress, ct)).Path;

    async Task<(string Path, string? Hash)> PreparePc(Release r, IProgress<Meter> progress, CancellationToken ct)
    {
        await Pause.WaitAsync(ct);
        // A Windows mirror link is separate from the index that identifies the ISO.
        // Check every such file, including cached copies, before touching the library.
        if (r.Review!=null && !r.Accepted)
            throw new InvalidDataException("Review this publisher’s download before continuing.");
        bool verify = r.IndexedHash || r.Review!=null || Options.VerifyDownload;
        var ready = PcFile(r);
        var folder = Path.GetDirectoryName(ready)!;
        var pc=CacheDrive(folder);
        if(r.AsVhd) return await PrepareVhd(r,ready,pc,verify,progress,ct);
        var algorithm = r.Hash.Length == 128 ? HashAlgorithmName.SHA512 : HashAlgorithmName.SHA256;
        string? localDigest=null;
        async Task VerifyPc(FileStream input, string? expected)
        {
            await Pause.WaitAsync(ct);
            if (input.Length < 1_048_576 || (r.Size is > 0 && input.Length != r.Size))
                throw new InvalidDataException("The download size is wrong. Move the cached file out of the download folder and retry.");
            ValidateSignature(input, r.Name);
            if (r.BazziteBuild is { } build && BazziteIso.Read(input) != build)
                throw new InvalidDataException("The Bazzite build changed during download. Check for updates again.");
            r.Package?.CheckLayout(input);
            if (!verify) return;
            input.Position = 0;
            using var md5=r.Review?.Md5!=null ? IncrementalHash.CreateHash(HashAlgorithmName.MD5) : null;
            var (digest, count) = await Pump(input, null, input.Length, algorithm, "Verifying PC copy", progress, ct, pc, md5);
            if (md5!=null && !Same(Convert.ToHexStringLower(md5.GetHashAndReset()),r.Review!.Md5))
                throw new InvalidDataException("The publisher’s MD5 does not match this file. No library file was changed.");
            // Only the first read of a reviewed file may create a local baseline.
            if (r.Review!=null) localDigest=digest;
            if (input.Length != count || (expected==null ? r.Review==null : !Same(digest, expected)))
                throw new InvalidDataException("The copy on this PC failed verification. Move the file out of the download folder and try again.");
        }
        if (File.Exists(ready))
        {
            if (File.GetAttributes(ready).HasFlag(FileAttributes.ReparsePoint)) throw new IOException("Unexpected link in the PC cache.");
            await using var saved = OpenRead(ready);
            string? expected = r.Package != null && verify ? await r.Package.Expand(null, true, Pause, progress, ct) : r.Hash;
            if (r.Review!=null)
            {
                var stamp=new FileInfo(ready+".sha256");
                if (!stamp.Exists || stamp.Attributes.HasFlag(FileAttributes.ReparsePoint) || stamp.Length!=64)
                    throw new InvalidDataException("No local checksum for this cached file. Move it out of PC downloads and retry.");
                expected=await File.ReadAllTextAsync(stamp.FullName,ct);
            }
            await VerifyPc(saved, expected);
            return (ready, verify ? expected : null);
        }
        if (r.Package is { } package)
        {
            CheckPcSpace(pc, package.Length);
            Directory.CreateDirectory(folder);
            CheckLocalPath(folder);
            string part = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".part");
            bool created = false;
            try
            {
                string? digest;
                await using (var output = new FileStream(part, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
                    128 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    created = true;
                    digest = await package.Expand(output, verify, Pause, progress, ct);
                    output.Flush(true);
                    await VerifyPc(output, digest);
                }
                await Pause.WaitAsync(ct);
                CheckLocalPath(folder);
                File.Move(part, ready);
                created = false;
                return (ready, digest);
            }
            finally
            {
                if (created)
                {
                    try { CheckLocalPath(folder); File.Delete(part); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                }
            }
        }

        await Pause.WaitAsync(ct);
        if (r.Windows != null && r.Url == "")
            throw new IOException("The cached ISO is missing. Open the download page to get a fresh link.");
        using var request = new HttpRequestMessage(HttpMethod.Get, Web.Https(r.Url));
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(45));
        using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
        bool archive = r.Windows != null && r.Url.StartsWith("https://archive.org/download/", StringComparison.OrdinalIgnoreCase);
        // A declined request affects this download only. Local I/O and
        // integrity failures still stop the queue.
        if (archive && !response.IsSuccessStatusCode)
            throw new HttpRequestException($"Internet Archive returned {(int)response.StatusCode}. Reopen the Windows update to get a link from Massgrave or paste a direct link.", null, response.StatusCode);
        if (r.Windows != null && response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Gone or HttpStatusCode.TooManyRequests)
            throw new HttpRequestException("The Windows mirror declined this link. Open the download page for a fresh link or choose the ISO on your PC.", null, response.StatusCode);
        response.EnsureSuccessStatusCode();
        var final = Web.Https(response.RequestMessage!.RequestUri!.AbsoluteUri);
        if (archive && !WindowsMirror.ArchiveHost(final))
            throw new InvalidDataException("The Windows download left Internet Archive. Check for updates or choose another source.");
        r.Review?.CheckResponse(response);
        var length = response.Content.Headers.ContentLength ?? r.Size;
        if (r.DistroScope!=null && length!=r.Size)
            throw new InvalidDataException("The ISO size differs from the catalog.");
        if (r.Windows != null)
        {
            if (length != null && length != r.Size || response.Content.Headers.ContentType?.MediaType?.StartsWith("text/", StringComparison.OrdinalIgnoreCase) == true)
                throw new InvalidDataException("The link did not return the expected Windows ISO. Paste the direct file link, or choose the ISO on your PC.");
            length = r.Size;
        }
        if (response.StatusCode != HttpStatusCode.OK || length is < 1_048_576 || !Web.ImageContent(response))
            throw new InvalidDataException("The publisher did not return a full disk image.");
        deadline.CancelAfter(Timeout.InfiniteTimeSpan);
        CheckPcSpace(pc, length ?? 1);
        Directory.CreateDirectory(folder);
        CheckLocalPath(folder);
        string temp = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".part");
        bool own = false;
        try
        {
            await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
                128 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                own = true;
                if (!await TryDownloadRanges(response, output, progress, ct))
                {
                    await using var source = await response.Content.ReadAsStreamAsync(ct);
                    var (sent, bytes) = await Pump(source, output, length, verify ? algorithm : null, "Downloading to PC", progress, ct, pc);
                    if (bytes < 1_048_576 || length.HasValue && length != bytes)
                        throw new InvalidDataException("Incomplete download. No library image was changed.");
                    if (r.IndexedHash && !Same(sent, r.Hash))
                        throw new InvalidDataException("The "+(r.Windows!=null ? "Windows " : "")+"ISO failed the indexed SHA-256 check. No library image was changed.");
                    if (r.Review!=null) localDigest=sent;
                    else if (verify && !Same(sent, r.Hash))
                        throw new InvalidDataException("The download failed its published checksum. No library image was changed.");
                }
                // Parallel pieces arrive out of order. Hash the assembled PC
                // file in order before publishing it, as with cached images.
                await Pause.WaitAsync(ct);
                output.Flush(true);
                await VerifyPc(output, r.Review!=null ? localDigest : r.Hash);
            }
            await Pause.WaitAsync(ct);
            CheckLocalPath(folder);
            if (r.Review!=null)
            {
                // A separate SHA-256 protects reuse of this particular PC copy. It
                // cannot substitute for a checksum published by the project.
                await using (var stamp=new FileStream(temp+".sha256",FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    await stamp.WriteAsync(System.Text.Encoding.ASCII.GetBytes(localDigest!),ct);
                if (File.Exists(ready)) throw new IOException("This download already exists. Reopen it to check the PC copy.");
                File.Move(temp+".sha256",ready+".sha256",true);
            }
            File.Move(temp, ready);
            own = false;
            return (ready, r.Review!=null ? localDigest : verify ? r.Hash : null);
        }
        finally
        {
            if (own)
            {
                try { CheckLocalPath(folder); File.Delete(temp); if (r.Review!=null) File.Delete(temp+".sha256"); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    public Task<Installed> Download(DiskFile old, Release r, bool keep, IProgress<Meter> progress, CancellationToken ct) =>
        InstallRelease(old.DirectoryName, old, r, keep, progress, ct);

    static void CheckWindowsTarget(DiskFile old, Release release)
    {
        if (old.Product.Icon != "windows" || release.Windows == null || !release.Available ||
            !WindowsMedia.Compatible(old.Product, old.Name, release.Name))
            throw new InvalidDataException("The target does not match this Windows edition, language, architecture or release branch.");
    }

    // Keep the user's browser download intact. Hold the verified file open for
    // the whole copy, even if the browser saved it under a different name.
    internal async Task<Installed> InstallWindowsFile(DiskFile old, Release r, string source, bool keep,
        IProgress<Meter> progress, CancellationToken ct, string? alongsideFolder = null)
    {
        CheckWindowsTarget(old, r);
        var folder = alongsideFolder ?? old.DirectoryName;
        if (alongsideFolder != null) CheckItem(old, false, metadataOnly: true);
        var replace = alongsideFolder == null ? old : null;
        var dest = Destination(folder, r.Name, replace);
        var info = new FileInfo(source);
        if (!info.Exists || info.Length != r.Size || info.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
            !Same(info.Extension, ".iso") || Same(info.FullName, dest) || Same(info.FullName, old.FullName))
            throw new InvalidDataException("Choose the complete Windows ISO downloaded to your PC. Its size must match the reference.");
        await using var input = OpenRead(info.FullName);
        ValidateSignature(input, r.Name);
        input.Position = 0;
        var (hash, bytes) = await Pump(input, null, input.Length, HashAlgorithmName.SHA256, "Verifying Windows ISO", progress, ct,
            new DriveInfo(Path.GetPathRoot(info.FullName)!));
        if (bytes != r.Size || !Same(hash, r.Hash))
            throw new InvalidDataException("The selected ISO does not match the expected Windows SHA-256. No library image was changed.");
        input.Position = 0;
        return await Stage(input, bytes, folder, r.Name, replace, r.Hash, keep, progress, ct);
    }

    internal async Task<Installed> InstallRelease(string folder, DiskFile? old, Release r, bool keep, IProgress<Meter> progress, CancellationToken ct,
        bool alongside = false)
    {
        await Pause.WaitAsync(ct);
        if (old == null ? r.Package == null && !ExploreCatalog.CanAdd(r) : !old.Product.Matcher.IsMatch(r.CacheName) || old.Product.Id == "other")
            throw new InvalidDataException("This edition requires manual replacement.");
        if (old?.ManualMatch == true && (r.ExploreId != old.Product.Id || !ExploreCatalog.CanAdd(r)))
            throw new InvalidDataException("This release does not match the selected edition.");
        if (old?.Product.Icon == "windows" || r.Windows != null)
            CheckWindowsTarget(old ?? throw new InvalidDataException("Select a Windows image."), r);
        if (old?.BazziteBuild is { } installed && r.BazziteBuild is { } published && installed>published)
            throw new InvalidDataException("The installed Bazzite build is newer. No file was changed.");
        if (old?.Product.Feed is "unraid" or "unraid-iso")
        {
            if (!UnraidInstaller.Matches(r) || DiskImage.IsVhd(old.Name) != r.AsVhd ||
                !old.ManualMatch && Catalog.Compare(r.Version,old.Version)<0)
                throw new InvalidDataException("The Unraid release does not match this installer.");
            if (r.AsVhd) keep=true; // A booted installer can contain persistent data.
        }
        // Retain all edition and publisher checks above, but never give staging
        // an image to replace when the user chose to keep both versions.
        if (alongside)
        {
            CheckItem(old ?? throw new InvalidDataException("Select an existing image."), false, metadataOnly: true);
            old = null;
        }
        Destination(folder, r.TargetName, old);
        if (r.AsVhd && r.TargetSize is long length) CheckSpace(length);
        var (file, digest) = await PreparePc(r, progress, ct);
        var saved = DiskFile.Read(file);
        await Pause.WaitAsync(ct);
        Guard(folder);
        saved.Check();
        var expected = r.AsVhd || r.IndexedHash || r.Review!=null || Options.VerifyDownload && Options.VerifyCopy ? digest : null;
        var result = await CopyImage(file, folder, r.TargetName, old, expected, keep, progress, ct, ImageSettings.Default);
        // A drive read-back by itself only compares the copy with the PC file.
        if (r.AsVhd || !Options.VerifyDownload && !r.IndexedHash || r.Package != null || r.Review!=null) result = result with { Digest = null };
        // Retain the download on any failure, including loss of the drive after commit.
        if (result.Warning != null) return result;
        Guard(folder);
        try
        {
            CheckLocalPath(saved.DirectoryName);
            saved.Check();
            File.Delete(file);
            if (r.AsVhd || r.Review!=null) File.Delete(file+".sha256");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return result with { Warning = "Installed. The PC copy could not be removed. " + e.Message };
        }
        return result;
    }
}
