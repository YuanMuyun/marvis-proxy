# Build Marvis Proxy: compile GUI and (if Inno Setup is installed) make the installer.
param([string]$Version = "")
$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $MyInvocation.MyCommand.Path
$dist = Join-Path $repo "dist"
New-Item -ItemType Directory -Force -Path $dist | Out-Null

$cs = Join-Path $repo "gui\MarvisProxy.cs"
$exe = Join-Path $dist "MarvisProxy.exe"
$csc = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) { throw "csc.exe not found: $csc" }
& $csc /nologo /target:winexe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Management.dll /r:System.Web.Extensions.dll /win32icon:"$repo\gui\marvis.ico" /out:$exe $cs
if ($LASTEXITCODE -ne 0) { throw "csc failed with exit code $LASTEXITCODE" }
Write-Host "GUI built: $exe"

# Node runtime: use runtime\node.exe if present, else copy from PATH
$node = Join-Path $repo "runtime\node.exe"
if (-not (Test-Path $node)) {
  $found = (Get-Command node -ErrorAction SilentlyContinue).Source
  if (-not $found) { throw "node.exe not found in runtime\ and not on PATH" }
  New-Item -ItemType Directory -Force -Path (Split-Path -Parent $node) | Out-Null
  Copy-Item $found $node
  Write-Host "Copied node from $found"
}

$iscc = @("C:\Program Files (x86)\Inno Setup 6\ISCC.exe", "C:\Program Files\Inno Setup 6\ISCC.exe", (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe")) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) {
  Write-Host "Inno Setup 6 not found - skipping installer (GUI exe is in dist\)."
  exit 0
}
$iss = Join-Path $repo "installer\installer.iss"
$args2 = @("/Qp", "/DMyAppVersion=$Version") | Where-Object { $_ -notlike "*/DMyAppVersion=*" -or $Version }
if ($Version) { & $iscc /Qp "/DMyAppVersion=$Version" $iss } else { & $iscc /Qp $iss }
if ($LASTEXITCODE -ne 0) { throw "ISCC failed with exit code $LASTEXITCODE" }
Get-ChildItem $dist -Filter "MarvisProxy-Setup-*.exe" | ForEach-Object { Write-Host "Installer built: $($_.FullName)" }