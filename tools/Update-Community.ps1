#Requires -Version 7.5
# Update the community section of a working catalog before signing a new revision.
param(
    [string] $CatalogFile = (Join-Path $PSScriptRoot '../catalog/catalog.json'),
    [string] $FromFolder,
    [datetime] $Captured = [datetime]::UtcNow
)
$ErrorActionPreference = 'Stop'
$target = (Resolve-Path -LiteralPath $CatalogFile).Path
$catalog = Get-Content -Raw -LiteralPath $target | ConvertFrom-Json -AsHashtable -DateKind String
if ($catalog.schema -ne 2 -or !$catalog.community.projects.Count) {
    throw 'Select an unsigned full catalog with community data.'
}
if ($FromFolder) {
    $popularity = Get-Content -LiteralPath (Join-Path $FromFolder 'popularity.html') -Raw
    $reviews = Get-Content -LiteralPath (Join-Path $FromFolder 'ratings.html') -Raw
} else {
    $options = @{ UserAgent = 'DiscShelf/1.13 (catalog maintenance)'; TimeoutSec = 35 }
    $popularity = (Invoke-WebRequest @options -Uri 'https://distrowatch.com/dwres.php?resource=popularity').Content
    Start-Sleep -Seconds 16
    $reviews = (Invoke-WebRequest @options -Uri 'https://distrowatch.com/dwres.php?resource=ranking&sort=votes').Content
}

# Extract the three-month table only. Ratings are joined by project ID, not
# row position or display name. The most frequent rating is a separate column.
$period = [regex]::Match($popularity, '(?s)>Last 3 months</th>(.*?)</table>')
$hitRow = '<th class="phr1">(\d+)</th>\s*<td class="phr2"><a[^>]*href="([^"]+)">([^<]+)</a></td>\s*<td class="phr3"[^>]*>(\d+)'
$ratingRow = '<a href="([a-z0-9-]+)">[^<]+</a></td>\s*<td[^>]*><a href="dwres.php\?resource=ratings&distro=\1">([0-9.]+)</a></td>\s*<td[^>]*>[^<]*</td>\s*<td[^>]*>(\d+)</td>'
$hits = @{}
$votes = @{}
foreach ($row in [regex]::Matches($period.Groups[1].Value, $hitRow)) {
    $hits.Add($row.Groups[2].Value, @{Rank = [int]$row.Groups[1].Value; Daily = $row.Groups[4].Value
        Title = [Net.WebUtility]::HtmlDecode($row.Groups[3].Value)})
}
foreach ($row in [regex]::Matches($reviews, $ratingRow)) {
    $votes.Add($row.Groups[1].Value, @{Average = $row.Groups[2].Value; Total = $row.Groups[3].Value})
}
if ($hits.Count -lt 100 -or $votes.Count -lt 100 -or
    $hits.Count -ne [regex]::Matches($period.Value, 'class="phr1"').Count -or
    $votes.Count -ne [regex]::Matches($reviews, 'resource=ratings&distro=').Count) {
    throw 'Incomplete DistroWatch tables. Check the source format before updating.'
}

$culture = [cultureinfo]::InvariantCulture
$date = $Captured.ToString('yyyy-MM-dd', $culture)
$catalog.community.date = $date
$directory = @($catalog.extensions.distrowatch | Where-Object { $_ })
if ($directory.Count) {
    if ($hits.Count -lt 500 -or (Compare-Object (1..500) @($hits.Values.Rank | Where-Object { $_ -le 500 }))) {
        throw 'The three-month table must contain every rank from 1 through 500.'
    }
    $known = @($catalog.community.projects.id) + @($directory.id)
    foreach ($id in $hits.Keys | Where-Object { $_ -notin $known -and $hits[$_].Rank -le 500 } | Sort-Object { $hits[$_].Rank }) {
        if ($id -notmatch '^[a-z0-9][a-z0-9-]{0,47}$') { throw "Check project ID: $id" }
        # Keep new arrivals available for manual import. Only reviewed releases may add ISO downloads.
        $directory += [ordered]@{id=$id; title=$hits[$id].Title; category='Other'; family='Other systems'
            summary='Release information and downloads on DistroWatch.'; site="https://distrowatch.com/$id"}
        Write-Output "New local profile: $id. Review category, family and website."
    }
    $catalog.extensions.distrowatch = $directory
}
$records = @($catalog.community.projects) + $directory
foreach ($project in $records) {
    $id = $project.id
    $h = $hits[$id]
    $v = $votes[$id]
    if ((!$project.titles.Count -and !$project.title) -or (!$h -and !$v)) { throw "Review mapping for $id" }
    if (!$h -or !$v) { Write-Output "Partial coverage for $id" }
    $project.rank = if ($h) { [int]$h.Rank }
    $project.hitsPerDay = if ($h) { [int]$h.Daily }
    $project.rating = if ($v) { [decimal]::Parse($v.Average, $culture) }
    $project.ratings = if ($v) { [int]$v.Total }
}
$json = ($catalog | ConvertTo-Json -Depth 24).Replace("`r`n","`n") + "`n"
Set-Content -LiteralPath $target -Value $json -Encoding utf8NoBOM -NoNewline
Write-Output "Updated $($records.Count) project records for $date. Review the file and increase revision before signing."
