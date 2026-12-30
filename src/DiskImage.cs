using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using ICSharpCode.SharpZipLib;
using ICSharpCode.SharpZipLib.BZip2;
using ICSharpCode.SharpZipLib.Checksum;

namespace DiscShelf;

// Only the named raw PC disk images are eligible. Stream the disk sectors directly
// into a fixed VHD. Never unpack a path from an archive or run an imaging tool.
internal static class DiskImage
{
    internal const long MaxBytes = 64L * 1024 * 1024 * 1024;
    internal static bool IsVhd(string name) => name.EndsWith(".vhd",StringComparison.OrdinalIgnoreCase);
    internal static bool IsSource(string name) =>
        (name.EndsWith(".bin.zip",StringComparison.OrdinalIgnoreCase) ||
         name.EndsWith(".img.zip",StringComparison.OrdinalIgnoreCase) ||
         name.EndsWith(".img.bz2",StringComparison.OrdinalIgnoreCase)) &&
        name==Path.GetFileName(name) && Catalog.Identify(name).Archive;

    internal static string MemberName(string name) => Catalog.Identify(name).Id switch
    {
        "unraid" => "install-user.img",
        "unraid-online" => "install-user-minimal.img",
        _ => Path.GetFileNameWithoutExtension(name)
    };

    internal static string VhdName(string name)
    {
        if (!IsSource(name)) throw new InvalidDataException("Choose a supported SteamOS, FydeOS or Unraid disk archive.");
        return name[..^8]+".vhd";
    }

    static bool ValidSize(long size) => size is >= 1_048_576 and <= MaxBytes && size%512==0;

    // A small range request can give us the expanded ZIP64 size before download.
    // This is a hint only. Also check the central directory and every decoded byte.
    internal static long? ZipDiskLength(ReadOnlySpan<byte> data,string name)
    {
        if(data.Length<30 || !data.StartsWith("PK\x03\x04"u8) || (BinaryPrimitives.ReadUInt16LittleEndian(data[6..])&9)!=0) return null;
        int names=BinaryPrimitives.ReadUInt16LittleEndian(data[26..]), extra=BinaryPrimitives.ReadUInt16LittleEndian(data[28..]);
        if(30+names+extra>data.Length || Encoding.UTF8.GetString(data.Slice(30,names))!=MemberName(name)) return null;
        long size=BinaryPrimitives.ReadUInt32LittleEndian(data[22..]);
        if(size==uint.MaxValue)
        {
            var fields=data.Slice(30+names,extra);
            while(fields.Length>=4)
            {
                int id=BinaryPrimitives.ReadUInt16LittleEndian(fields), count=BinaryPrimitives.ReadUInt16LittleEndian(fields[2..]);
                if(count>fields.Length-4) return null;
                if(id==1 && count>=8) { size=BinaryPrimitives.ReadInt64LittleEndian(fields[4..]); break; }
                fields=fields[(4+count)..];
            }
        }
        return ValidSize(size) ? size : null;
    }

    static long MinimumDiskLength(ReadOnlySpan<byte> start)
    {
        if(start.Length<1024 || start[510]!=0x55 || start[511]!=0xaa)
            throw new InvalidDataException("The archive does not contain a partitioned USB disk.");
        if(start[512..].StartsWith("EFI PART"u8))
        {
            var gpt=start[512..];
            uint size=BinaryPrimitives.ReadUInt32LittleEndian(gpt[12..]);
            ulong alternate=BinaryPrimitives.ReadUInt64LittleEndian(gpt[32..]);
            if(size is <92 or >512 || BinaryPrimitives.ReadUInt64LittleEndian(gpt[24..])!=1 ||
                alternate is < 33 or >= MaxBytes/512)
                throw new InvalidDataException("Invalid GPT disk size or header.");
            var copy=gpt[..(int)size].ToArray();
            uint expected=BinaryPrimitives.ReadUInt32LittleEndian(copy.AsSpan(16));
            Array.Clear(copy,16,4);
            var crc=new Crc32();
            crc.Update(copy);
            if(crc.Value!=expected) throw new InvalidDataException("The GPT header checksum does not match.");
            return ((long)alternate+1)*512;
        }
        long end=0;
        for(int i=0;i<4;i++)
        {
            var entry=start.Slice(446+i*16,16);
            if(entry[4]==0) continue;
            long first=BinaryPrimitives.ReadUInt32LittleEndian(entry[8..]), sectors=BinaryPrimitives.ReadUInt32LittleEndian(entry[12..]);
            if(entry[4]==0xee || entry[0] is not (0 or 0x80) || first==0 || sectors==0)
                throw new InvalidDataException("The disk partition table is incomplete.");
            end=Math.Max(end,(first+sectors)*512);
        }
        if(end==0 || end>MaxBytes) throw new InvalidDataException("No valid USB partitions were found.");
        return end;
    }

    internal static void CheckFixed(FileStream file,long? expected=null)
    {
        long bytes=file.Length-FixedVhd.FooterSize;
        if(!ValidSize(bytes) || (expected!=null && expected!=bytes))
            throw new InvalidDataException("Unexpected virtual disk size.");
        Span<byte> header=stackalloc byte[1024];
        file.Position=0;
        file.ReadExactly(header);
        if(bytes<MinimumDiskLength(header)) throw new InvalidDataException("The virtual disk is truncated.");
        Span<byte> end=stackalloc byte[FixedVhd.FooterSize];
        file.Position=bytes;
        file.ReadExactly(end);
        uint check=BinaryPrimitives.ReadUInt32BigEndian(end[64..]);
        end.Slice(64,4).Clear();
        uint total=0;
        foreach(byte b in end) total+=b;
        if(!end.StartsWith("conectix"u8) || BinaryPrimitives.ReadInt64BigEndian(end[40..])!=bytes ||
            BinaryPrimitives.ReadInt64BigEndian(end[48..])!=bytes || BinaryPrimitives.ReadUInt32BigEndian(end[60..])!=2 ||
            ~total!=check) throw new InvalidDataException("The fixed VHD footer is damaged.");
    }

    internal static async Task<string> Expand(FileStream archive,string name,FileStream output,long? expected,
        Action<long> checkSpace,TransferPause pause,IProgress<Meter> progress,CancellationToken ct)
    {
        if(!IsSource(name)) throw new InvalidDataException("Unsupported disk archive.");
        archive.Position=0;
        long written=0, required=0, nextSpaceCheck=0, last=0;
        long? progressSize=expected;
        var watch=Stopwatch.StartNew();
        var chunk=new byte[512*1024];
        using var sha=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        string step="Creating fixed VHD";
        var stamp=new DateTime(2000,1,1);
        var prefix=new byte[1024];
        async Task Decode(Stream disk,Crc32? crc)
        {
            while(true)
            {
                await pause.WaitAsync(ct, watch);
                int n=disk.Read(chunk,0,chunk.Length);
                if(n==0) break;
                if(written+n>(expected ?? MaxBytes) || written+n>MaxBytes)
                    throw new InvalidDataException("The expanded disk exceeds its allowed size.");
                if(written<prefix.Length)
                {
                    Array.Copy(chunk,0,prefix,(int)written,Math.Min(n,prefix.Length-(int)written));
                    if(written+n>=prefix.Length)
                    {
                        required=MinimumDiskLength(prefix);
                        if(prefix.AsSpan(512).StartsWith("EFI PART"u8)) progressSize??=required;
                        if(expected!=null && required>expected) throw new InvalidDataException("The disk partitions exceed the image length.");
                        checkSpace(Math.Max(required,expected ?? 0)-written+FixedVhd.FooterSize);
                    }
                }
                if(written>=nextSpaceCheck)
                {
                    checkSpace(n+FixedVhd.FooterSize);
                    nextSpaceCheck=written+16L*1024*1024;
                }
                await pause.WaitAsync(ct, watch);
                crc?.Update(new ArraySegment<byte>(chunk,0,n));
                sha.AppendData(chunk,0,n);
                await output.WriteAsync(chunk.AsMemory(0,n),ct);
                written+=n;
                if(watch.ElapsedMilliseconds-last>=160)
                {
                    last=watch.ElapsedMilliseconds;
                    // GPT gives the minimum span. A valid image may contain trailing padding.
                    if(written>progressSize) progressSize=null;
                    progress.Report(new(step,written,progressSize+FixedVhd.FooterSize,written/watch.Elapsed.TotalSeconds));
                }
            }
        }

        progress.Report(new(step,0,expected+FixedVhd.FooterSize,0));
        if(name.EndsWith(".zip",StringComparison.OrdinalIgnoreCase))
        {
            using var zip=new ZipArchive(archive,ZipArchiveMode.Read,true);
            if(zip.Entries.Count!=1 || !zip.Entries[0].FullName.Equals(MemberName(name),StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Expected one matching disk image in the ZIP.");
            var entry=zip.Entries[0];
            if(!ValidSize(entry.Length) || expected!=null && expected!=entry.Length)
                throw new InvalidDataException("Invalid disk length or alignment.");
            progressSize=expected=entry.Length;
            checkSpace(entry.Length+FixedVhd.FooterSize);
            stamp=entry.LastWriteTime.DateTime;
            var crc=new Crc32();
            using var disk=entry.Open();
            await Decode(disk,crc);
            if(crc.Value!=entry.Crc32) throw new InvalidDataException("The disk ZIP failed its CRC check.");
        }
        else
        {
            // Parallel bzip2 writers can concatenate several complete streams.
            // Decode each member through its end marker and CRC, including the last.
            try
            {
                while(archive.Position<archive.Length)
                {
                    await pause.WaitAsync(ct, watch);
                    long before=archive.Position;
                    if(archive.ReadByte()!='B' || archive.ReadByte()!='Z' || archive.ReadByte()!='h' || archive.ReadByte() is < '1' or > '9')
                        throw new InvalidDataException("Invalid SteamOS bzip2 stream.");
                    archive.Position=before;
                    using var disk=new BZip2InputStream(archive){ IsStreamOwner=false };
                    await Decode(disk,null);
                    if(archive.Position<=before) throw new InvalidDataException("Incomplete bzip2 stream.");
                }
            }
            catch(Exception e) when(e is SharpZipBaseException or EndOfStreamException or IndexOutOfRangeException)
            { throw new InvalidDataException("The SteamOS archive is incomplete or failed its bzip2 integrity check.",e); }
        }
        if(!ValidSize(written) || written<required || (expected!=null && written!=expected))
            throw new InvalidDataException("The extracted disk has missing or incomplete sectors.");
        await pause.WaitAsync(ct, watch);
        byte[] footer=FixedVhd.Footer(written,stamp,sha.GetCurrentHash());
        await output.WriteAsync(footer,ct);
        sha.AppendData(footer);
        output.Flush(true);
        CheckFixed(output,written);
        progress.Report(new(step,output.Length,output.Length,0));
        return Convert.ToHexStringLower(sha.GetHashAndReset());
    }
}
