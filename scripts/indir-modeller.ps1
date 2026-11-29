# models/models.json icindeki modelleri indirir ve SHA-256 ile dogrular.
# -YalnizIndirilebilir: indirme adresi olmayan (derlemede uretilen) modelleri atlar.
param([switch]$YalnizIndirilebilir)
$ErrorActionPreference = 'Stop'
$dir = Join-Path $PSScriptRoot '..\models'
$items = Get-Content (Join-Path $dir 'models.json') -Raw -Encoding utf8 | ConvertFrom-Json
foreach ($m in $items) {
    if ($YalnizIndirilebilir -and -not $m.url) { continue }
    $path = Join-Path $dir $m.file
    if (-not (Test-Path $path)) {
        if (-not $m.url) {
            throw "Eksik: models\$($m.file). Uretmek icin: python scripts\yuz-noktasi-donustur.py models\$($m.file) (Python 3.12; paketler scripts\yuz-noktasi-gereksinimler.txt)"
        }
        Write-Host "Indiriliyor: $($m.file)"
        Invoke-WebRequest -Uri $m.url -OutFile "$path.tmp" -MaximumRetryCount 3 -RetryIntervalSec 5
        Move-Item "$path.tmp" $path -Force
    }
    $hash = (Get-FileHash $path -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($hash -ne $m.sha256) {
        Remove-Item $path -Force
        throw "SHA-256 uyusmuyor: $($m.file) beklenen=$($m.sha256) gelen=$hash"
    }
    Write-Host "Dogrulandi: $($m.file)"
}
