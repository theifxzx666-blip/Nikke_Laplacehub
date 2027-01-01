param([string]$Root = $PSScriptRoot)
$ErrorActionPreference = 'Stop'
$base = [IO.Path]::GetFullPath($Root).TrimEnd([IO.Path]::DirectorySeparatorChar)
$manifest = Join-Path $base 'package-files.json'
if (-not (Test-Path -LiteralPath $manifest)) { throw 'Missing package-files.json' }
$data = Get-Content -LiteralPath $manifest -Raw -Encoding UTF8 | ConvertFrom-Json
$done = 0L
$failed = @()
foreach ($record in $data.files) {
    $path = [IO.Path]::GetFullPath((Join-Path $base $record.path))
    if (-not $path.StartsWith($base + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'File manifest contains a path outside this package'
    }
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { $failed += $record.path; continue }
    $item = Get-Item -LiteralPath $path
    if ($item.Length -ne $record.size -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $record.sha256) {
        $failed += $record.path
    }
    $done += $record.size
    Write-Progress -Activity 'Verifying package SHA-256' -Status $record.path -PercentComplete ([Math]::Min(100, [int]($done * 100.0 / [Math]::Max(1, $data.totalSize))))
}
Write-Progress -Activity 'Verifying package SHA-256' -Completed
if ($failed.Count) {
    $failed | ForEach-Object { Write-Host ('CHANGED OR MISSING ' + $_) -ForegroundColor Red }
    throw ('Failed files ' + $failed.Count + '. Configuration and saves can change after first launch.')
}
Write-Host ('PASS ' + $data.totalFiles + ' files, SHA-256 verified.') -ForegroundColor Green
