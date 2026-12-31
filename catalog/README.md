# DiscShelf distro catalog

DiscShelf 1.12 and later can read schema 1 catalogs. One file can add new ISO projects, add editions to existing projects and replace the release lookup for a built-in ISO. DiscShelf keeps its own scanning, transfer, verification, pin, Trash and update controls.

## Try the example

1. Open **Explore** and select the gear beside the heading. You can also choose **About → Distro catalog**.
2. Choose **Import JSON…** and select [example.json](example.json). Expand **Review editions and sources** and select **Apply catalog**.
3. Find OpenBSD in Explore. Debian now includes Edu netinst and uses the example rule for regular netinst. The original Debian filenames still match.
4. Choose **Use built-in catalog…** to disconnect and remove the custom definitions. This leaves the disk images in place. A manually selected custom edition needs its definition to be recognized again.

A local import is a snapshot. Edit the source and import it again to test changes. The program saves a validated copy under `%LOCALAPPDATA%\DiscShelf\catalog-v1.json`. It never loads definitions from a connected image drive automatically. Only accept catalogs from publishers you trust. A definition can change the servers used to find, download and verify an ISO.

## Publish later on GitHub

Keep a working copy of the three example entries you need and remove the others. Start with `schema` 1 and a positive integer `revision`. Each revision is the complete custom catalog. Increment the revision whenever you edit it. A newly listed ISO matching the existing rules usually needs no catalog edit.

Run the signing helper from this folder with PowerShell 7.5 or newer. The first command creates a passphrase-protected P-256 key in your home folder under `.discshelf/catalog-key.pem`. Back up the key and keep both it and the passphrase private. A signature only ties future updates to the key you initially trust.

```powershell
pwsh ./Publish-Catalog.ps1 -InputFile ./example.json -OutputFile ./catalog.json -CreateKey
```

On subsequent releases, reuse the same key.

```powershell
pwsh ./Publish-Catalog.ps1 -InputFile ./example.json -OutputFile ./catalog.json
```

1. Put only the resulting `catalog.json` at a stable public HTTPS location. No upload takes place in the signing helper. Avoid editing or reformatting the generated file.
2. Paste its GitHub file link or raw HTTPS URL into **Distro catalog**. For example, `https://github.com/OWNER/REPO/blob/main/catalog.json`. Links with credentials, query parameters or redirects are unsupported.
3. Select **Preview** and compare the signing key fingerprint with the one printed by the publisher before choosing **Connect**. The catalog endpoint must work without a GitHub account or token.
4. DiscShelf checks the URL at startup. **Check now** lets you review a refresh manually. Changes wait for transfers, release checks and open dialogs to finish. Updates that remove or rename an edition need manual review. A failed refresh keeps the previous copy.
5. A changed key, an older revision or changed content under an existing revision is rejected. To change signing keys, verify the new fingerprint independently, switch to the built-in catalog and reconnect. To revert a mistake, sign the corrected file with a higher revision.

## Write a definition

The file contains `schema`, `revision` and an `editions` array of 1 to 512 entries. The signed file must fit in 1 MiB. The app accepts the following fields. See [example.json](example.json) for complete entries.

| Field | Meaning |
| --- | --- |
| `id` | Stable lowercase edition ID, up to 64 characters including digits, underscores and hyphens. Reuse the built-in ID to replace that edition’s lookup. Keep IDs stable across releases for saved matches. |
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

The starter ZIP includes `built-in-editions.tsv` with eligible IDs and sample filenames. To regenerate it from the DiscShelf source tree, or to test an unsigned or signed file, run these commands at the repository root.

```powershell
dotnet run --project tests -- --catalog-ids
dotnet run --project tests -- --catalog catalog/example.json
dotnet run --project tests -- --catalog-live catalog/example.json
```

The last command contacts the release sources for metadata. It never installs images. The other two commands work offline with restored project dependencies.
