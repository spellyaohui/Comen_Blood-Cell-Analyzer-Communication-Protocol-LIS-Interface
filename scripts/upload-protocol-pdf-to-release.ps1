param(
  [Parameter(Mandatory = $true)]
  [string]$Tag,
  [string]$PdfPath,
  [string]$AssetName = "Comen_Blood-Cell-Analyzer_Communication-Protocol_20240816.pdf"
)

$ErrorActionPreference = "Stop"

function Test-CommandExists {
  param([Parameter(Mandatory = $true)][string]$Name)
  return [bool](Get-Command $Name -ErrorAction SilentlyContinue)
}

if (-not (Test-CommandExists "gh")) {
  throw "未检测到 gh，请先安装 GitHub CLI 并登录。"
}

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = Split-Path -Parent $scriptDir
Set-Location $repoRoot

if (-not $PdfPath) {
  $candidate = Get-ChildItem -Path $repoRoot -File -Filter "*.pdf" |
    Where-Object { $_.Name -match "通信协议|Communication-Protocol" -or $_.Name -like "Comen*" } |
    Sort-Object LastWriteTime -Descending |
    Select-Object -First 1
  if (-not $candidate) {
    throw "未在仓库根目录找到协议 PDF。请用 -PdfPath 指定本地文件（该文件不得 git add）。"
  }
  $PdfPath = $candidate.FullName
}

$resolvedPdf = Resolve-Path $PdfPath -ErrorAction Stop
if ($resolvedPdf.Path -match "\\\.git\\") {
  throw "禁止从 .git 目录上传 PDF。"
}

& gh release view $Tag --json tagName *> $null
if ($LASTEXITCODE -ne 0) {
  throw "Release 标签不存在：$Tag。请先执行 create-github-release.ps1。"
}

$tempDir = Join-Path ([System.IO.Path]::GetTempPath()) ("comen-pdf-upload-" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $tempDir | Out-Null
try {
  $staging = Join-Path $tempDir $AssetName
  Copy-Item -LiteralPath $resolvedPdf.Path -Destination $staging -Force

  Write-Host "上传协议 PDF 到 Release $Tag（仅 Release 资产，不进 Git 历史）..."
  Write-Host "本地源文件: $($resolvedPdf.Path)"
  Write-Host "Release 资产名: $AssetName"

  & gh release upload $Tag $staging --clobber
  if ($LASTEXITCODE -ne 0) {
    throw "gh release upload 失败。"
  }

  $url = (& gh release view $Tag --json url -q ".url").Trim()
  Write-Host ""
  Write-Host "完成。请在 Release 页下载 PDF：$url"
  Write-Host "版权说明：PDF 版权归科曼（Comen）及/或其授权方所有；附件仅供配合本开源接口项目查阅，请以厂商正式渠道为准。"
}
finally {
  Remove-Item -LiteralPath $tempDir -Recurse -Force -ErrorAction SilentlyContinue
}
