using System.Security.Cryptography;
using System.Text;

namespace DiscShelf;

public sealed partial class Library
{
    // The original name, size and last write time survive our moves to and from
    // Trash. Keep the key short even for long filenames. Never rename the ISO.
    static string MatchPath(string bin, string name, long length, DateTime modified)
    {
        string key = FormattableString.Invariant($"{name.ToUpperInvariant()}\n{length}\n{modified.Ticks}");
        return Path.Combine(bin, "iso-match-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))) + ".txt");
    }

    const string MatchHeader = "DiscShelf ISO 1\n";

    static Product? ReadChoice(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Attributes.HasFlag(FileAttributes.ReparsePoint) || info.Length is < 1 or > 256) return null;
        using var input = File.OpenRead(path);
        if (input.Length != info.Length) return null;
        var bytes = new byte[info.Length];
        input.ReadExactly(bytes);
        var text = Encoding.UTF8.GetString(bytes);
        if (!text.StartsWith(MatchHeader, StringComparison.Ordinal)) return null;
        string id = text[MatchHeader.Length..];
        // A drive supplies only a catalog ID. Never accept patterns, links or
        // download instructions from an imported file or its metadata.
        return ExploreCatalog.IsoEdition(id);
    }

    internal static Product? ReadMatch(DiskFile file)
    {
        if (!Same(Path.GetExtension(file.Name), ".iso")) return null;
        try
        {
            var bin = new DirectoryInfo(file.Trashed ? file.DirectoryName : Path.Combine(file.DirectoryName, Bin));
            if (!bin.Exists || bin.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
            return ReadChoice(MatchPath(bin.FullName, file.Name, file.Length, file.Modified));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    string? StageMatch(DiskFile staged, string name, DiskFile? old, Product? choice)
    {
        string bin = staged.DirectoryName;
        var modified = staged.Modified;
        bool SameCopyExists() =>
            old != null && Same(old.Name, name) && old.Length == staged.Length && old.Modified == modified ||
            new DirectoryInfo(bin).EnumerateFiles("*-" + name + ".removed").Any(f =>
                !f.Attributes.HasFlag(FileAttributes.ReparsePoint) && f.Length == staged.Length && f.LastWriteTimeUtc == modified);

        // FAT timestamps can coincide on successive copies of the same size.
        // Disambiguate only the unpublished copy, including when reverting to
        // automatic detection while the old choice is still in Trash.
        for (int i = 0; i < 16; i++)
        {
            var path = MatchPath(bin, name, staged.Length, modified);
            if (!File.Exists(path) && (choice == null || !SameCopyExists()))
            {
                if (choice == null) return null;
                Guard(bin);
                using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                output.Write(Encoding.UTF8.GetBytes(MatchHeader + choice.Id));
                output.Flush(true);
                return path;
            }
            Guard(bin);
            File.SetLastWriteTimeUtc(staged.FullName, modified.AddSeconds(2));
            modified = File.GetLastWriteTimeUtc(staged.FullName);
        }
        throw new IOException("Cannot save a distinct ISO match. Try again in a moment.");
    }

    void RemoveMatch(string path, Product choice)
    {
        try
        {
            Guard(Path.GetDirectoryName(path)!);
            if (ReadChoice(path) == choice) File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* An unused record cannot match a new import. */ }
    }
}
