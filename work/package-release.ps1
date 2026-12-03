param([string]$GameDirectory = 'D:\SteamLibrary\steamapps\common\Melvor Idle 2')

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$output = Join-Path $root 'outputs'
$source = Join-Path $root 'MelvorPilot'

& "$PSScriptRoot/compile.ps1" -GameDirectory $GameDirectory
& "$PSScriptRoot/desktop/build.ps1" -Test -GameDirectory $GameDirectory

New-Item -ItemType Directory -Force -Path $output,$source,"$source/docs","$source/work","$source/work/advisor/source","$source/work/desktop","$source/work/tests" | Out-Null
Copy-Item -LiteralPath "$root/README.md","$root/.gitignore" -Destination $source -Force
Copy-Item -LiteralPath "$root/docs/USER_GUIDE.md" -Destination "$source/docs" -Force
Copy-Item -LiteralPath "$PSScriptRoot/compile.ps1","$PSScriptRoot/package-release.ps1","$PSScriptRoot/test.ps1","$PSScriptRoot/test-game-planning.ps1" -Destination "$source/work" -Force
Copy-Item -LiteralPath "$PSScriptRoot/tests/UnitTests.cs","$PSScriptRoot/tests/RunnerTests.cs","$PSScriptRoot/tests/SupplyTests.cs" -Destination "$source/work/tests" -Force
Copy-Item -Path "$PSScriptRoot/advisor/source/*.cs" -Destination "$source/work/advisor/source" -Force
$project = Import-PowerShellDataFile -LiteralPath "$PSScriptRoot/desktop/project-files.psd1"
$desktop = $project.Sources + $project.Tests + $project.Assets + @('build.ps1','project-files.psd1')
foreach ($name in $desktop) {
    Copy-Item -LiteralPath "$PSScriptRoot/desktop/$name" -Destination "$source/work/desktop" -Force
}

$fileVersion = [version][Diagnostics.FileVersionInfo]::GetVersionInfo("$PSScriptRoot/desktop/Melvor Pilot.exe").FileVersion
$package = "MelvorPilot-$($fileVersion.ToString(3))"
if ($fileVersion.Revision -gt 0) { $package += "-Updater.$($fileVersion.Revision)" }
$releaseZip = Join-Path $output "$package.zip"
$sourceZip = Join-Path $output "$package-Source.zip"
Compress-Archive -LiteralPath "$PSScriptRoot/desktop/Melvor Pilot.exe","$root/README.md","$source/docs","$PSScriptRoot/desktop/CHANGELOG.txt" -DestinationPath $releaseZip -Force

# Select the source paths explicitly so repository metadata and local state never enter the archive.
$archiveInputs = @('README.md','.gitignore','docs/USER_GUIDE.md','work/compile.ps1','work/package-release.ps1',
    'work/test.ps1','work/test-game-planning.ps1','work/tests/UnitTests.cs','work/tests/RunnerTests.cs','work/tests/SupplyTests.cs') +
    @($desktop | ForEach-Object { "work/desktop/$_" }) +
    @(Get-ChildItem "$PSScriptRoot/advisor/source/*.cs" | ForEach-Object { "work/advisor/source/$($_.Name)" })
$zip = [System.IO.Compression.ZipArchive]::new([IO.File]::Create($sourceZip),[System.IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($path in $archiveInputs) {
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,(Join-Path $source $path),$path) | Out-Null
    }
} finally { $zip.Dispose() }
Get-FileHash -Algorithm SHA256 -LiteralPath $releaseZip,$sourceZip | Select-Object Hash,Path
