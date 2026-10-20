# Builds the release DLL, runs the tests, and writes the DLL and its SHA-256 checksum to artifacts/.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

dotnet build Emby.Plugin.Plekt.sln --configuration Release
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
dotnet test Emby.Plugin.Plekt.sln --configuration Release --no-build
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

[xml]$project = Get-Content Emby.Plugin.Plekt.csproj
$version = $project.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$output = Join-Path artifacts $version
New-Item -ItemType Directory -Force $output | Out-Null

$dll = Join-Path $output 'Emby.Plugin.Plekt.dll'
Copy-Item bin/Release/netstandard2.0/Emby.Plugin.Plekt.dll $dll -Force
$hash = (Get-FileHash $dll -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content -Path "$dll.sha256" -Value "$hash  Emby.Plugin.Plekt.dll" -Encoding ascii -NoNewline

Write-Host "Built $dll"
Write-Host "SHA-256 $hash"
