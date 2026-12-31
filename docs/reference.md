# DiscShelf reference

[Getting started](../README.md) · [Illustrated guide](guide.html) · [Catalog definitions](../catalog/README.md)

- [Library status](#library-status)
- [Files and backups](#files-and-backups)
- [Release matching](#release-matching)
- [Windows sources](#windows-sources)
- [Download checks](#download-checks)
- [Build and test](#build-and-test)
- [Credits](#credits)

## Library status

Open an image to see its source, version and available actions. **Current** describes a release match. Use **Verify checksum** to check the file contents when a reference is available.

| Status | Meaning and next step |
| --- | --- |
| Checking | DiscShelf is looking up the release. |
| Update | Review the newer release and choose whether to replace your copy or keep both. |
| Pinned | Checks continue. Unpin the file to replace it, or add a newer version alongside it. |
| On drive | The latest release is already in this folder. DiscShelf kept this older copy. |
| Current | The installed version or build matches the release. |
| Review | Confirm the edition, version or source before updating this image individually. |
| Catalog build | PikaOS live data was unavailable. Check the publisher for a newer build. |
| Compare | The publisher reuses a filename. Compare checksums to identify the build. |
| Different | The size or contents differ. Check which copy is newer before replacing it. |
| Same release | The release identifier matches. A monthly refresh may still exist. |
| Local newer | DiscShelf skips automatic downgrades. |
| Manual | Obtain the image from the publisher and choose **Replace from file**. |
| Retry | The lookup failed. Retry it or open the publisher’s page. |
| Restore | Recover a file from Trash. Its original name must be available. |
| Discard | Remove an incomplete transfer after closing any other instance of DiscShelf. |

## Files and backups

**Ctrl+F** searches the library. **F5** rescans files after changes in Explorer. **Check for updates** refreshes release information. DiscShelf queries publishers and mirrors over HTTPS without uploading your inventory.

| Location | Contents |
| --- | --- |
| Library | Scans skip the top-level `backup` folder, hidden and system entries, folders starting with `.` or `$`, and file-system links. |
| `.DiscShelf` beside each image | Manual matches, pins, version labels and Trash. Moving or renaming files in Explorer can break saved matches. |
| `%LOCALAPPDATA%\DiscShelf\Downloads` | PC downloads and cached conversions. Keep any adjacent `.sha256` file with its image. |
| `%LOCALAPPDATA%\DiscShelf` | Theme preference in `appearance.txt`, transfer defaults in `transfers.json` and the approved catalog in `catalog-v1.json`. |

DiscShelf downloads to the PC first and removes the cached copy after installation. To keep a separate copy, choose **Download to PC only** and move the file out of the cache before installing. A conversion needs room for both the archive and expanded image.

Unmount an image before replacing or deleting it. Individual updates keep the previous file by default. For batches, select **Keep previous images in Trash** to prevent permanent removal of older copies. Unraid VHD updates always keep the previous VHD. Trash uses space on the same drive.

If the drive disconnects, reconnect it and choose **Rescan drive**. Inspect the library and Trash before retrying. See [iODD troubleshooting](https://help.iodd.kr/troubleshooting/error-messages) for connection and power issues.

## Release matching

- **Explore** prefers a matching edition from your search, then one already on the drive. New Ubuntu downloads default to LTS. FreeBSD, Rocky Linux, AlmaLinux and CentOS Stream follow the installed major release.
- **Indexed ISOs** use the current filename and, when listed, its predecessor. New versions arrive through [catalog updates](../catalog/README.md). **Local import** profiles support manual matching and stay out of automatic updates.
- **Manual matches** start with an unknown installed version and stay out of batch updates. A version label helps with search. Verify the checksum or review the image individually before replacing it.
- **Multiple copies** that would update to the same destination produce one batch update for the newest eligible unpinned copy. If the destination is already occupied, open the image to review your options.
- **[Bazzite](https://bazzite.gg/)** compares embedded UTC build times by reading a 2 KiB sector locally and requesting the corresponding sector online. If the dates conflict, compare SHA-256 checksums.
- **[Unraid](https://github.com/unraid/bootable-unraid-installer/releases)** keeps the existing format and edition. Older VHDs without an edition suffix use Bundled. A replacement VHD starts with fresh settings.
- **[SteamOS](https://store.steampowered.com/steamos/download/?ver=steamdeck) and [FydeOS](https://fydeos.io/download/pc/)** convert to fixed VHDs up to 64 GiB. The converter preserves the disk sectors and boot partitions. SteamOS requires individual license acceptance.
- **MemTest86 Free** checks the build inside PassMark’s [USB](https://www.memtest86.com/download.htm) or [UEFI ISO](https://www.memtest86.com/tech_booting-cd-dvd.html) ZIP. Back up any reports in the VHD before updating. Memtest86+ is a separate project.

A fixed VHD on an [iODD Mini](https://help.iodd.kr/product-reference-wiki/iodd-mini) must occupy a continuous run of disk space. If Windows cannot confirm that layout, the PC copy remains available. Try **Upload** in [iODD VHD Tool++](https://help.iodd.kr/product-reference-wiki/vhd-tool-plus-plus).

## Windows sources

DiscShelf checks the feature version, build and release month when available. Consumer and Business media stay separate. LTSC follows its installed year, IoT stays separate, and Server follows its installed generation.

| Source | How DiscShelf uses it |
| --- | --- |
| [Built-in archive](../catalog/catalog.json) | The `windowsArchive` records cover 35 English XP through 8.1 ISOs, 31 with direct links. The records were cross-checked against the [MVS dump](https://awuctl.github.io/mvs/). |
| [Massgrave](https://massgrave.dev/genuine-installation-media) and [files.rg-adguard.net](https://files.rg-adguard.net/search) | DiscShelf looks up a public catalog filename and requires a unique match for the filename, byte count and SHA-256. |
| [Internet Archive](https://archive.org/) and [Bob Pony](https://dl.bobpony.com/windows/) | Direct mirrors for supported images. An `ia:` prefix identifies an Internet Archive item. DiscShelf compares its [metadata](https://archive.org/developers/md-read.html) with the index before downloading. |
| [NTriver](https://ntriver.org/drive) and [Windows 11 file hosts](https://massgrave.dev/windows_11_links) | Use **Change source**, paste a direct HTTPS link or select a downloaded ISO. Overrides apply to one transfer. |

A match with a third-party index confirms file integrity against that record. It cannot establish Microsoft provenance. DiscShelf includes no Windows media, license keys or activation tools.

## Download checks

- Windows and [DistroScope](https://www.distroscope.com/en/api/) downloads must match the indexed size and SHA-256, even with optional verification off.
- **Verify download** checks publisher SHA-256 or SHA-512 values when available, including cached files. DiscShelf does not verify PGP signatures.
- For archives, the publisher checksum covers the original download. The local SHA-256 beside a converted VHD covers the generated disk. For MemTest86, DiscShelf checks the ZIP entry’s CRC and calculates a local SHA-256 during extraction or conversion.
- BigLinux, Q4OS and PCLinuxOS provide MD5 for transfer errors. GNOME OS and SteamOS lack a usable publisher SHA-256 here. Downloads with limited checks require individual approval.
- **Verify drive copy** reads the staged file back before replacement. DiscShelf always checks a checksum supplied for a local import.

Direct downloads of at least 32 MiB can use up to four HTTP connections when the server supports byte ranges and supplies a length and strong ETag. The drive speed setting limits reads and writes on the library drive. See the [guide](guide.html) for pausing, resuming and transfer reports.

## Build and test

Run these commands in PowerShell from the repository root on Windows with the .NET 10 SDK. The first build restores [SharpZipLib 1.4.2](https://www.nuget.org/packages/SharpZipLib/1.4.2) from NuGet. The executable includes the library and its [MIT license](../SharpZipLib-LICENSE.txt).

```powershell
dotnet publish .\src\DiscShelf.csproj -c Release -o .\publish
dotnet run --project .\tests\Checks.csproj -c Release
dotnet run --project .\ui-tests\UiChecks.csproj -c Release
```

The default checks run offline on disposable files under `work`. WPF tests run off-screen with simulated downloads and theme changes. The [sample filenames](../tests/ExploreSamples.tsv) exercise detection.

### Optional checks

Pass a flag after `--`. For example, this checks the Slax Fluxbox link.

```powershell
dotnet run --project .\tests\Checks.csproj -c Release -- --explore-links dw-slax-fluxbox
```

| Flag | Scope |
| --- | --- |
| `--explore-live` | Resolve release metadata for downloadable editions. |
| `--explore-links` | Also request headers or a small byte range. Optionally append edition IDs. |
| `--explore-additions` | Check the New to Explore collection, including file signatures where supported. |
| `--live-test` | Download Alpine Virtual and test replacement and restoration. |
| `--explore-install-live`, `--explore-trisquel-live`, `--explore-mini-live` | Download and install Alpine Virtual, Trisquel Net install or Ubuntu Mini in a temporary library. |
| `--fyde-vhd-live`, `--unraid-vhd-live`, `--unraid-online-live` | Download and convert the selected archive to a fixed VHD. |
| `--memtest-live` | Check both PassMark packages. Allow about 1 GiB. Output stays under `work/memtest-*/library`. |
| `--windows-live`, `--windows-direct-live` | Check Windows records or sample the first 64 KiB of direct downloads. |

See [catalog maintenance](../catalog/README.md#maintain-the-distrowatch-top-500) for refreshing the index and rankings. Use `--catalog-guide` to regenerate the family list between the catalog markers in the guide.

### Source map

| Area | Files |
| --- | --- |
| Definitions | [Full catalog](../src/Definitions.Full.cs), [indexed editions](../src/Definitions.Directory.cs), [custom rules](../src/Definitions.cs) |
| Library and Explore | [Detection](../src/Catalog.cs), [collections](../src/ExploreCatalog.cs), [release checks](../src/Feeds.cs), [file operations](../src/Library.cs) |
| Windows | [Media identification](../src/WindowsMedia.cs), [mirror matching](../src/WindowsMirror.cs) |
| Conversion | [MemTest86 packages](../src/MemTestPackage.cs), [fixed VHDs](../src/FixedVhd.cs) |

## Credits

Explore uses [DistroWatch page hits](https://distrowatch.com/dwres.php?resource=popularity) and [reader ratings](https://distrowatch.com/dwres.php?resource=ranking&sort=votes). [DistroScope](https://www.distroscope.com/en/api/) supplies indexed ISO metadata.

DiscShelf bundles artwork for offline use. The [icon index](../src/Icons.json) lists the sources. Several marks come from [Simple Icons](https://github.com/simple-icons/simple-icons) version 15. Its [CC0 text](../Simple-Icons-LICENSE.md) ships with the app. Product names and logos belong to their respective owners.

| Project | Artwork |
| --- | --- |
| [Debian](https://www.debian.org/logos/) | Debian Open Use Logo, Software in the Public Interest, Inc., [CC BY-SA 3.0](https://creativecommons.org/licenses/by-sa/3.0/) |
| [Fedora](https://docs.fedoraproject.org/en-US/project/brand/) | Fedora Project, [brand guidance](https://fedoraproject.org/wiki/Legal:Trademark_guidelines) |
| [Gentoo](https://wiki.gentoo.org/wiki/Project:Artwork/Artwork) | Gentoo Foundation, [CC BY-SA 2.5](https://creativecommons.org/licenses/by-sa/2.5/) |
| [MX Linux](https://mxlinux.org/art/) | MX Linux, [GPL version 3](https://www.gnu.org/licenses/gpl-3.0.html). [Vector source](../src/Icons.json). |
| [Garuda Linux](https://garudalinux.org/) | Garuda Linux, [GPL version 3](https://www.gnu.org/licenses/gpl-3.0.html). [Vector source](../src/Icons.json). |
| [Rocky Linux](https://rockylinux.org/) | Rocky Linux, [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/) |

Devuan’s vector comes from [font-logos](https://github.com/lukas-w/font-logos/blob/master/vectors/devuan.svg). The [PNG files](../src/Logos) are small display copies of project icons. Some marks come from [DistroWatch](https://distrowatch.com/). The pearOS, aerynOS, MiniOS, Archcraft and Bluefin vectors use their projects’ site icons. The PassMark MemTest86 logo comes from [Le Crabe Info](https://lecrabeinfo.net/app/uploads/2022/02/memtest86-logo-62138ff9f4169.png).
