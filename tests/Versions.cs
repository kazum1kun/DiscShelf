using DiscShelf;
using System.Security.Cryptography;

partial class Tests
{
    static async Task ExerciseVersions(string root)
    {
        string folder = Directory.CreateDirectory(Path.Combine(root, "Versions")).FullName;
        byte[] bytes = new byte[2 * 1024 * 1024];
        "CD001"u8.CopyTo(bytes.AsSpan(32769));
        string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        using var client = new HttpClient(new Stub(bytes));
        Library Open() => new(folder, () => "Versions") { Client=client, DownloadFolder=Path.Combine(root, "VersionPC") };
        var lib = Open();
        var sink = new Sink();
        var ct = CancellationToken.None;
        string path = Path.Combine(folder,"archlinux-2025.01.01-x86_64.iso");
        File.WriteAllBytes(path, bytes);
        var initial = Open().Scan().Images.Single();
        DiskFile Read() => Open().Scan().Images.Single(i => i.Name == initial.Name);
        var xfce = ExploreCatalog.IsoEdition("mintxfce")!;
        var label = new ImageSettings(xfce, true, "22.2");
        Task Save(DiskFile file, ImageSettings settings)
        {
            lib.SaveSettings(file, settings);
            return Task.CompletedTask;
        }
        string bin = Path.Combine(folder, ".DiscShelf");
        await Save(initial, ImageSettings.Default);
        Assert(!Directory.Exists(bin), "No-op edit leaves the drive alone");
        await Fails(() => Save(initial, new(null, true, "12\n0")), "Reject extra fields in a version label");
        await Fails(() => Save(initial, new(null, true, new string('4', 33))), "Limit the version text");
        await Fails(() => Save(initial, new(Catalog.Known.Single(p=>p.Id=="mem-vhd"))), "Refuse a VHD edition for an existing ISO");
        File.SetAttributes(path,FileAttributes.ReadOnly);
        try { await Save(initial, label); }
        finally { File.SetAttributes(path,FileAttributes.Normal); }
        var edited = Read();
        Assert(edited.Settings == label && edited.Product == xfce && edited.Version == "" &&
            edited.Pinned && edited.ManualMatch && edited.VersionLabel == "22.2",
            "Edit a read-only ISO and keep the user label separate from the detected version");
        Assert(edited.FullName == path && edited.Modified == initial.Modified && edited.Length == initial.Length &&
            File.ReadAllBytes(path).SequenceEqual(bytes), "Editing preserves the exact file and timestamp");
        await Fails(() => Save(initial, ImageSettings.Default), "A stale editor cannot undo someone else's match or pin");
        await Fails(() => Task.FromResult(lib.Destination(folder, initial.Name, initial)), "A stale update cannot replace a newly pinned ISO");
        await Save(edited, new(xfce));
        Assert(Read().ManualMatch && !Read().Pinned && Read().VersionLabel == "" &&
            File.ReadAllText(Directory.GetFiles(bin).Single()) == "DiscShelf ISO 1\nmintxfce",
            "An in-place match also supports the previous import format");
        await Save(Read(), ImageSettings.Default);
        Assert(Read().Product.Id=="arch" && Read().Version=="2025.01.01" && !Directory.EnumerateFiles(bin).Any(),
            "Resetting the match removes the setting and restores filename detection");
        await Save(Read(), new(null, true, "January build"));
        lib.Trash(Read());
        Assert(Read().Trashed && Read().Pinned && Read().VersionLabel=="January build","Keep pin and version label in Trash");
        lib.Restore(Read());
        var pinned = Read();
        var latest = new Release("2026.12.01","archlinux-2026.12.01-x86_64.iso","https://example.com/arch.iso",hash,Size:bytes.Length);
        var source = Path.Combine(root, "local copy.iso");
        File.WriteAllBytes(source, bytes);
        await Fails(() => lib.Import(source,folder,pinned,hash,false,sink,ct),"Block local replacement of a pinned version");
        await Fails(() => lib.InstallRelease(folder,pinned,latest,false,sink,ct),"Block direct download replacement of a pinned version");
        await Fails(() => lib.InstallRelease(folder,pinned,latest with {Name="linuxmint-22.2-xfce-64bit.iso"},true,sink,ct,true),
            "Side-by-side downloads still enforce edition checks");
        var added = await lib.InstallRelease(folder,pinned,latest,false,sink,ct,true);
        var all = Open().Scan().Images;
        Assert(added.TrashPath == null && all.Count == 2 && all.All(i=>!i.Trashed && i.Product.Id=="arch") &&
            all.Single(i=>!i.Pinned).Version==latest.Version && Read()==pinned && File.ReadAllBytes(path).SequenceEqual(bytes),
            "Installing alongside preserves a pinned image and gives the new one independent settings");
        await Fails(() => lib.InstallRelease(folder,pinned,latest,true,sink,ct,true),"Never overwrite an existing version");
        var extra = Directory.CreateDirectory(Path.Combine(folder,"Other")).FullName;
        await lib.InstallRelease(extra,pinned,latest,true,sink,ct,true);
        Assert(Open().Scan().Images.Count==3 && File.Exists(Path.Combine(extra,latest.Name)),
            "A separate destination permits identical publisher filenames");
        await Save(pinned, ImageSettings.Default);
        Assert(!Read().Pinned && Read().Version == "2025.01.01" && !Directory.EnumerateFiles(bin).Any(), "Unpin this copy only");
        var raw = Path.Combine(folder,"my.img");
        File.WriteAllBytes(raw,bytes);
        DiskFile Raw() => Open().Scan().Images.Single(i=>i.Name=="my.img");
        await Fails(() => Save(Raw(),label), "Do not attach ISO feeds to a non-ISO file");
        await Save(Raw(),new(null,true,"Original"));
        Assert(Raw().Pinned && Raw().VersionLabel=="Original" && !Raw().ManualMatch, "Other image formats support pins and labels");
        lib.Trash(Raw());
        lib.Purge(Raw());
        Assert(!Directory.EnumerateFiles(bin).Any(), "Purging a pinned image removes its own settings");
        var stale = Read();
        File.SetLastWriteTimeUtc(path,stale.Modified.AddMinutes(-3));
        await Fails(() => Save(stale,label), "Refuse to edit a file that changed on disk");
        await Save(Read(),label);
        string record = Directory.GetFiles(bin).Single();
        File.WriteAllText(record,"unrelated");
        await Fails(() => Save(Read(),label), "Never overwrite an unrecognized metadata file");
        Assert(File.ReadAllText(record)=="unrelated","Unknown metadata remains untouched");
    }
}
