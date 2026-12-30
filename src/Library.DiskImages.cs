using System.Security.Cryptography;

namespace DiscShelf;

public sealed partial class Library
{
    async Task CheckVhd(FileStream file,string digest,long? bytes,bool verify,DriveInfo pc,IProgress<Meter> progress,CancellationToken ct)
    {
        DiskImage.CheckFixed(file,bytes);
        if(!verify) return;
        file.Position=0;
        var (read,length)=await Pump(file,null,file.Length,HashAlgorithmName.SHA256,"Verifying fixed VHD",progress,ct,pc);
        if(length!=file.Length || !Same(read,digest))
            throw new InvalidDataException("The PC copy of the VHD failed verification. Move it out of the cache before retrying.");
    }

    // Validate the archive with the regular downloader, then expand to a second
    // private PC file. Never stream an extraction onto a removable disk.
    async Task<(string Path,string? Hash)> PrepareVhd(Release r,string ready,DriveInfo pc,bool verify,
        IProgress<Meter> progress,CancellationToken ct)
    {
        var folder=Path.GetDirectoryName(ready)!;
        if(File.Exists(ready))
        {
            var stamp=new FileInfo(ready+".sha256");
            if(File.GetAttributes(ready).HasFlag(FileAttributes.ReparsePoint) || !stamp.Exists ||
                stamp.Attributes.HasFlag(FileAttributes.ReparsePoint) || stamp.Length!=64)
                throw new InvalidDataException("Missing or unsafe cached VHD. Move it out of PC downloads and try again.");
            string cached=await File.ReadAllTextAsync(stamp.FullName,ct);
            if(!Regex.IsMatch(cached,@"\A[0-9a-f]{64}\z")) throw new InvalidDataException("Invalid VHD checksum record.");
            await using var input=OpenRead(ready);
            await CheckVhd(input,cached,r.DiskBytes,verify,pc,progress,ct);
            return (ready,cached);
        }
        var archive=r with { AsVhd=false };
        bool keepSource=File.Exists(PcFile(archive));
        if(r.TargetSize is long size) CheckPcSpace(pc,size+(keepSource ? 0 : r.Size ?? 0));
        var (source,_)=await PreparePc(archive,progress,ct);
        var saved=DiskFile.Read(source);
        await Pause.WaitAsync(ct);
        Directory.CreateDirectory(folder);
        CheckLocalPath(folder);
        var part=Path.Combine(folder,Guid.NewGuid().ToString("N")+".part");
        bool own=false,ownStamp=false;
        try
        {
            string digest;
            await using(var input=OpenRead(source))
            await using(var output=new FileStream(part,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,
                128*1024,FileOptions.Asynchronous|FileOptions.SequentialScan))
            {
                own=true;
                saved.Check();
                digest=await DiskImage.Expand(input,r.Name,output,r.DiskBytes,n=>CheckPcSpace(pc,n),Pause,progress,ct);
                await CheckVhd(output,digest,r.DiskBytes,verify,pc,progress,ct);
            }
            await Pause.WaitAsync(ct);
            CheckLocalPath(folder);
            await using(var stamp=new FileStream(part+".sha256",FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                ownStamp=true;
                await stamp.WriteAsync(System.Text.Encoding.ASCII.GetBytes(digest),ct);
            }
            if(File.Exists(ready)) throw new IOException("Another copy of the VHD exists. Reopen the download.");
            File.Move(part+".sha256",ready+".sha256",true);
            ownStamp=false;
            File.Move(part,ready);
            own=false;
            if(!keepSource)
            {
                // Archive copies that predated this conversion belong to the user.
                try
                {
                    CheckLocalPath(saved.DirectoryName);
                    saved.Check();
                    File.Delete(source);
                    if(r.Review!=null) File.Delete(source+".sha256");
                }
                catch(Exception e) when(e is IOException or UnauthorizedAccessException) { }
            }
            return (ready,digest);
        }
        finally
        {
            if(own) DiscardTemporary(part);
            if(ownStamp) DiscardTemporary(part+".sha256");
        }
    }

    void DiscardTemporary(string path)
    {
        try { CheckLocalPath(Path.GetDirectoryName(path)!); File.Delete(path); }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException) { }
    }

    // Convert a previously saved archive without a download. Work on a local
    // snapshot so disk reads honor pause, the transfer limit and disconnection.
    internal async Task<Installed> ConvertArchive(string path,string folder,string expected,IProgress<Meter> progress,CancellationToken ct)
    {
        var source=DiskFile.Read(path);
        string name=DiskImage.VhdName(source.Name);
        Destination(folder,name,null);
        source.Check();
        if(expected!="" && !Regex.IsMatch(expected,@"\A(?:[a-fA-F0-9]{64}|[a-fA-F0-9]{128})\z"))
            throw new IOException("Enter a full SHA-256 or SHA-512 digest for the original archive.");
        string scratch=Path.Combine(DownloadFolder,Guid.NewGuid().ToString("N"));
        var pc=CacheDrive(scratch);
        CheckPcSpace(pc,source.Length);
        Directory.CreateDirectory(scratch);
        CheckLocalPath(scratch);
        var copy=Path.Combine(scratch,"archive.part");
        var vhd=Path.Combine(scratch,name);
        bool own=false,created=false;
        try
        {
            string digest;
            await using(var snapshot=new FileStream(copy,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,128*1024,FileOptions.Asynchronous))
            {
                own=true;
                await using(var original=OpenRead(path))
                {
                    source.Check();
                    var (hash,n)=await Pump(original,snapshot,source.Length,expected.Length==128 ? HashAlgorithmName.SHA512 :
                        expected=="" ? null : HashAlgorithmName.SHA256,"Reading disk archive",progress,ct,
                        Same(Path.GetPathRoot(source.FullName),Drive.Name) ? null : pc);
                    if(n!=source.Length || expected!="" && !Same(hash,expected))
                        throw new InvalidDataException("The original archive failed its size or checksum check.");
                }
                ValidateSignature(snapshot,source.Name);
                await using var output=new FileStream(vhd,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,128*1024,FileOptions.Asynchronous);
                created=true;
                digest=await DiskImage.Expand(snapshot,source.Name,output,null,n=>CheckPcSpace(pc,n),Pause,progress,ct);
                await CheckVhd(output,digest,null,true,pc,progress,ct);
            }
            await Pause.WaitAsync(ct);
            Guard(folder);
            return await Import(vhd,folder,null,digest,true,progress,ct);
        }
        finally
        {
            if(own) DiscardTemporary(copy);
            if(created) DiscardTemporary(vhd);
            try { CheckLocalPath(scratch); Directory.Delete(scratch,false); }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException) { }
        }
    }
}
