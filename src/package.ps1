#requires -Version 7.0
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Push-Location -LiteralPath $root
try {
    & "$PSScriptRoot/build.ps1"
    $version = (Get-Item -LiteralPath '时点.exe').VersionInfo.ProductVersion
    if ($version -notmatch '^\d+\.\d+\.\d+[-.a-z0-9]*$') { throw 'Invalid version' }
    if ($env:GITHUB_REF_TYPE -eq 'tag' -and $env:GITHUB_REF_NAME -ne "v$version") { throw 'Tag/version mismatch' }
    New-Item -ItemType Directory -Path dist -Force | Out-Null
    $manual = (Get-Content -Raw -LiteralPath '使用说明.md').Split('## 从源码编译和运行')[0]
    Set-Content -LiteralPath 'dist/使用说明.txt' -Value ($manual.Replace('`','').Replace('#','')) -Encoding utf8BOM
    $zip = "ShiDian-v$version-Windows.zip"
    Compress-Archive -LiteralPath '时点.exe','dist/使用说明.txt','LICENSE','PRIVACY.md' -DestinationPath "dist/$zip" -Force
    $hash = (Get-FileHash -LiteralPath "dist/$zip" -Algorithm SHA256).Hash.ToLowerInvariant()
    Set-Content -LiteralPath "dist/$zip.sha256" -Value "$hash  $zip" -Encoding ascii
} finally { Pop-Location }
