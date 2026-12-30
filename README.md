# DiscShelf 1.3.1

DiscShelf manages ISO, VHD, VHDX and IMG files on a Windows PC. Run `DiscShelf.exe` from the PC with the iodd connected. The single-file build uses the x64 .NET 10 Desktop Runtime. It has no installer, background service or scheduled task.

[Build and test](#rebuilding) · [Release history](HISTORY.md) · [Quick guide](docs/guide.html)

![DiscShelf displaying a sample disk image library in dark mode](docs/library.png)

## Appearance

Choose **Auto**, **Light** or **Dark** below **Trash** in the sidebar. **Auto** is the default and follows the Windows app theme, including changes while DiscShelf is running. The other two options keep the selected appearance regardless of the Windows setting. You can switch during a transfer without changing its progress or pause state.

DiscShelf saves your theme choice on this PC in `%LOCALAPPDATA%\DiscShelf\appearance.txt`. If it cannot read the setting, the app starts in **Auto**. Windows settings and the files on the drive are unaffected.

## Using the library

1. DiscShelf looks for the volume labeled **iodd**, preferring K:. Use **Change folder** to select a different local drive or directory for this session. The next launch will look for iodd again.
2. On opening a library, DiscShelf reads the filenames and checks supported releases over HTTPS. It sends requests for release information to publishers and mirrors. It does not upload your inventory. You can stop checking and still manage the local files.
3. Click a row for its full path and available actions. Use **Ctrl+F** to search, or select a folder on the left. **F5** rescans the library after you copy files in Explorer. **Check for updates** refreshes release metadata for the whole library.
4. Select **Update** for one image or use the green update button to review a batch from the current view. Deselect anything you want to keep. The download and free-space estimates use server headers when available. The queue processes one image at a time. Each successful install updates the row, drive space, and counts immediately. Finished items leave the **Updates** view and appear in **All images**.
5. **Add image** copies a local file into a library folder. You can also drag one file onto the window. **Replace from file** copies an image of the same format and keeps the source file. The selected filename becomes the new name on the drive.

The scan skips the top-level backup folder, hidden and system entries, folders starting with a dot or dollar sign, and file-system links. Keep standard publisher filenames for automatic matching. Unrecognized images remain available for local operations.

## What the status means

| Status | What you can do |
| --- | --- |
| Update | Review a newer matching release and its source. This image is eligible for a batch. |
| Current | The filename matches the published version. Open the row and compare checksums to verify the actual bytes. |
| Review | Check a possible edition transition or a release that needs a local replacement. |
| Compare or Different | A stable filename can be reused. Compare the checksum or review a known difference in size or content. A difference alone does not establish which file is newer. |
| Same release | The release identifier matches. The check may exclude monthly media refreshes. |
| Local newer | Automatic downgrades are disabled. |
| Manual | Open the publisher link if available, then choose a local file. You can paste a SHA-256 or SHA-512 checksum. |
| Retry | A release check failed. Retry it or use the publisher page. |

## Updating and undoing changes

**Download to PC only** saves each ISO under **%LOCALAPPDATA%\DiscShelf\Downloads** in a folder named using the publisher checksum. The row shows **On PC** as each download finishes. The drive version stays unchanged. You can open the downloads folder from the completion screen. Plan enough free PC space for the entire selection.

**Update drive** downloads on the PC first, then copies to the destination. Allow space on the PC for at least one ISO. DiscShelf reuses matching downloads from earlier transfers. The PC copy is removed after a successful installation. Move it to another folder first if you want an independent copy.

### Transfer controls

Choose settings in the update, add or replace dialog. Starting a transfer remembers them until you close the app. Each launch starts at 12 MiB/s with both verification options enabled.

- **Drive speed limit** applies to drive reads and writes. Choose 6, 12, 24 or 48 MiB/s, or **Unlimited** to remove the app's speed cap. Network downloads are always uncapped.
- **Verify download** checks the PC file against the publisher's SHA-256 or SHA-512 checksum, including when reusing a cached file. Turn it off to skip download hashing and the full PC read-back.
- **Verify drive copy** reads the staged file back from the drive and compares it with the source. Turn it off to skip the extra full drive read. An optional checksum you enter for a local file is always checked. Leave the field blank if you don't want to compare against an expected value.
- **Pause** stops after the current I/O operation and holds the queue. **Resume** continues the active job. A pause keeps the files open. Leave the drive connected and the app running. A server can close an idle download connection during a long pause. If that happens, retry the image.
- **Cancel** works while paused. It stops before the next installation. An installation already committing its final file moves finishes safely. Completed images stay installed.

Skipping checks can let damaged files go unnoticed. With both checks off, DiscShelf still checks the image format, known lengths, available space, destination and drive identity. For an unstable connection, keep the previous copy in Trash and leave both checks on. You can compare a saved image with the published checksum from its details later.

If a drive disappears or remounts, the queue stops. Check the cable, port and power, then reconnect and choose **Rescan drive**. Check the current and previous files in the library and Trash before retrying. Try a single small image first and leave **Keep previous image in Trash** checked. Stop writes if the problem returns. See [iODD troubleshooting](https://help.iodd.kr/troubleshooting/error-messages) for connection and power guidance.

Automatic release matching still requires a listed checksum from the publisher or distribution mirror over HTTPS. DiscShelf stages and flushes the image on the same volume before replacement. It checks for filename collisions and changes to the selected file or volume. DiscShelf does not verify PGP signatures. You can independently check signatures before using **Replace from file**.

Individual updates and local replacements default to keeping the previous file. In a batch, the previous image is permanently removed after installation unless you check **Keep previous images in Trash**. Kept copies take space. Leave enough free space for the entire next download.

**Delete** moves the selected image into DiscShelf’s Trash. The file stays in a `.DiscShelf` subfolder beside the original, with a unique name and a `.removed` suffix. Choose **Restore** to put it back. If another file already has that name, move the current file aside first. **Empty trash** and **Delete permanently** require confirmation and cannot be undone through the app.

Leave the drive connected until operations finish. Incomplete transfers left after an interruption appear in Trash on the next scan. Close other DiscShelf instances before removing unfinished transfers. Disconnect any mounted image from the iodd before replacing or deleting it.

## Release coverage

The catalog targets common x86-64 editions, including the original mix of desktops, server DVDs and utilities on the iodd. It keeps Ubuntu LTS media on LTS releases and follows the installed major branch for AlmaLinux and FreeBSD. Bazzite checks use the specific stable image variant. An older Nobara Official image requires individual review before switching to Desktop.

Windows 10 and 11 consumer checks compare feature versions. Obtain the correct Windows language, edition and refresh through Microsoft, then replace from a local file. Older Windows releases, custom rescue images and some utilities are manual. The Unraid installer check shows the upstream version only. Keep using a VHD for the custom disk. Publisher URL or page changes may interrupt automatic checking. The app will show a check error when it cannot establish a match.

## Rebuilding

From the extracted source folder on Windows with the .NET 10 SDK, run the following commands in PowerShell.

```powershell
dotnet publish .\src\DiscShelf.csproj -c Release -o .\publish
dotnet run --project .\tests\Checks.csproj -c Release
dotnet run --project .\ui-tests\UiChecks.csproj -c Release
```

Default tests run offline on disposable files under `work`. The WPF tests run off-screen with a simulated server, a temporary theme preference and simulated Windows appearance changes. An optional live test downloads one small Alpine Virtual ISO, verifies it, tests replacement and restoration, and removes the test images.

```powershell
dotnet run --project .\tests\Checks.csproj -c Release -- --live-test
```

Product patterns live in `src/Catalog.cs`, release checks in `src/Feeds.cs` and file operations in `src/Library.cs`. The remaining files implement the WPF interface.

## Artwork

DiscShelf includes its logos in the executable. They work offline and are selected by filename through the product catalog. Multiple editions can share one logo. Unrecognized images get a generic badge. The UI tests check that every catalog entry has a usable logo.

Several product marks come from [Simple Icons](https://github.com/simple-icons/simple-icons) version 15. The collection’s CC0 text is included in `Simple-Icons-LICENSE.md`. Individual sources are listed in `src/Icons.json`. Product names and logos belong to their respective owners.

The additional vector marks retain the following credits and terms from the Simple Icons metadata. The app renders them at the list size and adjusts the display colors for contrast.

| Project | Artwork |
| --- | --- |
| [Debian](https://www.debian.org/logos/) | Debian Open Use Logo, Software in the Public Interest, Inc., [CC BY-SA 3.0](https://creativecommons.org/licenses/by-sa/3.0/) |
| [Fedora](https://docs.fedoraproject.org/en-US/project/brand/) | Fedora Project, [brand guidance](https://fedoraproject.org/wiki/Legal:Trademark_guidelines) |
| [Gentoo](https://wiki.gentoo.org/wiki/Project:Artwork/Artwork) | Gentoo Foundation, [CC BY-SA 2.5](https://creativecommons.org/licenses/by-sa/2.5/) |
| [MX Linux](https://mxlinux.org/art/) | MX Linux, [GPL version 3](https://www.gnu.org/licenses/gpl-3.0.html). The vector source is in `src/Icons.json`. |

The PNG files in `src/Logos` are small display copies of icons from BackBox, Bazzite, CachyOS, GParted, Grml, Macrium and SystemRescue. The PassMark MemTest86 logo comes from a [copy hosted by Le Crabe Info](https://lecrabeinfo.net/app/uploads/2022/02/memtest86-logo-62138ff9f4169.png). Each file's source URL appears beside its entry in `src/Icons.json`.
