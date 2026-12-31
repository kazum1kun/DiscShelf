using System.Security.Cryptography;
using System.Text;

namespace DiscShelf;

internal sealed record ImageSettings(Product? Choice = null, bool Pinned = false, string VersionLabel = "")
{
    internal static readonly ImageSettings Default = new();
    internal const int MaxLabel = 32;
    internal bool ValidFor(string name) =>
        VersionLabel.Length <= MaxLabel && !VersionLabel.Any(char.IsControl) &&
        (Choice == null || ExploreCatalog.Supports(Choice) && (ExploreEntry.FixedVhd(Choice) ?
            DiskImage.IsVhd(name) : name.EndsWith(".iso", StringComparison.OrdinalIgnoreCase)));

    internal ImageSettings ForFile(string name)
    {
        var settings = this with { VersionLabel = VersionLabel.Trim() };
        if (!settings.ValidFor(name)) throw new InvalidDataException("Check the selected edition and version label.");
        if (Choice != null && Catalog.Identify(name) == Choice) settings = settings with { Choice = null };
        return settings;
    }
}

public sealed partial class Library
{
    // The original name, size and last write time survive our moves to and from
    // Trash. Keep the key short even for long filenames. Never rename the image.
    static string MatchPath(string bin, string name, long length, DateTime modified)
    {
        string key = FormattableString.Invariant($"{name.ToUpperInvariant()}\n{length}\n{modified.Ticks}");
        var prefix = Same(Path.GetExtension(name), ".iso") ? "iso-match-" : "image-";
        return Path.Combine(bin, prefix + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))) + ".txt");
    }

    const string MatchHeader = "DiscShelf ISO 1\n";
    const string SettingsHeader = "DiscShelf image 2";

    static string EncodeSettings(ImageSettings settings) =>
        !settings.Pinned && settings.VersionLabel == "" && settings.Choice != null && !ExploreEntry.FixedVhd(settings.Choice)
            ? MatchHeader + settings.Choice.Id
            : $"{SettingsHeader}\n{settings.Choice?.Id}\n{(settings.Pinned ? 1 : 0)}\n{settings.VersionLabel}";

    // null means an invalid or unrecognized record. Never overwrite one.
    static ImageSettings? ReadRecord(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) return ImageSettings.Default;
        if (info.Attributes.HasFlag(FileAttributes.ReparsePoint) || info.Length is < 1 or > 256) return null;
        using var input = File.OpenRead(path);
        if (input.Length != info.Length) return null;
        var bytes = new byte[info.Length];
        input.ReadExactly(bytes);
        var text = Encoding.UTF8.GetString(bytes);
        // 1.8 records only stored the ISO catalog ID. Neither format supplies
        // filenames, publisher URLs or anything used for release comparisons.
        if (text.StartsWith(MatchHeader, StringComparison.Ordinal))
            return ExploreCatalog.IsoEdition(text[MatchHeader.Length..]) is { } choice ? new(choice) : null;
        if (text.Split('\n') is not [SettingsHeader, var id, "0" or "1", var label] fields) return null;
        var product = ExploreCatalog.ImageEdition(id);
        if (product == null && id != "") return null;
        var settings = new ImageSettings(product, fields[2] == "1", label);
        return settings != ImageSettings.Default ? settings : null;
    }

    internal static ImageSettings ReadSettings(DiskFile file)
    {
        try
        {
            var bin = new DirectoryInfo(file.Trashed ? file.DirectoryName : Path.Combine(file.DirectoryName, Bin));
            if (bin.Exists && !bin.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
                ReadRecord(MatchPath(bin.FullName, file.Name, file.Length, file.Modified)) is { } settings &&
                settings.ValidFor(file.Name)) return settings;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return ImageSettings.Default;
    }

    void CheckSettings(DiskFile file)
    {
        var bin = Path.Combine(file.DirectoryName, Bin);
        if (Directory.Exists(bin)) Guard(bin);
        if (ReadRecord(MatchPath(bin, file.Name, file.Length, file.Modified)) != file.Settings)
            throw new IOException("The image settings changed or could not be read. Rescan before continuing.");
    }

    internal void SaveSettings(DiskFile file, ImageSettings settings)
    {
        CheckItem(file, false, metadataOnly: true);
        settings = settings.ForFile(file.Name);
        CheckSettings(file);
        if (settings == file.Settings) return;
        if (settings.Choice != null && settings.Choice != file.Settings.Choice && DiskImage.IsVhd(file.Name))
        {
            using var source = OpenRead(file.FullName);
            DiskImage.CheckFixed(source);
        }
        string bin = Storage(file.DirectoryName);
        string path = MatchPath(bin, file.Name, file.Length, file.Modified);
        if (IdenticalBackup(bin, file.Name, file.Length, file.Modified))
            throw new IOException("Another copy with this exact filename, size and date is in Trash. Restore or move it before editing.");
        if (settings == ImageSettings.Default)
        {
            CheckSettings(file);
            File.Delete(path);
            return;
        }
        string temp = Path.Combine(bin, Guid.NewGuid().ToString("N") + ".tmp");
        bool created = false;
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                output.Write(Encoding.UTF8.GetBytes(EncodeSettings(settings)));
                output.Flush(true);
            }
            CheckItem(file, false, metadataOnly: true);
            CheckSettings(file);
            File.Move(temp, path, overwrite: file.Settings != ImageSettings.Default);
            created = false;
        }
        finally
        {
            if (created)
            {
                try { Guard(bin); File.Delete(temp); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    static bool IdenticalBackup(string bin, string name, long length, DateTime modified) =>
        new DirectoryInfo(bin).EnumerateFiles("*-" + name + ".removed").Any(f =>
            !f.Attributes.HasFlag(FileAttributes.ReparsePoint) && f.Length == length && f.LastWriteTimeUtc == modified);

    string? StageMatch(DiskFile staged, string name, DiskFile? old, ImageSettings settings)
    {
        string bin = staged.DirectoryName;
        var modified = staged.Modified;
        bool SameCopyExists() =>
            old != null && Same(old.Name, name) && old.Length == staged.Length && old.Modified == modified ||
            IdenticalBackup(bin, name, staged.Length, modified);

        // FAT timestamps can coincide on successive copies of the same size.
        // Disambiguate only the unpublished copy, including when reverting to
        // automatic detection while the old choice is still in Trash.
        for (int i = 0; i < 16; i++)
        {
            var path = MatchPath(bin, name, staged.Length, modified);
            if (!File.Exists(path) && !SameCopyExists())
            {
                if (settings == ImageSettings.Default) return null;
                Guard(bin);
                using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                output.Write(Encoding.UTF8.GetBytes(EncodeSettings(settings)));
                output.Flush(true);
                return path;
            }
            Guard(bin);
            File.SetLastWriteTimeUtc(staged.FullName, modified.AddSeconds(2));
            modified = File.GetLastWriteTimeUtc(staged.FullName);
        }
        throw new IOException("Cannot save distinct settings for this copy. Try again in a moment.");
    }

    void RemoveMatch(string path, ImageSettings settings)
    {
        try
        {
            Guard(Path.GetDirectoryName(path)!);
            if (ReadRecord(path) == settings) File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* An unused record cannot match a new import. */ }
    }
}
