using DiscShelf;
using System.Net;
using System.Security.Cryptography;

partial class Tests
{
    const string W11March = "en-us_windows_11_consumer_editions_version_25h2_updated_march_2026_x64_dvd_a1cf6c36.iso";
    const string W11November = "en-us_windows_11_consumer_editions_version_25h2_updated_nov_2025_x64_dvd_4ace2901.iso";
    const string WServer = "en-us_windows_server_2025_updated_march_2026_x64_dvd_8e06425a.iso";
    public static async Task WindowsLive()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var feeds = new Feeds(timeout.Token);
        string[] names = [
            "en_windows_7_ultimate_with_sp1_x64_dvd_u_677332.iso",
            "en_windows_vista_sp2_x64_dvd_342267.iso",
            "en_windows_vista_with_sp2_x86_dvd_342266.iso",
            "en_windows_xp_professional_with_service_pack_3_x86_cd_vl_x14-73974.iso",
            "en_windows_8_x64_dvd_915440.iso",
            "en_windows_8.1_with_update_x64_dvd_6051480.iso",
            "en-us_windows_10_consumer_editions_version_22h2_updated_oct_2025_x64_dvd_38efd00d.iso",
            "en-us_windows_10_iot_enterprise_ltsc_2021_x64_dvd_257ad90f.iso",
            W11March, W11November, WServer
        ];
        int failures = 0;
        foreach (string name in names)
        {
            var p = Catalog.Identify(name);
            try
            {
                var release = await feeds.Check(p, name);
                bool valid = release.Available && release.Windows != null && release.Hash.Length == 64 &&
                    WindowsMedia.Compatible(p, name, release.Name);
                Console.WriteLine($"{(valid ? "PASS" : "FAIL")} {p.Title} {p.VersionOf(name)} -> {release.Name} {release.Size} {release.Hash[..Math.Min(12,release.Hash.Length)]} {(valid ? "" : release.Note)}");
                if (!valid) failures++;
            }
            catch (Exception e) { Console.WriteLine("FAIL " + name + " " + e.Message); failures++; }
        }
        if (failures != 0) throw new Exception("Failed Windows metadata checks: " + failures);
    }
}
