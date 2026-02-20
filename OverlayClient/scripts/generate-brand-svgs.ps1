param(
  [string]$AppTsPath = "./src/app.ts",
  [string]$SpritePath = "./assets/icons/colored-car-icons-sprite.png",
  [string]$OutputDir = "./assets/brands"
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

if (-not (Test-Path $AppTsPath)) {
  throw "No se encuentra app.ts en: $AppTsPath"
}

if (-not (Test-Path $SpritePath)) {
  throw "No se encuentra el sprite en: $SpritePath"
}

if (-not (Test-Path $OutputDir)) {
  New-Item -ItemType Directory -Path $OutputDir | Out-Null
}

$text = Get-Content $AppTsPath -Raw
$rx = '\{\s*key:\s*"(?<key>[^"]+)",\s*x:\s*(?<x>\d+),\s*y:\s*(?<y>\d+),\s*width:\s*(?<w>\d+),\s*height:\s*(?<h>\d+),\s*aliases:\s*\[(?<a>[^\]]*)\]\s*\}'
$matches = [regex]::Matches($text, $rx)

if ($matches.Count -eq 0) {
  throw "No se encontraron definiciones BRAND_SPRITES en $AppTsPath"
}

foreach ($m in $matches) {
  $key = $m.Groups['key'].Value
  $x = [int]$m.Groups['x'].Value
  $y = [int]$m.Groups['y'].Value
  $w = [int]$m.Groups['w'].Value
  $h = [int]$m.Groups['h'].Value

  $svg = @"
<svg xmlns="http://www.w3.org/2000/svg" width="$w" height="$h" viewBox="0 0 $w $h" aria-hidden="true" preserveAspectRatio="xMidYMid meet">
  <image href="../icons/colored-car-icons-sprite.png" x="-$x" y="-$y" width="1024" height="1024" preserveAspectRatio="xMinYMin meet"/>
</svg>
"@

  $outPath = Join-Path $OutputDir "$key.svg"
  Set-Content -Path $outPath -Value $svg -NoNewline -Encoding UTF8
}

Write-Output "SVG generados: $($matches.Count) en $OutputDir"
