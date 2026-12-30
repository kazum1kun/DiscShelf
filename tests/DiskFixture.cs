using System.Buffers.Binary;
using System.IO.Compression;
using ICSharpCode.SharpZipLib.BZip2;
using ICSharpCode.SharpZipLib.Checksum;

namespace DiscShelf;

// Synthetic sector data. These fixtures contain no operating system files.
internal static class DiskFixture
{
    public const string Fyde="FydeOS_for_PC_iris_v23.2-io.bin.zip";
    public const string Steam="steamdeck-oobe-repair-20260707.10-3.8.14.img.bz2";
    public static byte[] Image()
    {
        byte[] image=new byte[2*1024*1024];
        new Random(515).NextBytes(image.AsSpan(1024));
        image[510]=0x55; image[511]=0xaa;
        image[450]=0xee; image[454]=1;
        BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(458),image.Length/512-1);
        "EFI PART"u8.CopyTo(image.AsSpan(512));
        image[522]=1; // GPT revision 1.0
        image[524]=92; image[536]=1;
        BinaryPrimitives.WriteInt64LittleEndian(image.AsSpan(544),image.Length/512-1);
        image[552]=34;
        BinaryPrimitives.WriteInt64LittleEndian(image.AsSpan(560),image.Length/512-34);
        var crc=new Crc32();
        crc.Update(new ArraySegment<byte>(image,512,92));
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(528),(uint)crc.Value);
        return image;
    }
    public static byte[] Zip(byte[] raw, string? member=null)
    {
        using var buffer=new MemoryStream();
        using(var zip=new ZipArchive(buffer,ZipArchiveMode.Create,true))
        {
            var file=zip.CreateEntry(member ?? Path.GetFileNameWithoutExtension(Fyde),CompressionLevel.NoCompression);
            file.LastWriteTime=new DateTimeOffset(2026,12,1,0,0,0,TimeSpan.Zero);
            using var entry=file.Open();
            entry.Write(raw);
        }
        return buffer.ToArray();
    }
    public static byte[] Bazzite(string stamp="2026051507445300")
    {
        var iso=new byte[2*1024*1024];
        var pvd=iso.AsSpan(32768,2048);
        "\u0001CD001\u0001"u8.CopyTo(pvd);
        pvd.Slice(40,32).Fill(32);
        "Bazzite-Live"u8.CopyTo(pvd[40..]);
        BinaryPrimitives.WriteInt32LittleEndian(pvd[80..],iso.Length/2048);
        BinaryPrimitives.WriteInt32BigEndian(pvd[84..],iso.Length/2048);
        BinaryPrimitives.WriteInt16LittleEndian(pvd[128..],2048);
        BinaryPrimitives.WriteInt16BigEndian(pvd[130..],2048);
        System.Text.Encoding.ASCII.GetBytes(stamp).CopyTo(pvd[813..]);
        return iso;
    }
    public static byte[] Bzip(byte[] raw)
    {
        using var buffer=new MemoryStream();
        for(int i=0;i<2;i++)
        {
            using var member=new BZip2OutputStream(buffer,3){IsStreamOwner=false};
            member.Write(raw,i*(raw.Length/2),raw.Length/2);
        }
        return buffer.ToArray();
    }
}
