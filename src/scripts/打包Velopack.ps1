param(
    [string]$OutDir = "",
    [string]$Version = ""
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)   # src\scripts -> src -> 工位根
$proj = Join-Path $root 'src\Laplacehub.csproj'
if ([string]::IsNullOrWhiteSpace($Version)) {
    $m = [regex]::Match((Get-Content -LiteralPath $proj -Raw -Encoding UTF8), '<Version>([^<]+)</Version>')
    if (-not $m.Success) { throw '读不到 <Version>' }
    $Version = $m.Groups[1].Value.Trim()
}
if ([string]::IsNullOrWhiteSpace($OutDir)) { $OutDir = Join-Path $root "临时车间\release\$Version\velopack" }

$appDir = Join-Path $root '临时车间\velopack\app'
if (Test-Path -LiteralPath $appDir) { Remove-Item -LiteralPath $appDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $appDir | Out-Null
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

Write-Host "publish $Version -> $appDir"
dotnet publish $proj -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=false -p:Version=$Version -p:FileVersion="$Version.0" -p:AssemblyVersion="$Version.0" `
    -o $appDir
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish 失败' }

$icon = Join-Path $root 'src\Resources\laplacehub.ico'
Write-Host "vpk pack -> $OutDir"
vpk pack -u Laplacehub -v $Version -p $appDir -e Laplacehub.exe -o $OutDir `
    --packTitle 'Laplacehub' --packAuthors 'Laplacehub' --icon $icon
if ($LASTEXITCODE -ne 0) { throw 'vpk pack 失败' }

Get-ChildItem -LiteralPath $OutDir | Select-Object Name, @{n = 'MB'; e = { [math]::Round($_.Length / 1MB, 2) } } | Format-Table -AutoSize
