# DiscShelf distro catalog

DiscShelf 1.14 reads both the complete schema 2 catalog and schema 1 files from DiscShelf 1.12. The same definitions drive Explore, local matching, release discovery and updates.

## Try the example

1. Open **Explore** and select the gear beside the heading. You can also choose **About → Distro catalog**.
2. Choose **Import JSON…** and select [example.json](example.json). Expand **Review editions and sources** and select **Apply catalog**.
3. Open the existing OpenBSD card to download an ISO. Debian now includes Edu netinst, and its live rule takes precedence over the indexed Debian Edu filename. Reset to the bundled catalog to restore the indexed edition.
4. Choose **Use built-in catalog…** to disconnect and remove the custom definitions. This leaves the disk images in place. A manually selected custom edition needs its definition to be recognized again.

A local import is a snapshot. Edit the source and import it again to test changes. The program saves a validated copy under `%LOCALAPPDATA%\DiscShelf\catalog-v1.json`. It never loads definitions from a connected image drive automatically. Only accept catalogs from publishers you trust. A definition can change the servers used to find, download and verify an ISO.

## Edit the full catalog

[**catalog.json**](catalog.json) is the working copy of the file embedded in DiscShelf 1.14. Every executable includes it. A separate JSON file is only needed to edit, import or publish a revision. Keep `schema` at 2 and increase the positive integer `revision` before publishing a change. App versions and catalog revisions are independent.

| Section | What it controls |
| --- | --- |
| `editions` | All 285 native image identities in detection order. Each has an ID, display name, edition, icon, publisher site, filename pattern and feed. Optional fields select a variant, initial filename, comparison method, format or dated fallback. |
| `sources` | Lookup addresses shared by each feed. For ordinary editions, edit an existing URL or GitHub repository here when a publisher moves. Keep the same field names and path conventions. |
| `projects` | The 109 original Explore cards and their ordered edition IDs. The first ID is the default. Edit the summary, category, family, order and `added` flag. Keep the same membership. |
| `rules` | Up to 512 new ISO definitions or replacements. Each uses the fields described below. This is the place to change a filename layout, add an edition or introduce a new distro. |
| `community` | The snapshot date and DistroWatch statistics. Each record lists one or more Explore titles sharing a rank and rating. The first title is featured in Popular. Missing measurements are null. |
| `windowsArchive` | The offline identities, sizes, checksums and mirror references for 35 archived Windows images. These records are verified against the executable. |
| `extensions.distrowatch` | The 405 additional DistroWatch projects. Each has a local profile or one or more reviewed ISO editions. |
| Other `extensions` | Optional data for other tools. Choose unique keys such as `org.example.notes`. Unknown fields elsewhere and unsupported schemas fail validation. |

### Maintain the DistroWatch top 500

The three-month [DistroWatch ranking](https://distrowatch.com/dwres.php?resource=popularity) covers projects. A shared entry in `community.projects` can supply multiple cards, with the first one featured. Each additional project under `extensions.distrowatch` holds its own `id`, `title`, `category`, `family`, `summary`, HTTPS `site`, `rank`, `hitsPerDay`, `rating` and `ratings`. Missing measurements are null. Keep the combined ranks complete and unique from 1 to 500. Existing projects may move below 500.

Without `images` the card offers a project link and manual ISO matching. For indexed ISOs, specify the [DistroScope](https://www.distroscope.com/en/api/) slug as `distroScope` and a list of `images`. Each image needs a stable `key`, display `edition`, `version`, exact `file`, HTTPS `url`, lowercase `sha256` and `bytes`. Include `previous` and `previousVersion` together when an earlier release has a distinct filename. Keep filenames unique across editions. Every indexed download checks the catalog size and SHA-256. For live discovery use a rule instead.

Run the following from the repository root with PowerShell 7.5 or later. In the starter kit use the scripts beside `catalog.json` and pass `-CatalogFile ./catalog.json`.

```powershell
pwsh ./tools/Update-Community.ps1
pwsh ./tools/Update-IndexedImages.ps1 -Project slax
```

The first script refreshes ranks and ratings and adds local profiles for new entrants. The second checks existing indexed editions. Omit `-Project` to refresh all of them. Both accept `-CatalogFile` and `-FromFolder`. For offline use, supply `popularity.html` and `ratings.html` with `-Captured yyyy-MM-dd` for the first script and one DistroScope `<slug>.json` per project for the second. Review each new profile, changed release, URL and checksum. Validate the catalog and advance its revision before publishing. The app picks up indexed releases with catalog updates.

### Common changes

- **A mirror moved.** If Debian’s netinst folder moves, edit `sources.debian.manifest` to point to the new HTTPS checksum list. The existing matcher selects the newest netinst ISO in that directory. For a different folder layout, add a rule with the existing ID, `debian`.
- **A filename changed.** Copy the last rule in [example.json](example.json) into `rules`, then adjust `file`, `download` and `checksum`. An override preserves the native matcher. Add previous custom filename templates to `aliases` so older media still matches.
- **A new distro or edition appeared.** Copy the first two entries of the example’s `editions` array into `rules`. The OpenBSD card gains a download and Debian Edu joins Debian. A new project uses the category, family and description from its rules. Leave `projects` and the native `editions` list intact.
- **Community data changed.** In the source tree, run `pwsh ./tools/Update-Community.ps1 -CatalogFile ./catalog/catalog.json`. Review the changes and increase the revision. The refresh tool uses PowerShell 7.5 or later.

Remote and imported files cannot provide executable code or new native regular expressions. The reader compares the ordered native identities, patterns, icons, formats, handler names and variants against the bundled copy. Keep these fields intact. Ordinary publisher websites, release addresses and the PikaOS fallback filename, size and date can change. Protected publishers and Windows references must match the build. A new installer protocol, conversion type or authentication flow may need an app update.

## Publish later on GitHub

Start with a copy of the full catalog. For a smaller subscription, use schema 1 with only custom rules, as in `example.json`. Both formats contain the entire revision you want to offer. An ISO matching the existing rules normally needs no catalog change. Keep the unsigned input and signed output in separate files.

Run the signing helper from this folder with PowerShell 7.5 or newer. The first command creates a passphrase-protected P-256 key in your home folder under `.discshelf/catalog-key.pem`. Back up the key and keep both it and the passphrase private. A signature only ties future updates to the key you initially trust.

```powershell
pwsh ./Publish-Catalog.ps1 -InputFile ./catalog.json -OutputFile ./signed.json -CreateKey
```

On subsequent releases, reuse the same key.

```powershell
pwsh ./Publish-Catalog.ps1 -InputFile ./catalog.json -OutputFile ./signed.json
```

1. Put only the resulting `signed.json` at a stable public HTTPS location. No upload takes place in the signing helper. Avoid editing or reformatting the generated file.
2. Paste its GitHub file link or raw HTTPS URL into **Distro catalog**. For example, `https://github.com/OWNER/REPO/blob/main/signed.json`. Links with credentials, query parameters or redirects are unsupported.
3. Select **Preview** and compare the signing key fingerprint with the one printed by the publisher before choosing **Connect**. The catalog endpoint must work without a GitHub account or token.
4. DiscShelf checks the URL at startup and when you select **Check now**. Where supported, it reuses the server’s ETag to avoid downloading unchanged data. A newer signed revision waits for transfers, release checks and open dialogs to finish. Expand **Review changes and source** before choosing **Update catalog**. **Later** leaves both the running and saved catalog unchanged. If the server is unavailable, DiscShelf uses your last approved copy. A missing or invalid cache falls back to the embedded JSON.
5. A changed key, an older revision or changed content under an existing revision is rejected. To change signing keys, verify the new fingerprint independently, switch to the built-in catalog and reconnect. To revert a mistake, sign the corrected file with a higher revision.

## Write a definition

Use these fields in schema 2’s `rules` or in schema 1’s `editions` array of 1 to 512 entries. The signed file must fit in 1 MiB. The app accepts the following fields. See [example.json](example.json) for complete entries.

| Field | Meaning |
| --- | --- |
| `id` | Stable lowercase edition ID, up to 64 characters including digits, periods, underscores and hyphens. Reuse the built-in ID to replace that edition’s lookup. Keep IDs stable across releases for saved matches. |
| `title`, `edition` | Required for new entries. Use the exact existing project title to add an edition. Leave both out when replacing an existing rule. |
| `category`, `family`, `summary`, `site` | Required for new projects. Pick an existing Explore category and a family name. Use the same family, category and short description for all editions of that project. The website must use HTTPS. |
| `file` | Exact filename such as `tool-stable.iso`, or a template such as `tool-{version}-amd64.iso`. A literal filename uses checksum comparison and DiscShelf’s dated names. |
| `aliases` | Up to eight prior filename templates used for recognition only. Keep old names here when changing a custom rule. Built-in names remain recognizable automatically. |
| `download` | HTTPS template ending in `/{file}` or `/{file}/download`. A query string is allowed for the ISO download. |
| `checksum` | HTTPS URL of a publisher checksum list or per-file sidecar. Supports GNU and BSD lines for the exact filename. A plain digest requires `{file}` in this URL. |
| `bits` | 256 for SHA-256 by default, or 512 for SHA-512. |
| `listing` | Optional HTTPS page containing the available filenames. By default DiscShelf looks in the checksum list. The highest matching numeric version wins. Point to a stable channel to exclude previews. |
| `current` | Optional exact ISO name matching the template. Use when a listing cannot be parsed. Update this field in the next catalog revision. Use it in place of `listing`. |
| `folders` | Optional HTTPS directory page linking to numeric subfolders such as `8.0/`. The latest folder becomes `{folder}` in the listing, download and checksum URLs. |
| `gitHub` | Alternative to the URL fields. Use `owner/repository` for the latest published stable GitHub release. The matching ISO asset must have a SHA-256 digest. |

A filename starts with at least two literal characters and ends in `.iso`. Allowed literal characters are ASCII letters, digits, periods, hyphens, underscores and plus signs. The `{version}` field matches up to six numeric components separated by periods, underscores or hyphens. An optional later `{build}` field matches one number. Use at most 14 digits per component. The URL tokens `{file}` and `{version}` refer to the chosen filename and its version field. Keep placeholders out of hostnames.

An override replaces the built-in publisher selection, including any branch preference. Point it at the correct release channel. Fixed-name and versioned editions must keep their existing comparison scheme. Custom definitions support ISO files only. Windows media, MemTest86, native archive conversion and VHD layouts retain their specialized handlers. A new authentication flow, custom API or image conversion may require new app code.

## Validate from the source tree

The starter ZIP includes `built-in-editions.tsv` with native ISO IDs and sample filenames, plus indexed editions for reference. To regenerate it from the DiscShelf source tree, or to test an unsigned or signed file, run these commands at the repository root.

```powershell
dotnet run --project tests -- --catalog-ids
dotnet run --project tests -- --catalog catalog/catalog.json
dotnet run --project tests -- --catalog catalog/example.json
dotnet run --project tests -- --catalog-live catalog/example.json
```

The last command contacts publishers for new or changed Explore lookups. It never installs images. The other commands work offline with restored project dependencies.
