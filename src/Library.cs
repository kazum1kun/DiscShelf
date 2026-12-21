using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Diagnostics;
using System.Text;

namespace DiscShelf;

public sealed record DiskFile(string FullName,string Folder,string Name,long Length,DateTime Modified,bool Trashed=false,bool Partial=false)
{
    public Product Product {get;}=Catalog.Identify(Name);
    public string DirectoryName => Path.GetDirectoryName(FullName)!;
    public string Version => Product.VersionOf(Name);
    public static DiskFile Read(string path,string folder="",string? original=null,bool partial=false)
    {
        var f=new FileInfo(path);
        return new(f.FullName,folder,original??f.Name,f.Length,f.LastWriteTimeUtc,original!=null,partial);
    }
    public void Check()
    {
        var f=new FileInfo(FullName);
        if (!f.Exists || f.Length!=Length || f.LastWriteTimeUtc!=Modified || f.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("The image changed or disappeared. Rescan the drive before continuing.");
    }
}

public record Inventory(List<DiskFile> Images,List<string> Folders,int Skipped);
public record Meter(string Step,long Bytes,long? Total,double Rate);
public record Installed(string Path,string Digest,string? Warning);

public sealed class Library
{
    const string Bin=".DiscShelf";
    const long Reserve=32L*1024*1024;
    static readonly Regex Removed=new(@"^[a-f0-9]{32}-(.+)\.removed$",RegexOptions.IgnoreCase);
    static readonly Regex Part=new(@"^[a-f0-9]{32}\.part$");
    public static readonly string[] Types=[".iso",".vhd",".vhdx",".img"];
    public static bool IsImage(string name) => Types.Contains(Path.GetExtension(name),StringComparer.OrdinalIgnoreCase);
    public string Root {get;}
    public DriveInfo Drive {get;}
    public uint Serial {get;}
    public string Label {get;}
    public string Display => (Label==""?"Drive":Label)+" ("+Drive.Name[..2]+")";
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool GetVolumeInformation(string path,IntPtr volume,uint length,out uint serial,out uint max,out uint flags,IntPtr fs,uint fslength);
    uint Identify()
    {
        if (!GetVolumeInformation(Drive.Name,IntPtr.Zero,0,out var serial,out _,out _,IntPtr.Zero,0))
            throw new IOException("The drive is unavailable. "+new Win32Exception(Marshal.GetLastWin32Error()).Message);
        return serial;
    }
    public Library(string path)
    {
        Root=Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if(!Path.IsPathFullyQualified(Root) || Root.Length<3 || Root[1]!=':') throw new IOException("Choose a local drive or folder.");
        Drive=new DriveInfo(Path.GetPathRoot(Root)!);
        if (!Drive.IsReady || !Directory.Exists(Root)) throw new IOException("Connect your iodd or choose another folder.");
        Serial=Identify();
        Label=Drive.VolumeLabel;
        Guard(Root);
    }

    public static Library Default()
    {
        foreach (var d in DriveInfo.GetDrives().OrderByDescending(x=>string.Equals(x.Name,@"K:\",StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                if ((d.DriveType==DriveType.Fixed || d.DriveType==DriveType.Removable) && d.IsReady &&
                     d.VolumeLabel.Equals("iodd",StringComparison.OrdinalIgnoreCase)) return new(d.Name);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        throw new IOException("Connect the drive labeled iodd, or choose a library folder.");
    }

    public void Guard(string directory)
    {
        if (Identify()!=Serial) throw new IOException("A different drive is connected. Rescan to select it.");
        string relative=Path.GetRelativePath(Root,directory);
        if (relative==".." || relative.StartsWith(@"..\") || Path.IsPathRooted(relative))
            throw new IOException("Path is outside this library.");
        for (var d=new DirectoryInfo(directory); d!=null; d=d.Parent)
        {
            if (!d.Exists || d.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Folder is missing or uses a link. Rescan the drive.");
        }
    }

    public Inventory Scan(CancellationToken ct=default)
    {
        Guard(Root);
        List<DiskFile> images=[];
        List<string> folders=[Root];
        int skipped=0;
        void Walk(string folder,string label)
        {
            ct.ThrowIfCancellationRequested();
            FileSystemInfo[] entries;
            try { entries=new DirectoryInfo(folder).GetFileSystemInfos(); }
            catch(Exception e) when(folder!=Root && e is UnauthorizedAccessException or IOException) { skipped++;return; }
            foreach(var info in entries)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    if(info.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                    if(info is DirectoryInfo sub && sub.Name.Equals(Bin,StringComparison.OrdinalIgnoreCase))
                    {
                        foreach(var f in sub.EnumerateFiles())
                        {
                            if(f.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                            var m=Removed.Match(f.Name);
                            if(m.Success && IsImage(m.Groups[1].Value))
                                images.Add(DiskFile.Read(f.FullName,label,m.Groups[1].Value));
                            else if(Part.IsMatch(f.Name))
                                images.Add(DiskFile.Read(f.FullName,label,"Unfinished transfer",true));
                        }
                        continue;
                    }
                    if((info.Attributes & (FileAttributes.System|FileAttributes.Hidden))!=0 || info.Name.StartsWith('.') || info.Name.StartsWith('$')) continue;
                    if(info is DirectoryInfo dir)
                    {
                        if (folder==Root && (dir.Name.Equals("backup",StringComparison.OrdinalIgnoreCase) ||
                            dir.Name.Equals("System Volume Information",StringComparison.OrdinalIgnoreCase))) continue;
                        folders.Add(dir.FullName);
                        Walk(dir.FullName,folder==Root?dir.Name:label);
                    }
                    else if(IsImage(info.Name)) images.Add(DiskFile.Read(info.FullName,label));
                }
                catch(Exception e) when(e is IOException or UnauthorizedAccessException) {skipped++;}
            }
        }
        Walk(Root,"Drive root");
        Guard(Root);
        return new(images,folders,skipped);
    }

    public static string Format(long bytes)
    {
        string[] unit=["B","KiB","MiB","GiB","TiB"];
        double v=bytes;
        int i=0;
        while(v>=1024 && i<4){v/=1024;i++;}
        return v.ToString(i==0?"0":v>=100?"0.#":"0.##")+" "+unit[i];
    }
    string Storage(string folder)
    {
        Guard(folder);
        var bin=Path.Combine(folder,Bin);
        Directory.CreateDirectory(bin);
        Guard(bin);
        return bin;
    }
    string ArchivePath(DiskFile old) => Path.Combine(Storage(old.DirectoryName),Guid.NewGuid().ToString("N")+"-"+old.Name+".removed");
    void CheckItem(DiskFile f,bool trash)
    {
        Guard(f.DirectoryName);
        f.Check();
        var name=Path.GetFileName(f.FullName);
        bool isInBin=Path.GetFileName(f.DirectoryName).Equals(Bin,StringComparison.OrdinalIgnoreCase);
        if (trash!=f.Trashed || isInBin!=trash ||
            (trash && !(f.Partial?Part.IsMatch(name):Removed.Match(name).Groups[1].Value==f.Name && IsImage(f.Name))) ||
            (!trash && (name!=f.Name || !IsImage(name)))) throw new IOException("Unexpected file location.");
        if (File.GetAttributes(f.FullName).HasFlag(FileAttributes.ReadOnly))
            throw new IOException("The file is marked read-only. Clear that attribute to make changes.");
    }
    public void Trash(DiskFile f)
    {
        CheckItem(f,false);
        var target=ArchivePath(f);
        CheckItem(f,false);
        File.Move(f.FullName,target);
    }
    public void Restore(DiskFile f)
    {
        CheckItem(f,true);
        if(f.Partial)throw new IOException("An incomplete transfer cannot be restored.");
        var dest=Path.Combine(Directory.GetParent(f.DirectoryName)!.FullName,f.Name);
        if(File.Exists(dest))throw new IOException("That filename is already in use. Move the current file first.");
        File.Move(f.FullName,dest);
    }
    public void Purge(DiskFile f)
    {
        CheckItem(f,true);
        File.Delete(f.FullName);
    }

    public void CheckSpace(long bytes)
    {
        if(bytes<=0 || bytes>long.MaxValue-Reserve)throw new IOException("Invalid file size.");
        if(bytes>Drive.AvailableFreeSpace-Reserve)
            throw new IOException($"Need {Format(bytes+Reserve)} free to stage this image. Only {Format(Drive.AvailableFreeSpace)} is available. Free space or empty Trash first.");
        if(Drive.DriveFormat=="FAT32" && bytes>=4294967296L) throw new IOException("This image exceeds the FAT32 file size limit.");
    }
    public string Destination(string folder,string name,DiskFile? old)
    {
        Guard(folder);
        if(!IsImage(name) || name!=Path.GetFileName(name) || name.StartsWith('.') || name.StartsWith('$') ||
            name.IndexOfAny(Path.GetInvalidFileNameChars())>=0 || Path.GetFileName(folder).Equals(Bin,StringComparison.OrdinalIgnoreCase))
            throw new IOException("Unsupported destination name.");
        string dest=Path.Combine(folder,name);
        if(old!=null)
        {
            CheckItem(old,false);
            if(!Same(old.DirectoryName,folder) || !Same(Path.GetExtension(old.Name),Path.GetExtension(name)))
                throw new IOException("Use the same folder and disk image format as the existing file.");
        }
        if((File.Exists(dest) || Directory.Exists(dest)) && !Same(old?.FullName,dest))
            throw new IOException("That filename is already in use. The existing file will not be overwritten.");
        return dest;
    }

    static bool Same(string? a,string? b)=>string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
    public async Task<Installed> Download(DiskFile old,Release r,bool keep,IProgress<Meter> progress,CancellationToken ct)
    {
        if(!r.Available || !old.Product.Matcher.IsMatch(r.Name) || old.Product.Id=="other")
            throw new IOException("This edition requires manual replacement.");
        Destination(old.DirectoryName,r.Name,old);
        using var request=new HttpRequestMessage(HttpMethod.Get,Web.Https(r.Url));
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(45));
        using var response=await Web.Http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,deadline.Token);
        response.EnsureSuccessStatusCode();
        Web.Https(response.RequestMessage!.RequestUri!.AbsoluteUri);
        var length=response.Content.Headers.ContentLength;
        if(response.StatusCode!=System.Net.HttpStatusCode.OK || length is < 1_048_576 ||
           response.Content.Headers.ContentType?.MediaType?.StartsWith("text/",StringComparison.OrdinalIgnoreCase)==true)
            throw new IOException("The server did not return a full disk image. Try the publisher’s site.");
        deadline.CancelAfter(Timeout.InfiniteTimeSpan);
        await using var source=await response.Content.ReadAsStreamAsync(ct);
        return await Stage(source,length,old.DirectoryName,r.Name,old,r.Hash,keep,true,progress,ct);
    }

    public async Task<Installed> Import(string path,string folder,DiskFile? old,string? expected,bool keep,IProgress<Meter> progress,CancellationToken ct)
    {
        string name=Path.GetFileName(path);
        var dest=Destination(folder,name,old);
        if(Same(Path.GetFullPath(path),dest)) throw new IOException("That file is already in this folder.");
        await using var source=OpenRead(path);
        return await Stage(source,source.Length,folder,name,old,expected,keep,false,progress,ct);
    }

    static FileStream OpenRead(string path)=>new(path,FileMode.Open,FileAccess.Read,FileShare.Read,1024*64,FileOptions.SequentialScan|FileOptions.Asynchronous);
    static void ValidateSignature(FileStream stream,string name)
    {
        Span<byte> header=stackalloc byte[8];
        switch(Path.GetExtension(name).ToLowerInvariant())
        {
            case ".iso":
                for(int i=16;i<=32 && stream.Length>=i*2048+8;i++)
                {
                    stream.Position=i*2048;
                    stream.ReadExactly(header);
                    string id=Encoding.ASCII.GetString(header[1..6]);
                    if(id is "CD001" or "BEA01" or "NSR02" or "NSR03" or "CDROM") return;
                }
                throw new InvalidDataException("No ISO 9660 or UDF descriptor was found. Check the image format.");
            case ".vhd":
                if(stream.Length>=512)
                {
                    stream.Position=stream.Length-512;
                    stream.ReadExactly(header);
                    if(header.SequenceEqual("conectix"u8)) return;
                }
                throw new InvalidDataException("This file does not have a VHD footer.");
            case ".vhdx":
                stream.ReadExactly(header);
                if(!header.SequenceEqual("vhdxfile"u8)) throw new InvalidDataException("This file does not have a VHDX header.");
                break;
        }
    }

    async Task<Installed> Stage(Stream source,long? length,string folder,string name,DiskFile? old,string? expected,
        bool keep,bool web,IProgress<Meter> progress,CancellationToken ct)
    {
        if(length is <=0) throw new InvalidDataException("Empty file.");
        if((web || !string.IsNullOrWhiteSpace(expected)) && !Regex.IsMatch(expected??"",@"\A(?:[a-fA-F0-9]{64}|[a-fA-F0-9]{128})\z"))
            throw new IOException("Enter a full SHA-256 or SHA-512 digest.");
        var dest=Destination(folder,name,old);
        CheckSpace(length??1);
        ct.ThrowIfCancellationRequested();
        string temp=Path.Combine(Storage(folder),Guid.NewGuid().ToString("N")+".part");
        var algorithm=expected?.Length==128?HashAlgorithmName.SHA512:HashAlgorithmName.SHA256;
        bool own=false;
        try
        {
            string sent,readback;
            long bytes;
            // Reserve the extent up front on NTFS, where the drive stores multi-gigabyte images.
            var options=new FileStreamOptions
            {
                Mode=FileMode.CreateNew,Access=FileAccess.ReadWrite,Share=FileShare.None,BufferSize=65536,
                Options=FileOptions.Asynchronous|FileOptions.SequentialScan,
                PreallocationSize=Drive.DriveFormat=="NTFS" ? length??0 : 0
            };
            await using(var output=new FileStream(temp,options))
            {
                own=true;
                (sent,bytes)=await Pump(source,output,length,algorithm,web?"Downloading":"Copying",progress,ct);
                if (bytes==0 || (length.HasValue && length!=bytes)) throw new InvalidDataException("Incomplete transfer.");
                if(!string.IsNullOrWhiteSpace(expected) && !Same(sent,expected))
                    throw new InvalidDataException("Checksum mismatch. The new file was rejected.");
                output.Flush(true);
                ValidateSignature(output,name);
                output.Position=0;
                (readback,_)=await Pump(output,null,bytes,algorithm,"Verifying on disk",progress,ct);
                if(readback!=sent)throw new InvalidDataException("The saved copy failed verification.");
            }
            ct.ThrowIfCancellationRequested();
            Guard(Path.GetDirectoryName(temp)!);
            dest=Destination(folder,name,old);
            var archive=old!=null?ArchivePath(old):null;
            var staged=DiskFile.Read(temp);
            if(staged.Length!=bytes)throw new IOException("The staged file changed. Please retry.");
            if(old!=null)CheckItem(old,false);
            ct.ThrowIfCancellationRequested();
            if(old!=null && Same(old.FullName,dest))
            {
                File.Replace(temp,old.FullName,archive!);
                own=false;
            }
            else
            {
                File.Move(temp,dest);
                own=false;
                if(old!=null)
                {
                    try { CheckItem(old,false); File.Move(old.FullName,archive!); }
                    catch(Exception e) {return new(dest,sent,"New file installed. The original could not be moved to Trash. "+e.Message);}
                }
            }
            if(!keep && archive!=null)
            {
                try
                {
                    var saved=old! with {FullName=archive,Trashed=true};
                    Purge(saved);
                }
                catch(Exception e){return new(dest,sent,"New image installed. Check Trash for the previous copy. "+e.Message);}
            }
            return new(dest,sent,null);
        }
        finally
        {
            if(own)
            {
                try{Guard(Path.GetDirectoryName(temp)!);File.Delete(temp);}
                catch(Exception e) when(e is IOException or UnauthorizedAccessException) { /* Visible as an unfinished transfer in Trash on reconnect. */ }
            }
        }
    }

    public async Task<string> Digest(DiskFile image,bool sha512,IProgress<Meter> progress,CancellationToken ct)
    {
        Guard(image.DirectoryName); image.Check();
        await using var file=OpenRead(image.FullName);
        var result=await Pump(file,null,image.Length,sha512?HashAlgorithmName.SHA512:HashAlgorithmName.SHA256,"Comparing checksum",progress,ct);
        image.Check();
        return result.hash;
    }

    async Task<(string hash,long count)> Pump(Stream input,Stream? output,long? total,HashAlgorithmName algo,string stage,IProgress<Meter> progress,CancellationToken ct)
    {
        using var digest=IncrementalHash.CreateHash(algo);
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        var timer=Stopwatch.StartNew();
        byte[] buffer=new byte[1024*1024];
        long count=0,last=0,checkedAt=0;
        progress.Report(new(stage,0,total,0));
        while(true)
        {
            ct.ThrowIfCancellationRequested();
            timeout.CancelAfter(TimeSpan.FromSeconds(75));
            int n;
            try { n=await input.ReadAsync(buffer.AsMemory(),timeout.Token); }
            catch(OperationCanceledException) when(!ct.IsCancellationRequested) {throw new IOException("Transfer stalled. Try again or use a local file.");}
            if(n==0)break;
            count+=n;
            if (count>total)throw new InvalidDataException("Unexpected transfer size.");
            if(output!=null)
            {
                if(!total.HasValue && count>checkedAt)
                {
                    CheckSpace(Math.Min(16*1024*1024,(total??long.MaxValue)-count+n));
                    checkedAt=count+15*1024*1024;
                }
                await output.WriteAsync(buffer.AsMemory(0,n),ct);
            }
            digest.AppendData(buffer,0,n);
            if(timer.ElapsedMilliseconds-last>=160)
            {
                last=timer.ElapsedMilliseconds;
                progress.Report(new(stage,count,total,count/timer.Elapsed.TotalSeconds));
            }
        }
        progress.Report(new(stage,count,total,0));
        return (Convert.ToHexStringLower(digest.GetHashAndReset()),count);
    }
}
