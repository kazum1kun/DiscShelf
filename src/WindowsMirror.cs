using System.Globalization;
using System.Net;
using System.Text.Json;

namespace DiscShelf;

// The catalog and reference index choose the exact release. The archive
// supplies bytes only, and cannot change the target filename or SHA-256.
internal static class WindowsMirror
{
    const string Host = "https://archive.org/";

    public static bool ArchiveHost(Uri uri) => uri.Scheme == "https" && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
        (uri.Host == "archive.org" || uri.Host.EndsWith(".archive.org", StringComparison.OrdinalIgnoreCase));

    public static string DownloadUrl(string item, string name)
    {
        if (!Regex.IsMatch(item, @"\A[a-zA-Z0-9][a-zA-Z0-9_.-]{0,180}\z") ||
            !Regex.IsMatch(name, @"\A[a-zA-Z0-9][a-zA-Z0-9_.-]{0,190}\.iso\z", RegexOptions.IgnoreCase))
            throw new InvalidDataException("Unexpected Windows archive path.");
        return Host + "download/" + item + "/" + name;
    }

    // Monthly archive identifiers use the actual build, not just the feature
    // version. Always confirm the ISO in the item's file list before offering it.
    static string? Item(Product product, string name, string version, string build)
    {
        var fields = product.Matcher.Match(name).Groups;
        string Group(string key) => fields[key].Value.ToLowerInvariant();
        if (Group("lang") != "en-us") return null;
        string arch = Group("arch");
        if (product.Id == "w10" && version == "22H2.202510")
            return Group("edition") switch
            {
                "consumer" when arch == "x64" => "archive_20260927_180549-en-us_windows_10_consumer_editions_-20260927_180549-b3d4",
                "business" => "windows-10-business-editions-version-22h2-updated-oct-2025-en-us",
                _ => null
            };
        if (arch != "x64" || !Regex.IsMatch(build, @"\A\d{4,6}\.\d{1,6}\z") ||
            !DateTime.TryParseExact(version.Split('.').Last(), "yyyyMM", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var date)) return null;
        string prefix = "MVS_" + date.ToString("MMM_yyyy", CultureInfo.InvariantCulture) + "_";
        return product.Id switch
        {
            "w11" when Group("edition") == "consumer" => prefix + build + "_x64_SVFSFX",
            "server" => prefix + "SRV_" + Group("v") + "_" + build + "_SVFSFX",
            _ => null
        };
    }

    static string? Value(JsonElement file, string key) =>
        file.TryGetProperty(key, out var property) && property.ValueKind == JsonValueKind.String ? property.GetString() : null;

    internal static async Task<string> Find(HttpClient client, Product product, string name, string version,
        string build, long size, string sha1, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var item = Item(product, name, version, build);
        if (item == null || !Regex.IsMatch(sha1, @"\A[a-fA-F0-9]{40}\z")) return "";
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, Host + "metadata/" + item + "/files");
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (response.StatusCode != HttpStatusCode.OK ||
                response.RequestMessage?.RequestUri is not { } final || !ArchiveHost(final)) return "";
            await response.Content.LoadIntoBufferAsync(1_000_000, timeout.Token);
            using var data = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(timeout.Token));
            if (data.RootElement.ValueKind != JsonValueKind.Object ||
                !data.RootElement.TryGetProperty("result", out var files) || files.ValueKind != JsonValueKind.Array) return "";

            bool found = false;
            foreach (var file in files.EnumerateArray())
            {
                ct.ThrowIfCancellationRequested();
                if (file.ValueKind != JsonValueKind.Object || Value(file, "name") != name) continue;
                // SHA-1 is an extra metadata cross-check only. PreparePc requires
                // the independently indexed SHA-256 for every Windows download.
                if (found || file.TryGetProperty("private", out _) || Value(file, "source") != "original" ||
                    Value(file, "size") != size.ToString(CultureInfo.InvariantCulture) ||
                    !sha1.Equals(Value(file, "sha1"), StringComparison.OrdinalIgnoreCase)) return "";
                found = true;
            }
            return found ? DownloadUrl(item, name) : "";
        }
        catch (Exception e) when (!ct.IsCancellationRequested &&
            e is HttpRequestException or IOException or JsonException or OperationCanceledException)
        {
            // Missing or delayed uploads must leave the verified browser route usable.
            return "";
        }
    }
}
