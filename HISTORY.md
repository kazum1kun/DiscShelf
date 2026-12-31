# DiscShelf release history

DiscShelf 1.4 is the first release developed in Git. The earlier history was reconstructed from five saved releases. Individual edits between those releases and their original timestamps are unavailable.

The signed tags from `v1.0.0` through `v1.3.1` each point to an imported source snapshot. The author date on each import is the timestamp of its saved executable. The committer and tag dates record when the import was made. The signatures cover the imported snapshots.

| Tag | Build date | Changes |
| --- | --- | --- |
| `v1.14.0` | 2026-12-31 | Browse the DistroWatch top 500 in Explore. Add 405 projects with 417 indexed ISO downloads across 286 projects and local import for 119 more. Simplify image dialogs, save transfer defaults and fix the Drive speed label in dark mode. |
| `v1.13.0` | 2026-12-31 | Ship the full catalog in JSON, including all 285 image definitions, project ratings and offline Windows references. Prompt before applying signed metadata updates and keep the approved copy offline. |
| `v1.12.0` | 2026-12-31 | Import ISO definitions or follow a signed catalog. Add projects and editions, replace publisher lookups, and retain the last accepted revision offline. |
| `v1.11.0` | 2026-12-31 | Added DistroWatch popularity bars, project ranks, average reader scores and rating counts to Explore. The Popular collection uses the same offline snapshot. |
| `v1.10.0` | 2026-12-31 | Automatically date new Bazzite, Aurora, Bluefin, RakuOS and Peppermint OS copies. Preview the saved filename and keep multiple builds detectable in one folder. |
| `v1.9.0` | 2026-12-31 | Edit existing ISO and fixed VHD matches in place. Label or pin individual copies, add a newer release alongside an older one and avoid duplicate updates to the same filename. |
| `v1.8.0` | 2026-12-30 | Preview ISO matches before copying. Choose a distro and edition from Explore, keep the original filename and review updates individually when the installed version is unknown. |
| `v1.7.0` | 2026-12-30 | Added time estimates for transfer steps, an About page and a clearer Add local image action. Moved MemTest86 Free to Explore with independent ISO and fixed VHD downloads, installs and updates. |
| `v1.6.2` | 2026-12-30 | Simplified prompts throughout DiscShelf. Transfer reports show outcomes and warnings first, with expandable file lists, checksums and copyable error details. |
| `v1.6.1` | 2026-12-30 | Added one-time Windows link capture from the browser, direct link entry and per-ISO source selection in batch updates. Windows size and SHA-256 checks remain mandatory. |
| `v1.6.0` | 2026-12-30 | Merged Explore with 108 projects, direct downloads and fixed VHD conversion. Added background library checks at startup, Bazzite build detection and Unraid installer updates. Drive transfers default to Unlimited. |
| `v1.5.3` | 2026-12-30 | Enabled up to four connections for large ISO downloads, with automatic fallback to a single connection and verification of the assembled file. |
| `v1.5.2` | 2026-12-30 | Included direct Windows downloads in batch updates with per-folder duplicate handling, mandatory Windows checksum checks and separate results for other downloads. Tested simulated January 2027 releases. |
| `v1.5.1` | 2026-12-30 | Added direct Internet Archive downloads for matching Windows 11 and Server builds, selected Windows 10 media and 19 older ISOs. Kept the browser and local file options. |
| `v1.5.0` | 2026-12-30 | Added Windows monthly refresh checks, 35 archived XP through 8.1 media records, verified direct and browser downloads, and duplicate handling. |
| `v1.4.0` | 2026-12-30 | Added MemTest86 Free installs, fixed VHD conversion and layout checks for iODD, a UEFI ISO fallback, and independent build checks and updates for both formats. |
| `v1.3.1` | 2026-12-30 | Added the missing logos and a coverage check for the catalog. |
| `v1.3.0` | 2026-12-30 | Added light, dark and automatic appearance with a saved preference. |
| `v1.2.0` | 2026-12-30 | Added pause and resume, an unlimited transfer rate, independent verification settings and list updates after each image. |
| `v1.1.0` | 2026-12-21 | Added PC staging, download reuse and checks for drive disconnection or replacement. |
| `v1.0.0` | 2026-12-21 | Added library scanning, release checks, image updates, local replacement, Trash and restore. |

The first snapshot contains the original application and test files plus the icon license. Later snapshots preserve the files from each release’s source ZIP. Their commit messages include the archive checksums. All five snapshots were built and tested offline during import.

The Explore branch preserves five separately distributed preview snapshots based on 1.5.3. The author dates reflect the saved source ZIPs. Each import records the corresponding SHA-256. The signed 1.6.0 merge includes the final changes and tests.

Use `git log --reverse --format=fuller` to inspect the dates and provenance, or `git diff v1.2.0 v1.3.0` to compare two releases.
