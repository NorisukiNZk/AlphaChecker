$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$pubDir = Join-Path $root 'bin\publish'

dotnet publish (Join-Path $root 'AlphaCheck.csproj') `
  -c Release `
  -r win-x64 `
  --self-contained false `
  -p:PublishSingleFile=true `
  -o $pubDir

if ($LASTEXITCODE -ne 0) {
  throw "Build AlphaCheck.exe gagal dengan kode $LASTEXITCODE"
}

Copy-Item -Force (Join-Path $pubDir 'AlphaCheck.exe') (Join-Path $root 'AlphaCheck.exe')
$info = Get-Item (Join-Path $root 'AlphaCheck.exe')
Write-Host "Berhasil membangun native standalone $($info.FullName) ($([Math]::Round($info.Length / 1KB, 1)) KB)"
