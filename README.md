# DiscShelf 1.1

DiscShelf manages ISO, VHD, VHDX and IMG files on a Windows PC. Run `DiscShelf.exe` from the PC with the iodd connected. The single-file build uses the x64 .NET 10 Desktop Runtime. It has no installer, background service or scheduled task.

## Using the library

1. DiscShelf looks for the volume labeled **iodd**, preferring K:. Use **Change folder** to select a different local drive or directory for this session. The next launch will look for iodd again.
2. On opening a library, DiscShelf reads the filenames and checks supported releases over HTTPS. It sends requests for release information to publishers and mirrors. It does not upload your inventory. You can stop checking and still manage the local files.
3. Click a row for its full path and available actions. Use **Ctrl+F** to search, or select a folder on the left. **F5** rescans the library after you copy files in Explorer. **Check for updates** refreshes release metadata for the whole library.
4. Select **Update** for one image or use the green update button to review a batch from the current view. Deselect anything you want to keep. The download and free-space estimates use server headers when available. The queue processes one image at a time.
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

**Download to PC only** fetches the selection into **%LOCALAPPDATA%\DiscShelf\Downloads**. Each verified ISO gets a folder based on the publisher checksum. This option leaves your image drive untouched. You can open the downloads folder from the completion screen. Plan enough free PC space for the entire selection when using this option.

**Update drive** downloads and verifies on the PC first, then copies and checks the image on the destination. Allow space on the PC for at least one ISO. If the previous transfer stopped, DiscShelf checks any matching copy on the PC before reusing it. The PC copy is removed after a successful installation. Move it to another folder first if you want an independent copy.

The drive transfer limit defaults to 12 MiB/s for both writing and checking local data. You can choose 6, 12, 24 or 48 MiB/s for this session. A lower limit reduces sustained drive activity. It cannot correct a failing USB link or device.

If a drive disappears or remounts, the queue stops. Check the cable, port and power, then reconnect and choose **Rescan drive**. Check the current and previous files in the library and Trash before retrying. Try a single small image first and leave **Keep previous image in Trash** checked. Stop writes if the problem returns. See [iODD troubleshooting](https://help.iodd.kr/troubleshooting/error-messages) for connection and power guidance.

A download needs a matching SHA-256 or SHA-512 checksum. DiscShelf stages the image on the same volume, checks the format, flushes the file and reads it back before replacement. It checks for filename collisions and changes to the selected file or volume. The checksum comes from the publisher or distribution mirror over HTTPS. DiscShelf does not verify PGP signatures. You can independently check signatures before using **Replace from file**.

Individual updates and local replacements default to keeping the previous file. For batches, the previous image is permanently removed after verification unless you check **Keep previous images in Trash**. Kept copies take space. Leave enough free space for the entire next download.

**Delete** moves the selected image into DiscShelf’s Trash. The file stays in a `.DiscShelf` subfolder beside the original, with a unique name and a `.removed` suffix. Choose **Restore** to put it back. If another file already has that name, move the current file aside first. **Empty trash** and **Delete permanently** require confirmation and cannot be undone through the app.

Cancel stops a transfer before the next commit. Completed images stay installed. Leave the drive connected until operations finish. Incomplete transfers left after an interruption appear in Trash on the next scan. Close other DiscShelf instances before removing unfinished transfers. Disconnect any mounted image from the iodd before replacing or deleting it.

## Release coverage

The catalog targets common x86-64 editions, including the original mix of desktops, server DVDs and utilities on the iodd. It keeps Ubuntu LTS media on LTS releases and follows the installed major branch for AlmaLinux and FreeBSD. Bazzite checks use the specific stable image variant. An older Nobara Official image requires individual review before switching to Desktop.

Windows 10 and 11 consumer checks compare feature versions. Obtain the correct Windows language, edition and refresh through Microsoft, then replace from a local file. Older Windows releases, custom rescue images and some utilities are manual. The Unraid installer check shows the upstream version only. Keep using a VHD for the custom disk. Publisher URL or page changes may interrupt automatic checking. The app will show a check error when it cannot establish a match.

## Rebuilding

From the extracted source folder on Windows with the .NET 10 SDK, run the following commands in PowerShell.

```powershell
dotnet publish .\src\DiscShelf.csproj -c Release -o .\publish
dotnet run --project .\tests\Checks.csproj -c Release
```

Default tests run offline on disposable files under `work`. An optional live test downloads one small Alpine Virtual ISO, verifies it, tests replacement and restoration, and removes the test images.

```powershell
dotnet run --project .\tests\Checks.csproj -c Release -- --live-test
```

Product patterns live in `src/Catalog.cs`, release checks in `src/Feeds.cs` and file operations in `src/Library.cs`. The remaining files implement the WPF interface.

## Artwork

Several product marks come from [Simple Icons](https://github.com/simple-icons/simple-icons) version 15. The collection’s CC0 text is included in `Simple-Icons-LICENSE.md`. Individual sources are listed in `src/Icons.json`. Product names and logos belong to their respective owners.
