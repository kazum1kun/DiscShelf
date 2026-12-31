#Requires -Version 7.0
# Release maintenance only. The desktop app reads the embedded snapshot offline.
param(
    [string] $FromFolder,
    [datetime] $Captured = [datetime]::UtcNow
)
$ErrorActionPreference = 'Stop'
$target = Join-Path $PSScriptRoot '../src/Community.tsv'
if ($FromFolder) {
    $popularity = Get-Content -LiteralPath (Join-Path $FromFolder 'popularity.html') -Raw
    $reviews = Get-Content -LiteralPath (Join-Path $FromFolder 'ratings.html') -Raw
} else {
    $options = @{ UserAgent = 'DiscShelf/1.11 (catalog maintenance)'; TimeoutSec = 35 }
    $popularity = (Invoke-WebRequest @options -Uri 'https://distrowatch.com/dwres.php?resource=popularity').Content
    Start-Sleep -Seconds 16
    $reviews = (Invoke-WebRequest @options -Uri 'https://distrowatch.com/dwres.php?resource=ranking&sort=votes').Content
}

# Extract the three-month table only. Ratings are joined by project ID, not
# row position or display name. The most frequent rating is a separate column.
$period = [regex]::Match($popularity, '(?s)>Last 3 months</th>(.*?)</table>')
$hitRow = '<th class="phr1">(\d+)</th>\s*<td class="phr2"><a[^>]*href="([^"]+)">[^<]+</a></td>\s*<td class="phr3"[^>]*>(\d+)'
$ratingRow = '<a href="([a-z0-9-]+)">[^<]+</a></td>\s*<td[^>]*><a href="dwres.php\?resource=ratings&distro=\1">([0-9.]+)</a></td>\s*<td[^>]*>[^<]*</td>\s*<td[^>]*>(\d+)</td>'
$hits = @{}
$votes = @{}
foreach ($row in [regex]::Matches($period.Groups[1].Value, $hitRow)) {
    $hits.Add($row.Groups[2].Value, @{Rank = $row.Groups[1].Value; Daily = $row.Groups[3].Value})
}
foreach ($row in [regex]::Matches($reviews, $ratingRow)) {
    $votes.Add($row.Groups[1].Value, @{Average = $row.Groups[2].Value; Total = $row.Groups[3].Value})
}
if ($hits.Count -lt 100 -or $votes.Count -lt 100 -or
    $hits.Count -ne [regex]::Matches($period.Value, 'class="phr1"').Count -or
    $votes.Count -ne [regex]::Matches($reviews, 'resource=ratings&distro=').Count) {
    throw 'Incomplete DistroWatch tables. Check the source format before updating.'
}

$tab = [char]9
$old = Get-Content -LiteralPath $target
$date = $Captured.ToString('yyyy-MM-dd', [cultureinfo]::InvariantCulture)
$outputLines = @("# DistroWatch$tab$date", $old[1])
foreach ($line in $old | Select-Object -Skip 2) {
    $fields = $line.Split($tab)
    $id = $fields[0]
    $h = $hits[$id]
    $v = $votes[$id]
    if ($fields.Count -ne 6 -or !$fields[5] -or (!$h -and !$v)) { throw "Review mapping for $id" }
    if (!$h -or !$v) { Write-Output "Partial coverage for $id" }
    $outputLines += ($id, $h.Rank, $h.Daily, $v.Average, $v.Total, $fields[5]) -join $tab
}
Set-Content -LiteralPath $target -Value (($outputLines -join "`n") + "`n") -Encoding utf8NoBOM -NoNewline
Write-Output "Updated $($outputLines.Length - 2) project records for $date."
