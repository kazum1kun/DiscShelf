using System.IO.Compression;
using System.Net;
using System.Text;

namespace DiscShelf;

// Synthetic, non-bootable test images. Exercise both official package shapes
// without storing or redistributing any PassMark binaries.
internal sealed class MemTestFixture : HttpMessageHandler
{
    public int Packages;
    public string UsbBuild = "1010", IsoBuild = "1008";
    public bool External { get; set; }
    public bool Corrupt { get; set; }
    public bool Duplicate { get; set; }
    public bool NoBoot { get; set; }
    public static byte[] Image(bool usb, string build)
    {
        byte[] data = new byte[2 * 1024 * 1024];
        if (usb)
        {
            data[510] = 0x55;
            data[511] = 0xaa;
            "EFI PART"u8.CopyTo(data.AsSpan(512));
        }
        else
        {
            "CD001"u8.CopyTo(data.AsSpan(32769));
            "EL TORITO SPECIFICATION"u8.CopyTo(data.AsSpan(34823));
        }
        "BOOTX64 EFI"u8.CopyTo(data.AsSpan(40000));
        Encoding.Unicode.GetBytes("PassMark MemTest86 V12.0 Free\0").CopyTo(data, 45000);
        Encoding.Unicode.GetBytes("\0" + build + "\0%s %s (Build: %s)").CopyTo(data, 46000);
        return data;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var url = request.RequestUri!;
        if (url.Scheme != "https" || url.Host != "www.memtest86.com") throw new Exception("Unexpected host.");
        var reply = new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request };
        if (url.AbsoluteUri == MemTestPackage.UsbPage || url.AbsoluteUri == MemTestPackage.IsoPage)
        {
            string source = External ? "https://example.com/" : "";
            string type = url.AbsoluteUri == MemTestPackage.UsbPage ? "usb" : "iso";
            reply.Content = new StringContent($"<a href='downloads/memtest86-usb-11.7.2000.zip'>Old</a><a href=\"{source}downloads/memtest86-{type}.zip\">Free</a>");
            return Task.FromResult(reply);
        }
        bool usb = url.AbsolutePath == "/downloads/memtest86-usb.zip";
        if (!usb && url.AbsolutePath != "/downloads/memtest86-iso.zip") throw new Exception("Unexpected package.");
        if (request.Headers.Referrer?.AbsoluteUri != (usb ? MemTestPackage.UsbPage : MemTestPackage.IsoPage))
            throw new Exception("Incorrect source page.");
        Packages++;
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            // The cache key covers the whole ZIP, including ignored entries.
            var timestamp = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
            for (int i = 0; i < (Duplicate ? 2 : 1); i++)
            {
                var entry = zip.CreateEntry(usb ? "memtest86-usb.img" : "memtest86-iso.iso");
                entry.LastWriteTime = timestamp;
                using var output = entry.Open();
                var image = Image(usb, usb ? UsbBuild : IsoBuild);
                if (NoBoot) image[40000] = 0;
                output.Write(image);
            }
            zip.CreateEntry("../ignored.exe").LastWriteTime = timestamp;
        }
        var data = ms.ToArray();
        if (Corrupt) data[data.AsSpan().IndexOf("PK\u0001\u0002"u8) + 16] ^= 1;
        reply.Content = new ByteArrayContent(data);
        return Task.FromResult(reply);
    }
}
