#Requires -Version 7.5
# Refresh existing reviewed edition keys only. This maintenance tool never
# downloads an image or installs definitions in a user's live library.
param(
    [string] $CatalogFile = (Join-Path $PSScriptRoot '../catalog/catalog.json'),
    [string] $FromFolder,
    [string[]] $Project
)
$ErrorActionPreference = 'Stop'
$target = (Resolve-Path -LiteralPath $CatalogFile).Path
$catalog = Get-Content -Raw -LiteralPath $target | ConvertFrom-Json -AsHashtable -DateKind String
$items = @($catalog.extensions.distrowatch | Where-Object { $_.images -and (!$Project -or $_.id -in $Project) })
if (!$items.Count) { throw 'No matching indexed projects.' }
$updated = 0
foreach ($entry in $items) {
    $slug = $entry.distroScope
    if ($slug -cnotmatch '^[a-z0-9][a-z0-9-]{0,47}$') { throw "Invalid DistroScope slug: $slug" }
    if ($FromFolder) {
        $raw = Get-Content -Raw -LiteralPath (Join-Path $FromFolder "$slug.json")
    } else {
        Start-Sleep -Seconds 2
        $raw = (Invoke-WebRequest -Uri "https://www.distroscope.com/data/v1/distributions/$slug.json" -UserAgent 'DiscShelf (catalog maintenance)' -TimeoutSec 30).Content
        if ($raw -is [byte[]]) { $raw = [Text.Encoding]::UTF8.GetString($raw) }
    }
    $source = $raw | ConvertFrom-Json -AsHashtable -DateKind String
    $latest = $source.releases[0]
    if ($source.slug -cne $slug -or $latest.distribution -cne $slug -or !$latest.version) { throw "Check release identity for $slug" }
    foreach ($iso in $entry.images) {
        $matchesByKey = @($latest.editions | Where-Object {
            ($_.edition.ToLowerInvariant() -replace '[^a-z0-9]+','-').Trim('-') -ceq $iso.key
        })
        if ($matchesByKey.Count -ne 1) { Write-Warning "Review edition $slug/$($iso.key)"; continue }
        $new = $matchesByKey[0]
        if ($new.file -ceq $iso.file -and $new.sha256 -ceq $iso.sha256 -and $new.url -ceq $iso.url -and
            $new.iso_bytes -eq $iso.bytes -and $latest.version -ceq $iso.version) { continue }
        $uri = [uri]$new.url
        if ($uri.Scheme -ne 'https' -or $uri.UserInfo -or !$uri.IsDefaultPort -or $uri.Query -or $uri.Fragment -or
            $uri.Host -ine ([uri]$iso.url).Host -or $new.file -cnotmatch '^[a-zA-Z0-9][a-zA-Z0-9_+(). -]{1,190}\.iso$' -or
            $new.file.Contains('..') -or [uri]::UnescapeDataString($uri.Segments[-1]) -cne $new.file -or
            $new.iso_bytes -lt 1048576 -or $new.iso_bytes -gt 100000000000 -or $new.sha256 -cnotmatch '^[0-9a-f]{64}$' -or
            $new.file -ieq $iso.file -or $latest.version -ieq $iso.version -or $new.file -ieq $iso.previous) {
            Write-Warning "Review changed host, name, size or checksum for $slug/$($iso.key)"
            continue
        }
        # Only advance when the current release really precedes the candidate
        # and its filename and digest are still in the independent index.
        $prior = @($source.releases | Where-Object { $_.version -ceq $iso.version })
        if ($prior.Count -ne 1 -or !$prior[0].release_date -or !$latest.release_date -or
            $latest.release_date -le $prior[0].release_date -or
            !($prior[0].editions | Where-Object { $_.file -ceq $iso.file -and $_.sha256 -ceq $iso.sha256 })) {
            Write-Warning "Check release order for $slug/$($iso.key)"
            continue
        }
        $iso.previous = $iso.file
        $iso.previousVersion = $iso.version
        $iso.file = $new.file
        $iso.version = $latest.version
        $iso.url = $new.url
        $iso.bytes = $new.iso_bytes
        $iso.sha256 = $new.sha256
        $updated++
        Write-Output "$slug/$($iso.key)  $($iso.previousVersion) -> $($iso.version)"
    }
}
if ($updated) {
    $json = ($catalog | ConvertTo-Json -Depth 24).Replace("`r`n","`n") + "`n"
    Set-Content -LiteralPath $target -Value $json -Encoding utf8NoBOM -NoNewline
}
Write-Output "$updated changes across $($items.Count) projects. Review links and checksums, validate the catalog and increase its revision before signing."
