param([string]$GameDirectory = 'D:\SteamLibrary\steamapps\common\Melvor Idle 2')

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$output = Join-Path $root 'outputs'
$source = Join-Path $root 'MelvorPilot'

& "$PSScriptRoot/compile.ps1" -GameDirectory $GameDirectory
& "$PSScriptRoot/desktop/build.ps1" -Test

New-Item -ItemType Directory -Force -Path $output,$source,"$source/work","$source/work/advisor/source","$source/work/desktop" | Out-Null
Copy-Item -LiteralPath "$root/README.md","$root/.gitignore" -Destination $source -Force
Copy-Item -LiteralPath "$PSScriptRoot/compile.ps1","$PSScriptRoot/package-release.ps1" -Destination "$source/work" -Force
Copy-Item -Path "$PSScriptRoot/advisor/source/*.cs" -Destination "$source/work/advisor/source" -Force
$desktop = @('Advisor.cs','Save.cs','SkillMilestones.cs','WorkspaceView.cs','DashboardTest.cs','build.ps1',
    'catalog.tsv','goal-catalog.tsv','milestones.tsv','CHANGELOG.txt','MelvorPilot.ico')
foreach ($name in $desktop) {
    Copy-Item -LiteralPath "$PSScriptRoot/desktop/$name" -Destination "$source/work/desktop" -Force
}

$releaseZip = Join-Path $output 'MelvorPilot-1.0.0.zip'
$sourceZip = Join-Path $output 'MelvorPilot-1.0.0-Source.zip'
Compress-Archive -LiteralPath "$PSScriptRoot/desktop/Melvor Pilot.exe","$root/README.md","$PSScriptRoot/desktop/CHANGELOG.txt" -DestinationPath $releaseZip -Force

# Select the source paths explicitly so repository metadata and local state never enter the archive.
$archiveInputs = @('README.md','.gitignore','work/compile.ps1','work/package-release.ps1') +
    @($desktop | ForEach-Object { "work/desktop/$_" }) +
    @(Get-ChildItem "$PSScriptRoot/advisor/source/*.cs" | ForEach-Object { "work/advisor/source/$($_.Name)" })
$zip = [System.IO.Compression.ZipArchive]::new([IO.File]::Create($sourceZip),[System.IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($path in $archiveInputs) {
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,(Join-Path $source $path),$path) | Out-Null
    }
} finally { $zip.Dispose() }
Get-FileHash -Algorithm SHA256 -LiteralPath $releaseZip,$sourceZip | Select-Object Hash,Path
