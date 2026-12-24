# Puts ExifTool for Windows in MetaPin/tools/exiftool. Run once before building; the version and its checksum are fixed here.
$ErrorActionPreference = 'Stop'
$version = '13.69.0'
$sha = 'b8317e9229eb48911d2eaf2fe56acac3bdd9c51cd08413c7c3078a5bb01bb663'
$root = Split-Path $PSScriptRoot
$tgz = Join-Path ([IO.Path]::GetTempPath()) "exiftool-$version.tgz"
$tmp = Join-Path ([IO.Path]::GetTempPath()) "exiftool-$version"
Invoke-WebRequest "https://registry.npmjs.org/exiftool-vendored.exe/-/exiftool-vendored.exe-$version.tgz" -OutFile $tgz
if ((Get-FileHash $tgz -Algorithm SHA256).Hash.ToLower() -ne $sha) { throw 'ExifTool download does not match its checksum' }
Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $tmp | Out-Null
tar -xzf $tgz -C $tmp
if ($LASTEXITCODE -ne 0) { throw 'tar failed' }
$target = Join-Path $root 'MetaPin/tools/exiftool'
Remove-Item $target -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force (Split-Path $target) | Out-Null
Copy-Item (Join-Path $tmp 'package/bin') $target -Recurse
& (Join-Path $target 'exiftool.exe') -ver
