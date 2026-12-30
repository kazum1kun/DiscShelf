# DiscShelf release history

This Git history was reconstructed from five saved releases. The project originally lived outside version control. Individual edits between releases and their original timestamps are unavailable.

Each signed tag points to one imported source snapshot. The author date on each import is the timestamp of its saved executable. The committer and tag dates record when the import was made. The signatures cover the imported snapshots.

| Tag | Build date | Changes |
| --- | --- | --- |
| `v1.3.1` | 2026-12-30 | Added the missing logos and a coverage check for the catalog. |
| `v1.3.0` | 2026-12-30 | Added light, dark and automatic appearance with a saved preference. |
| `v1.2.0` | 2026-12-30 | Added pause and resume, an unlimited transfer rate, independent verification settings and list updates after each image. |
| `v1.1.0` | 2026-12-21 | Added PC staging, download reuse and checks for drive disconnection or replacement. |
| `v1.0.0` | 2026-12-21 | Added library scanning, release checks, image updates, local replacement, Trash and restore. |

The first snapshot contains the original application and test files plus the icon license. Later snapshots preserve the files from each release’s source ZIP. Their commit messages include the archive checksums. All five snapshots were built and tested offline during import.

Use `git log --reverse --format=fuller` to inspect the dates and provenance, or `git diff v1.2.0 v1.3.0` to compare two releases.
