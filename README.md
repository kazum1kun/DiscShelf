# DiscShelf 1.13.0

DiscShelf manages ISO, VHD, VHDX and IMG files on a Windows PC, plus the original SteamOS, FydeOS and Unraid disk archives. Run `DiscShelf.exe` from the PC with the iodd connected. The single-file build uses the x64 .NET 10 Desktop Runtime. It has no installer, background service or scheduled task.

[Build and test](#rebuilding) · [Release history](HISTORY.md) · [Quick guide](docs/guide.html)

![Explore cards showing project popularity and reader ratings in dark mode](docs/explore.png)

## Explore

DiscShelf opens in **Explore**. While you browse, the app checks supported images already in your library. Watch the progress at the bottom of the window or select **Stop checking**. The **Updates** count changes as results arrive. Select **Updates** to review and start transfers.

1. Browse **514 projects** in [14 families](docs/guide.html#catalog). Choose from **681 ISOs and 7 fixed VHDs** across 395 projects. Another 119 have project links and local import. Combine a family and a category, such as **Arch** and **Gaming**. Search for **Debian Live KDE** to go straight to that desktop. Select **Not on drive** to see projects missing from your library.
2. Open a card to choose an edition. A search for a specific edition takes priority. Otherwise, the picker prefers an edition on the drive. For new downloads, Ubuntu defaults to LTS. FreeBSD, Rocky Linux, AlmaLinux and CentOS Stream start on the latest listed major release and track that branch on later updates.
3. For a new image, choose **Save to** and select **Download & install**. The suggested folder is **Linux** or **Utilities** for recovery tools. A cached image offers **Add to drive**. The arrow beside the main action includes **Download to PC only**.
4. A current image shows its version, size and folder. Choose **Show in library** to find it, or **More** for another copy, a PC download or a reinstall. For an available update, review the version change and choose **Update**. The arrow includes **Keep both versions…**. Pinned images and multiple copies open in the library for individual review.

Choose **Popular** for the [DistroWatch top 500](https://distrowatch.com/dwres.php?resource=popularity), in order by three-month page hits. Each ranked project appears once. **All projects** also includes separate editions and utilities. **New to Explore** includes the 405 additions.

- **View details** or **View editions** opens a download. For 286 new projects, the catalog lists 417 ISOs from [DistroScope](https://www.distroscope.com/en/api/). These downloads require the recorded size and SHA-256, even with **Verify download** off. Catalog revisions bring new versions. DiscShelf recognizes the listed filename and, when available, its predecessor.
- **Local import** means there's no indexed download. Choose **View project** for the project links or **Add local ISO…** to match an existing file. Some projects only offer source code, device-specific images or account-based downloads. Local matches for these projects stay out of automatic updates.

![DistroWatch Popular showing a local import, an indexed ISO and existing editions](docs/popular.png)

### Update the distro catalog

The executable includes the [complete JSON catalog](catalog/catalog.json) with 702 image definitions and 119 local profiles. It includes the 12 Windows families, Macrium Rescue, the Unraid installer ISO, source links, dated PikaOS builds, DistroWatch data and 35 archived Windows references.

Select the gear next to **Explore** or choose **About → Distro catalog**. Choose **Import JSON…** and try [the sample catalog](catalog/example.json). It enables direct downloads on the OpenBSD card and adds Edu to Debian. Its live Debian Edu rule takes precedence over the indexed ISO. Review the affected editions and publisher sites before applying. Changes also reach local imports, existing image matches and update checks.

For online updates, paste a GitHub file link or direct HTTPS URL for a **signed** catalog. Choose **Preview**, verify the signing key fingerprint and select **Connect**. When a new revision is available, review the changes and choose **Update catalog** or **Later**. **Check now** runs a manual check. The last approved copy works offline, with the built-in catalog as a fallback.

[Write, test and publish definitions](catalog/README.md) for ISO listings, version folders, per-file checksums and GitHub release assets. The app accepts data only. New conversion formats and specialized publisher workflows can still require an app update.

### Read the Explore cards

- **Popularity** shows a project’s [DistroWatch rank by average daily page hits over three months](https://distrowatch.com/dwres.php?resource=popularity). This measures reader interest. Five bars mean the top 10, four mean ranks 11–25, three mean 26–50, two mean 51–100 and one means 101 or lower.
- **★** shows the [average reader rating](https://distrowatch.com/dwres.php?resource=ranking&sort=votes) out of 10. The count in parentheses tells you how many ratings contributed. **Unranked** and **No ratings** indicate missing data.
- Hover over the numbers for the project, page hits, rating count and snapshot date. Open **Details** or **Advanced options** for the DistroWatch link. Editions such as Fedora Server share their project’s figures. Distributions with their own listings, such as Kubuntu, have separate scores.

The 31 December 2026 snapshot works offline. DiscShelf uses local initials for projects without bundled artwork. The original release checks still use publisher download sites.

### Downloads

Filter by **ISO images** or **Fixed VHDs** to choose a format. DiscShelf never flashes a disk.

- **Slackware** uses a 64-bit installation DVD and SHA-256 from Slackware’s mirror service.
- **FydeOS** offers the Intel Modern, Intel Slim and AMD graphics ZIPs. DiscShelf checks for the expected BIN inside the archive. The publisher provides a SHA-256 for each ZIP.
- **BigLinux**, **Q4OS** and **PCLinuxOS** publish MD5. DiscShelf checks for transfer errors using MD5. This cannot establish authenticity.
- **GNOME OS** offers separate Preview and Nightly ISOs. **SteamOS** provides Valve’s compressed Steam Deck recovery image. Read and accept Valve’s current license in DiscShelf to download it. Neither project supplies a usable SHA-256 here.
- **PikaOS** uses live Full and Minimal releases when reachable. If the release page refuses access, DiscShelf offers the catalog builds from 30 December 2026 and labels them accordingly. It checks the published SHA-256 when available. If the server denies access to the checksum, review the limited checks before downloading. A malformed checksum or mismatched filename stops the operation.

Downloads without a publisher or indexed SHA-256 or SHA-512 require individual approval and stay out of **Update all**. The app checks the file size, format and source. Where no checksum is available, it also checks the server’s file identifier. A local SHA-256 protects each cached copy against later changes. This tells you whether the PC copy has changed since download. Keep the adjacent `.sha256` file with the cached copy. The original archive option is available for use with other imaging tools.

Review aerynOS alpha and KDE Linux testing images individually. Both stay out of Update all. For projects without a comparable build date or version, use the checksum comparison before replacing anything.

Offline tests scan the public sample filenames in `tests/ExploreSamples.tsv`. Indexed releases are checked against the bundled catalog. Run the checks project with `--explore-live` to check discovery and update metadata for every edition, or `--explore-links` to also request headers or a small byte range from the download links. Add one or more product IDs after `--explore-links` to test individual editions. Use `--explore-additions` to check the **New to Explore** collection, including small file signature samples where supported. The optional `--explore-install-live`, `--explore-trisquel-live` and `--explore-mini-live` tests download Alpine Virtual, Trisquel Net install or the Ubuntu Mini ISO into a disposable library, verify the copy and remove the test image.

## Bazzite and Unraid installer updates

**Bazzite** keeps the same ISO filenames across releases. For AMD / Intel, NVIDIA Open and Deck, DiscShelf reads a 2 KiB sector from the local ISO and requests the same sector from [Bazzite](https://bazzite.gg/). It compares the embedded UTC build times even for equal-sized files. Only newer builds join **Update all**. If a build date is unavailable or conflicting, compare the publisher’s SHA-256 from the image details. A matching date and size alone cannot verify the contents.

**Unraid Installer** follows [stable installer releases](https://github.com/unraid/bootable-unraid-installer/releases), including service packs. In **Explore → Fixed VHDs**, choose **Bundled** for a disk with the OS payload or **Online** for a smaller installer that needs internet access at setup. Older VHDs without an edition suffix upgrade to Bundled. Explicit online and bundled versions keep their edition. Existing online ISOs and original IMG ZIPs keep their format. With verification enabled, DiscShelf checks the download against the SHA-256 from the release asset.

Unmount the installer before updating. The new VHD starts with fresh settings. DiscShelf always saves the previous Unraid VHD in **Trash**, including during a batch. Check any persistent data you need before emptying Trash. This updates installation media only.

## SteamOS and FydeOS

1. Select **Explore → Fixed VHDs** and open **SteamOS** or **FydeOS**. Pick the correct graphics hardware for FydeOS. SteamOS downloads require acceptance of [Valve’s license](https://store.steampowered.com/steamos/download/?ver=steamdeck).
2. Leave **Image format** on **Fixed VHD · iODD virtual USB**. Both **Download to PC only** and **Download & install** automatically extract and convert the partitioned disk. Select **Original archive** to keep the publisher's format instead. Existing archive copies are preserved.
3. Allow PC space for the compressed download and expanded VHD together. FydeOS shows the expected size when the ZIP header includes it. SteamOS size is checked during extraction. A completed VHD stays on the PC if copying fails. Pause and cancel also work during extraction.
4. On the [iODD Mini](https://help.iodd.kr/product-reference-wiki/iodd-mini), mount the VHD as a virtual USB drive and select it from the computer's boot menu. Boot compatibility depends on the target hardware. The VHD must be contiguous. DiscShelf checks this before publishing on iODD volumes.
5. To convert a saved ZIP or BZ2, open the archive’s library row and choose **Convert to fixed VHD…**. You can also drag the archive onto DiscShelf. Keep the original publisher filename. Local conversion leaves the source untouched and requires no new download.

The converter reads the single matching [FydeOS BIN](https://fydeos.io/download/pc/) or the Steam Deck recovery IMG from its bzip2 stream. It checks archive integrity, partition layout and whole 512-byte sectors, then appends a fixed VHD footer. The raw sectors and boot partitions stay unchanged. DiscShelf limits an expanded disk to 64 GiB. The local SHA-256 beside a cached VHD covers the generated file. A publisher checksum covers the original download.

Updates preserve the existing format, including previously saved archives. FydeOS VHDs can join **Update all**. Review SteamOS individually to accept its terms. The optional full tests `--fyde-vhd-live`, `--unraid-vhd-live` and `--unraid-online-live` download the selected archive and verify a converted VHD in a disposable PC library.

## About and appearance

Select the **ⓘ** beside DiscShelf in the sidebar to see the installed version, author, project repository and author’s GitHub profile. Open **Credits and licenses** to read the included licenses offline.

Choose **Auto**, **Light** or **Dark** below **Trash** in the sidebar. **Auto** is the default and follows the Windows app theme, including changes while DiscShelf is running. The other two options keep the selected appearance regardless of the Windows setting. You can switch during a transfer without changing its progress or pause state.

DiscShelf saves your theme choice on this PC in `%LOCALAPPDATA%\DiscShelf\appearance.txt`. If it cannot read the setting, the app starts in **Auto**. Windows settings and the files on the drive are unaffected.

## Using the library

1. DiscShelf looks for the volume labeled **iodd**, preferring K:. Use **Change folder** to select a different local drive or directory for this session. The next launch will look for iodd again.
2. DiscShelf checks supported library images in the background after scanning. It requests release information from publishers and mirrors over HTTPS. It does not upload your inventory. The Explore catalog is stored locally. Opening an edition checks its download separately.
3. Click a row to see its status. Use **More** for actions such as editing, verifying and deleting. Expand **File and source details** for the full path, release files and checksums. Use **Ctrl+F** to search, or select a folder on the left. **F5** rescans the library after you copy files in Explorer. **Check for updates** refreshes release metadata for the whole library.
4. Select **Update** for one image or use the green update button to review a batch from the current view. Deselect anything you want to keep. The download and free-space estimates use server headers when available. The queue processes one image at a time. Each successful install updates the row, drive space, and counts immediately. Finished items leave the **Updates** view and appear in **All images**.
5. **Add local image** copies a local file into a library folder. You can also drag one file onto the window. **Replace from file** copies an image of the same format and keeps the source file. The selected filename becomes the new name on the drive.

The scan skips the top-level backup folder, hidden and system entries, folders starting with a dot or dollar sign, and file-system links. Automatic matching accepts publisher filenames and the dated copies DiscShelf creates. Unrecognized images remain available for local operations.

### Match a local ISO

Before copying, DiscShelf shows the distro, edition and any version it recognizes from the filename. Choose **Change** to correct the match or **Choose distro** for an unrecognized ISO. Pick a project and one of its ISO editions from Explore. You can type the first letters of a project to find it. **Reset** restores filename detection. You can also copy an unrecognized ISO without choosing a match.

For a manual match, DiscShelf keeps the original filename and saves your choice in the adjacent `.DiscShelf` folder. The match follows the ISO through Trash and Restore. It is tied to its folder, filename, size and modification time. Moving or renaming an ISO outside DiscShelf can break the match. Windows media still need a recognizable filename for edition and language checks.

A manual match leaves the installed version **Unknown**. DiscShelf checks the selected edition using Explore’s default release branch and puts it under **Needs review**. Use **Verify checksum** when available to compare the ISO with the published build. These copies stay out of **Update all** until you replace them with a recognized release.

### Edit or pin an existing image

Open the image and choose **More → Edit image…**, or use its **…** menu. Select the matching distro and edition, then choose **Save changes**. **Reset** restores filename detection. The editor offers ISO editions for ISOs and fixed VHD editions for VHDs. It checks the disk layout before applying a new VHD match. Other formats support labels and pins.

**Version label** is optional and searchable. It does not affect the publisher lookup or serve as evidence of the installed version. **Pin this version** keeps just this file out of updates and prevents replacement until you unpin it. You can still check the latest release, verify the image or deliberately move it to Trash. Use **… → Pin version** or **Unpin version** for a quick change. When adding a new ISO or VHD, the same settings are under **Advanced options**.

DiscShelf saves these settings in the adjacent `.DiscShelf` folder. Editing keeps the original image, path and modification time intact. Pinning and changing a label preserve the last release check. A different edition starts a fresh check.

### Keep multiple versions

- Open the arrow beside **Update** and choose **Keep both versions…**. For a current release, use **More → Add another copy…** in Explore. A pinned image offers **Add alongside…** in its library details when an update is available.
- For an older release you already have, use **Add local image**. Explore still offers the current publisher release. The confirmation screen shows **Save as** when DiscShelf will add a date.
- **Show in library** shows all copies of the selected edition. Expand **File and source details** to switch between them. If several visible versions would update to one destination, **Update all** picks the newest eligible unpinned copy. When the latest version is already there, the others are kept. Pin any version you want protected even if the newer copy moves.

### Dated ISO filenames

Bazzite, Aurora, Bluefin, RakuOS and Peppermint OS reuse ISO filenames. For these editions, DiscShelf automatically dates new drive copies from Explore, updates and recognized local imports. For example, `bazzite-stable-live-amd64.iso` can sit beside `bazzite-stable-live-amd64-2026-05-15_074453Z.iso` in the same folder. Both remain detectable after a rescan.

- Bazzite uses the build timestamp inside the ISO when available.
- Other downloads use the server’s file date plus ten characters of the publisher checksum to distinguish builds from the same day. If the date is missing, `saved-` marks the day DiscShelf checked the release.
- A local import without a recognized build timestamp uses `file-` and the file’s modification time. A DiscShelf date is added only once.

Dates are in UTC. They help identify files. Update checks still use publisher data and the contents of the image. DiscShelf keeps the original publisher name in the PC download folder. Rescanning leaves existing files alone. **Update** still replaces the selected copy. Choose **Keep both versions…** to keep both. If the exact destination name is occupied, choose another folder.

## Windows installation media

**Check for updates** compares both the feature version and the monthly ISO refresh where the filename provides one. For example, two Windows 11 25H2 images released in March and November have different dates. The local file’s modification date never determines which release is newer.

![Sample Windows library showing different monthly updates](docs/windows.png)

The green **Update** button above the list includes Windows ISOs with a newer release, a direct link, an indexed size and a SHA-256 checksum. You can mix Windows, Linux and utility images or use **Download to PC only** for the whole selection. Windows images that need a link, a local file or a decision about their version stay available for individual review. Use **Change source** beside an uncached Windows ISO to override its mirror for one batch. Each Windows selection has its own link.

![Choosing Windows and Linux updates together](docs/win-batch.png)

If several visible Windows images in one folder share the same destination, the batch replaces the newest eligible copy once. The other copies stay in place. To replace a different one, open its row instead. DiscShelf skips occupied Windows destinations. A declined HTTP request is reported while the remaining queue continues. Drive errors and integrity failures stop the queue.

**Check for updates** looks up the catalog again each time. For supported monthly Windows 11 and Server uploads, the year, month and build come from the release and checksum records. A January refresh can follow December automatically across a year boundary. If a mirror lags behind, check again later. Automatic matching depends on the catalog, index and mirror continuing to publish compatible records.

### Updating a single Windows ISO

1. Select **Update** on the Windows row you want to replace. Check the language, edition and architecture. Expand **Advanced options** to compare filenames and see the indexed SHA-256.
2. Use the default mirror or choose **Advanced options → Open ZeroFS & capture** to open the exact file listed on [Massgrave](https://massgrave.dev/windows_11_links). The button name follows the file host. **Massgrave list** opens the relevant catalog and targets the ISO name in browsers that support text highlights.
3. Complete any browser check. Copy the file link from your browser’s Downloads list and switch back. DiscShelf checks the clipboard once for a newly copied HTTPS link containing the expected filename. You can also use **Paste link** or **Ctrl+V** for a link that hides the filename. Paste a file URL, not a web page. **Use default** clears the override.
4. Choose **Update**, or open its arrow for **Download to PC only**. Temporary links stay with this transfer. If the browser has already started the same transfer, cancel the duplicate or let the browser finish and use its file. A server may restrict a link to the browser session.
5. If you download through a browser, return to the dialog once the download completes. DiscShelf looks for the exact filename and byte count in the local Windows Downloads folder. Use the arrow beside **Update** for **Choose ISO…** if the file is elsewhere or renamed. Browser downloads remain on your PC.
6. Leave **Keep previous image in Trash** on to retain a rollback copy. If two older images in a folder point to the same new ISO, only the one you select is replaced. The other shows **On drive** after the new image is present.

Windows updates always verify size and SHA-256 before writing to the library, including when **Verify non-Windows downloads** is off in a mixed batch. The extra drive read-back follows **Verify drive copy**. **Current** indicates that filename and length match. To check actual bytes on an existing drive, open the row and select **Verify checksum**.

### Coverage and sources

- **XP, Vista, 7, 8 and 8.1** use an offline index of 35 English ISOs with direct links for 31. The index distinguishes service packs, Windows 7 SP1 updated media, Windows 8.1 Update, N editions, and the listed XP volume media. Other editions may require local replacement. The archive status says nothing about current security support.
- **Windows 10 and 11** follow matching Consumer or Business media. LTSC stays on its installed year and keeps IoT separate. Server stays on its current generation. 26H1 media is checked separately. An unknown month or conflicting media ID needs review. The Microsoft feature version is a fallback when exact catalog information is unavailable.
- **Release data** comes from the [Massgrave installation media catalog](https://massgrave.dev/genuine-installation-media). DiscShelf looks up the public catalog filename in [files.rg-adguard.net](https://files.rg-adguard.net/search) and requires a unique record with matching filename, byte count and SHA-256. It sends no drive paths or custom filenames. The [archive data](catalog/catalog.json) under `windowsArchive` was collected on December 30, 2026 and cross-checked against the [MVS dump](https://awuctl.github.io/mvs/). Fields identify the ISO, size, SHA-256, reference record, file page and optional direct mirror directory.
- **Direct downloads** include [Internet Archive](https://archive.org/) and the [Bob Pony archive](https://dl.bobpony.com/windows/). For English (US) x64 Windows 11 Consumer and Windows Server, DiscShelf looks up each monthly build. It also checks selected Windows 10 22H2 releases. DiscShelf compares the original ISO's filename, size and SHA-1 in the [archive metadata](https://archive.org/developers/md-read.html) with the independent index. The full download must pass the SHA-256 check. An `ia:` prefix in the offline index identifies an Internet Archive item.
- **Alternative sources** include [NTriver](https://ntriver.org/drive) and the catalog’s file hosts. Save the ISO or paste a direct HTTPS file link. The hosts and file index are third parties. Matching the index checks file integrity but cannot establish Microsoft provenance. The Microsoft page remains available in image details. DiscShelf includes no Windows image, license key or activation tools.

## MemTest86 Free

1. Open **Explore → Recovery → MemTest86**. Choose the format and folder, then select **Check release**. The drive label sets the default format. You can also use the **ISO images** or **Fixed VHDs** filter, or search for **MemTest86 VHD** or **MemTest86 ISO** to preselect a format.
2. For an iODD Mini, choose **Fixed VHD**. DiscShelf reads the disk image from [PassMark’s USB download](https://www.memtest86.com/download.htm) and adds a fixed VHD footer on the PC. Select **Download & install** or **Add to drive** for a cached file, then mount the file on the [iODD Mini](https://help.iodd.kr/product-reference-wiki/iodd-mini) as a removable virtual USB disk and boot in UEFI mode. DiscShelf never runs ImageUSB or formats a physical drive.
3. For a regular USB drive or an ISO library, choose **UEFI ISO**. DiscShelf extracts the latest ISO from [PassMark’s CD/DVD page](https://www.memtest86.com/tech_booting-cd-dvd.html). PassMark offers it without support. A plain USB stick needs a compatible boot menu to start an ISO. Copying the file alone will not make the stick bootable.
4. Choose **Download to PC only** to keep either image on the PC. **Check for updates** tracks the two formats independently. An existing ISO stays an ISO. Use the MemTest86 card to add the VHD alongside it. For a newer build of an installed format, the card opens the update review. Unmount the image before replacing it. Save any reports you need from inside the old VHD first.

![MemTest86 format and folder picker](docs/memtest.png)

The MemTest86 pages use stable links, and the ISO page omits the version. Each release check reads the small ZIP into memory once per installed format and inspects the embedded Free edition version and build. Saving a new file requires confirmation. DiscShelf names it `memtest86-<major>.<minor>.<build>.vhd` or `.iso`. Names without a version, such as `memtest86-iso.iso`, get individual review. Memtest86+ is a separate project.

DiscShelf reserves space for the fixed VHD before copying. On a volume labeled **iodd** it checks whether the file occupies one continuous run before installing it. If Windows cannot confirm this, the old image stays in place and the PC copy remains available. Try the Upload option in [iODD VHD Tool++](https://help.iodd.kr/product-reference-wiki/vhd-tool-plus-plus) or select the ISO.

## What the status means

| Status | What you can do |
| --- | --- |
| Update | Review a newer matching release and its source. Direct Windows downloads can join a batch. |
| Pinned | New releases are still checked. Unpin the file to replace it or add the latest alongside it. |
| On drive | The current release is already in the folder. This earlier image was kept. |
| Current | The version or build matches the release. Open the row to compare checksums when a reference is available. |
| Review | Check a possible edition transition, a download needing approval or a release that needs a local replacement. |
| Catalog build | PikaOS live release data was unavailable. Check the publisher for newer builds. |
| Compare or Different | A stable filename can be reused. Compare the checksum or review a known difference in size or content. A difference alone does not establish which file is newer. |
| Same release | The release identifier matches. The check may exclude monthly media refreshes. |
| Local newer | Automatic downgrades are disabled. |
| Manual | Open the publisher link if available, then choose a local file. You can paste a SHA-256 or SHA-512 checksum. |
| Retry | A release check failed. Retry it or use the publisher page. |

## Updating and undoing changes

**Download to PC only** saves each image under **%LOCALAPPDATA%\DiscShelf\Downloads**. Its subfolder uses the reference checksum, the MemTest86 ZIP hash or an identifier for a download that required individual review. Existing rows show **On PC** as downloads finish. The drive stays unchanged. Open the downloads folder from the completion screen. Plan enough free PC space for the expanded images.

**Update** downloads on the PC first, then copies to the destination. Allow space on the PC for at least one full image. DiscShelf reuses matching downloads from earlier transfers. The PC copy is removed after a successful installation. Move it to another folder first if you want an independent copy.

Open **Details** or **Advanced options** in Explore to inspect filenames, checksums and the publisher’s site. **Advanced options** on a local import includes the source path, version label, pin and optional checksum.

### Transfer reports

Reports show how many images finished, any skipped checks and what to do if a transfer stops. Expand **Transfer details** for the list of completed files, verification results and full error messages. You can select and copy the text. After an interruption, **Open PC downloads** is in that section when the folder exists. After a PC-only download, the link is visible immediately.

### Transfer controls

Use **Transfer settings** in the sidebar to save defaults on this PC. The initial settings are **Unlimited** with both verification options enabled. Changes under **Advanced options** apply only to the current transfer or batch. A warning stays visible whenever optional verification is off.

- **Drive speed** applies to drive reads and writes. Choose 6, 12, 24 or 48 MiB/s, or **Unlimited** to remove the app's speed cap. Network downloads are always uncapped.
- **ETA** estimates the time left in the current step from the remaining bytes and the average transfer speed. It resets when the next download, extraction, copy or verification begins. It stays hidden while paused or when the size or speed is unknown.
- **Direct image downloads** use up to four simultaneous HTTP connections for files of at least 32 MiB. DiscShelf uses the built-in .NET HTTP client. The server must provide a length, byte ranges and a strong ETag identifying the file. If the additional requests cannot confirm matching ranges, DiscShelf keeps the original single connection. Pause and cancel apply to the entire download. The speed shown is the combined average for the current step.
- **Verify download** checks the PC file against the publisher's SHA-256 or SHA-512 checksum, including when reusing a cached file. For MemTest86, DiscShelf checks the ZIP entry’s CRC and compares the PC file to a SHA-256 hash calculated during extraction or conversion. These checks detect corruption. PassMark provides no separate image checksum on these pages. Turn this setting off to skip optional download checks. Downloads requiring review for limited verification keep their local checks.
- **Verify drive copy** reads the staged file back from the drive and compares it with the source. Turn it off to skip the extra full drive read. An optional checksum you enter for a local file is always checked. Leave the field blank if you don't want to compare against an expected value.
- **Pause** stops after the current I/O operation and holds the queue. **Resume** continues the active job. A pause keeps the files open. Leave the drive connected and the app running. A server can close an idle download connection during a long pause. If that happens, retry the image.
- **Cancel** works while paused. It stops before the next installation. An installation already committing its final file moves finishes safely. Completed images stay installed.

Skipping checks can let damaged files go unnoticed. With both checks off, DiscShelf still checks the image format, known lengths, available space, destination and drive identity. For an unstable connection, keep the previous copy in Trash and leave both checks on. You can compare a saved image with the published checksum from its details later.

If a drive disappears or remounts, the queue stops. Check the cable, port and power, then reconnect and choose **Rescan drive**. Check the current and previous files in the library and Trash before retrying. Try a single small image first and leave **Keep previous image in Trash** checked. Stop writes if the problem returns. See [iODD troubleshooting](https://help.iodd.kr/troubleshooting/error-messages) for connection and power guidance.

Other automatic downloads require a listed checksum from the publisher or distribution mirror over HTTPS. DiscShelf stages and flushes the image on the same volume before replacement. It checks for filename collisions and changes to the selected file or volume. DiscShelf does not verify PGP signatures. You can independently check signatures before using **Replace from file**.

Individual updates and local replacements default to keeping the previous file. In a batch, DiscShelf permanently removes previous images after installation unless you check **Keep previous images in Trash**. Unraid VHD updates always keep the old VHD. Kept copies take space. Leave enough free space for the entire next download.

**Delete** moves the selected image into DiscShelf’s Trash. The file stays in a `.DiscShelf` subfolder beside the original, with a unique name and a `.removed` suffix. Choose **Restore** to put it back. If another file already has that name, move the current file aside first. **Empty trash** and **Delete permanently** require confirmation and cannot be undone through the app.

Leave the drive connected until operations finish. Incomplete transfers left after an interruption appear in Trash on the next scan. Close other DiscShelf instances before removing unfinished transfers. Disconnect any mounted image from the iodd before replacing or deleting it.

## Release coverage

The catalog targets common x86-64 editions, including the original mix of desktops, server DVDs and utilities on the iodd. It keeps Ubuntu LTS media on LTS releases and follows the installed major branch for AlmaLinux and FreeBSD. Bazzite checks use the specific stable image variant. An older Nobara Official image requires individual review before switching to Desktop.

Unrecognized Windows editions, custom rescue images and some utilities use local replacement. Publisher URL or page changes may interrupt automatic checking. The app will show a review or retry action when it cannot establish a match.

## Refresh the Explore catalog

Run `pwsh ./tools/Update-Community.ps1` to refresh DistroWatch page hits and ratings. To reuse saved pages, pass `-FromFolder <directory> -Captured yyyy-MM-dd` with `popularity.html` and `ratings.html`. New top 500 projects start with a local profile. Review their details and keep the first title of each shared record as the featured card.

Run `pwsh ./tools/Update-IndexedImages.ps1` to check indexed releases. Use `-Project slax` for one project. Both tools accept `-CatalogFile`. Follow the [review and publishing steps](catalog/README.md) before distributing a new revision. Run the checks project with `--catalog-guide` to generate the family list between the catalog markers in the guide.

## Rebuilding

Run these commands in PowerShell from the extracted source folder with the .NET 10 SDK. The first build restores [SharpZipLib 1.4.2](https://www.nuget.org/packages/SharpZipLib/1.4.2) from NuGet for bzip2 and CRC checks. The runtime library and its [MIT license](SharpZipLib-LICENSE.txt) are embedded in the single-file build.

```powershell
dotnet publish .\src\DiscShelf.csproj -c Release -o .\publish
dotnet run --project .\tests\Checks.csproj -c Release
dotnet run --project .\ui-tests\UiChecks.csproj -c Release
```

Default tests run offline on disposable files under `work`. The WPF tests run off-screen with a simulated server, a temporary theme preference and simulated Windows appearance changes. An optional live test downloads one small Alpine Virtual ISO, verifies it, tests replacement and restoration, and removes the test images.

```powershell
dotnet run --project .\tests\Checks.csproj -c Release -- --live-test
```

To test both current PassMark packages, use the optional live check below. It leaves the generated files under `work/memtest-*/library` for inspection. Allow about 1 GiB of free space on a local drive.

```powershell
dotnet run --project .\tests\Checks.csproj -c Release -- --memtest-live
```

The first Windows test checks catalog and checksum records for sample releases. The second opens direct downloads for Windows 11, Server 2025, Windows 10 and Windows 7. It checks the reported sizes and reads the first 64 KiB of each ISO without saving the files.

```powershell
dotnet run --project .\tests\Checks.csproj -c Release -- --windows-live
dotnet run --project .\tests\Checks.csproj -c Release -- --windows-direct-live
```

[catalog/catalog.json](catalog/catalog.json) supplies the complete built-in definitions. `src/Definitions.Full.cs` validates full snapshots, and `src/Definitions.cs` handles additions and overrides in both formats. `src/Catalog.cs` and `src/ExploreCatalog.cs` expose the active catalog to the library and Explore. Release checks live in `src/Feeds.cs` and file operations in `src/Library*.cs`. Windows parsing and reference lookup live in `src/WindowsMedia.cs`, with archive matching in `src/WindowsMirror.cs`. The MemTest86 reader and converter are in `src/MemTestPackage.cs` and `src/FixedVhd.cs`.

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
| [Garuda Linux](https://garudalinux.org/) | Garuda Linux, [GPL version 3](https://www.gnu.org/licenses/gpl-3.0.html). The vector source is in `src/Icons.json`. |
| [Rocky Linux](https://rockylinux.org/) | Rocky Linux, [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/) |

Devuan’s vector mark comes from [font-logos](https://github.com/lukas-w/font-logos/blob/master/vectors/devuan.svg). The PNG files in `src/Logos` are small display copies of project icons. Some marks come from [DistroWatch](https://distrowatch.com/). The pearOS, aerynOS, MiniOS, Archcraft and Bluefin vectors use paths from their projects’ site icons. The PassMark MemTest86 logo comes from a [copy hosted by Le Crabe Info](https://lecrabeinfo.net/app/uploads/2022/02/memtest86-logo-62138ff9f4169.png). Each file's source URL appears beside its entry in `src/Icons.json`.
