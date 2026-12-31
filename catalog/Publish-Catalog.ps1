#Requires -Version 7.5
# Creates a single signed public file. No uploads or Git commands.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $InputFile,
    [Parameter(Mandatory)][string] $OutputFile,
    [string] $KeyFile = (Join-Path $HOME '.discshelf/catalog-key.pem'),
    [switch] $CreateKey,
    [securestring] $Passphrase
)
$ErrorActionPreference = 'Stop'
$inputPath = (Resolve-Path -LiteralPath $InputFile).Path
$outputPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputFile)
$keyPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($KeyFile)
if ($outputPath -eq $inputPath -or $outputPath -eq $keyPath -or $inputPath -eq $keyPath) {
    throw 'Use separate paths for the definitions, output and private key.'
}
if ([IO.Path]::GetExtension($outputPath) -ne '.json' -or [IO.Path]::GetExtension($keyPath) -ne '.pem') {
    throw 'Use a JSON output file and a PEM private key file.'
}
$body = [IO.File]::ReadAllText($inputPath).Trim().Replace("`r`n","`n")
$catalog = ConvertFrom-Json -InputObject $body -AsHashtable
if ($catalog.schema -notin 1,2 -or $catalog.revision -lt 1 -or !$catalog.editions.Count -or
    ($catalog.schema -eq 2 -and (!$catalog.projects.Count -or !$catalog.sources.Count -or !$catalog.Contains('rules') -or
        !$catalog.community.projects.Count -or !$catalog.windowsArchive.Count))) {
    throw 'Expected a schema 1 or 2 catalog with a positive revision and complete definitions.'
}
if ($CreateKey -and (Test-Path -LiteralPath $keyPath)) { throw 'A signing key already exists. Omit -CreateKey to reuse it.' }
if (!$CreateKey -and !(Test-Path -LiteralPath $keyPath)) { throw 'No key found. Use -CreateKey only for the first publication.' }
if (!$Passphrase) { $Passphrase = Read-Host 'Private key passphrase' -AsSecureString }
if ($Passphrase.Length -eq 0) { throw 'A passphrase is required.' }
$key = [Security.Cryptography.ECDsa]::Create([Security.Cryptography.ECCurve+NamedCurves]::nistP256)
$hash = [Security.Cryptography.HashAlgorithmName]::SHA256
try {
    $password = [Net.NetworkCredential]::new('', $Passphrase).Password
    if ($CreateKey) {
        $protection = [Security.Cryptography.PbeParameters]::new([Security.Cryptography.PbeEncryptionAlgorithm]::Aes256Cbc, $hash, 600000)
        $pem = $key.ExportEncryptedPkcs8PrivateKeyPem($password,$protection)
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($keyPath))
        $file = [IO.File]::Open($keyPath, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
        try { $file.Write([Text.Encoding]::ASCII.GetBytes($pem)) } finally { $file.Dispose() }
    }
    $key.ImportFromEncryptedPem([IO.File]::ReadAllText($keyPath), $password)
    if ($key.ExportParameters($false).Curve.Oid.Value -ne [Security.Cryptography.ECCurve+NamedCurves]::nistP256.Oid.Value) {
        throw 'Expected a P-256 key.'
    }
    $public = $key.ExportSubjectPublicKeyInfo()
    $signature = $key.SignData([Text.Encoding]::UTF8.GetBytes($body), $hash,
        [Security.Cryptography.DSASignatureFormat]::IeeeP1363FixedFieldConcatenation)
    $envelope = '{"publicKey":"' + [Convert]::ToBase64String($public) + '","signature":"' +
        [Convert]::ToBase64String($signature) + '","catalog":' + $body + '}'
    if ([Text.Encoding]::UTF8.GetByteCount($envelope) -gt 1048576) { throw 'Signed catalog exceeds 1 MiB.' }
    [IO.File]::WriteAllText($outputPath, $envelope)
    Write-Output "Signed revision $($catalog.revision) in $outputPath"
    Write-Output "Signing key SHA-256  $([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($public)))"
} finally {
    $password = $null
    $key.Dispose()
}
