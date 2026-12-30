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
        if (!r.Available || !Regex.IsMatch(r.Hash, @"\A(?:[a-fA-F0-9]{64}|[a-fA-F0-9]{128})\z") ||
            !Regex.IsMatch(r.Name, @"\A[a-zA-Z0-9][a-zA-Z0-9_+.-]{1,190}\.iso\z"))
            throw new InvalidDataException("The selected release has no usable checksum or filename.");
        return Path.Combine(DownloadFolder, r.Hash[..24].ToLowerInvariant(), r.Name);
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

    // This stage never opens a source or destination file on the removable drive.
    public async Task<string> DownloadToPc(Release r, IProgress<Meter> progress, CancellationToken ct) =>
        (await PreparePc(r, progress, ct)).Path;

    async Task<(string Path, string? Hash)> PreparePc(Release r, IProgress<Meter> progress, CancellationToken ct)
    {
        await Pause.WaitAsync(ct);
        bool verify = Options.VerifyDownload;
        var ready = PcFile(r);
        var folder = Path.GetDirectoryName(ready)!;
        var pc = new DriveInfo(Path.GetPathRoot(ready)!);
        if (pc.DriveType != DriveType.Fixed || (Same(pc.Name, Drive.Name) && !Same(pc.Name, Path.GetPathRoot(Environment.SystemDirectory))))
            throw new IOException("The PC cache must be on an internal drive. Check the local application data location.");
        CheckLocalPath(folder);
        var algorithm = r.Hash.Length == 128 ? HashAlgorithmName.SHA512 : HashAlgorithmName.SHA256;
        async Task VerifyPc(FileStream input, string? expected)
        {
            await Pause.WaitAsync(ct);
            if (input.Length < 1_048_576 || (r.Size is > 0 && input.Length != r.Size))
                throw new InvalidDataException("The download size is wrong. Move the cached file out of the download folder and retry.");
            ValidateSignature(input, r.Name);
            r.Package?.CheckLayout(input);
            if (!verify) return;
            input.Position = 0;
            var (digest, count) = await Pump(input, null, input.Length, algorithm, "Verifying PC copy", progress, ct, pc);
            if (input.Length != count || expected == null || !Same(digest, expected))
                throw new InvalidDataException("The copy on this PC failed verification. Move the file out of the download folder and try again.");
        }
        if (File.Exists(ready))
        {
            if (File.GetAttributes(ready).HasFlag(FileAttributes.ReparsePoint)) throw new IOException("Unexpected link in the PC cache.");
            await using var saved = OpenRead(ready);
            string? expected = r.Package != null && verify ? await r.Package.Expand(null, true, Pause, progress, ct) : r.Hash;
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
        using var request = new HttpRequestMessage(HttpMethod.Get, Web.Https(r.Url));
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(45));
        using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
        response.EnsureSuccessStatusCode();
        Web.Https(response.RequestMessage!.RequestUri!.AbsoluteUri);
        var length = response.Content.Headers.ContentLength;
        if (response.StatusCode != HttpStatusCode.OK || length is < 1_048_576 ||
            response.Content.Headers.ContentType?.MediaType?.StartsWith("text/", StringComparison.OrdinalIgnoreCase) == true)
            throw new InvalidDataException("The publisher did not return a full disk image.");
        deadline.CancelAfter(Timeout.InfiniteTimeSpan);
        CheckPcSpace(pc, length ?? 1);
        Directory.CreateDirectory(folder);
        CheckLocalPath(folder);
        string temp = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".part");
        bool own = false;
        try
        {
            await using var source = await response.Content.ReadAsStreamAsync(ct);
            await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
                128 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                own = true;
                var (sent, bytes) = await Pump(source, output, length, verify ? algorithm : null, "Downloading to PC", progress, ct, pc);
                if (bytes < 1_048_576 || length.HasValue && length != bytes)
                    throw new InvalidDataException("Incomplete download. No library image was changed.");
                if (verify && !Same(sent, r.Hash))
                    throw new InvalidDataException("The download failed its published checksum. No library image was changed.");
                output.Flush(true);
                await VerifyPc(output, r.Hash);
            }
            await Pause.WaitAsync(ct);
            CheckLocalPath(folder);
            File.Move(temp, ready);
            own = false;
            return (ready, verify ? r.Hash : null);
        }
        finally
        {
            if (own)
            {
                try { CheckLocalPath(folder); File.Delete(temp); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    public Task<Installed> Download(DiskFile old, Release r, bool keep, IProgress<Meter> progress, CancellationToken ct) =>
        InstallRelease(old.DirectoryName, old, r, keep, progress, ct);

    internal async Task<Installed> InstallRelease(string folder, DiskFile? old, Release r, bool keep, IProgress<Meter> progress, CancellationToken ct)
    {
        await Pause.WaitAsync(ct);
        if (old == null ? r.Package == null : !old.Product.Matcher.IsMatch(r.Name) || old.Product.Id == "other")
            throw new InvalidDataException("This edition requires manual replacement.");
        Destination(folder, r.Name, old);
        var (file, digest) = await PreparePc(r, progress, ct);
        var saved = DiskFile.Read(file);
        await Pause.WaitAsync(ct);
        Guard(folder);
        saved.Check();
        var expected = Options.VerifyDownload && Options.VerifyCopy ? digest : null;
        var result = await Import(file, folder, old, expected, keep, progress, ct);
        // A drive read-back by itself only compares the copy with the PC file.
        if (!Options.VerifyDownload || r.Package != null) result = result with { Digest = null };
        // Retain the download on any failure, including loss of the drive after commit.
        if (result.Warning != null) return result;
        Guard(folder);
        try
        {
            CheckLocalPath(saved.DirectoryName);
            saved.Check();
            File.Delete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return result with { Warning = "Installed. The PC copy could not be removed. " + e.Message };
        }
        return result;
    }
}
