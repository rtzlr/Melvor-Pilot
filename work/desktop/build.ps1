param([switch]$Test)
$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
  $compiler=Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
  $mod = Resolve-Path '..\advisor\mods\SkillAdvisor\SkillAdvisor.dll'
  Add-Type -AssemblyName System.Reflection.Metadata
  $metadata = [System.Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead($mod.Path))
  $pairFile = [IO.Path]::GetTempFileName()
  try {
    $reader = [Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($metadata)
    [IO.File]::WriteAllText($pairFile,$reader.GetGuid($reader.GetModuleDefinition().Mvid).ToString('N'))
    $sources = @('Save.cs','Advisor.cs','SkillMilestones.cs','WorkspaceView.cs','PilotUpdates.cs','UpdateView.cs',
        '..\advisor\source\AutomationOptions.cs','..\advisor\source\PilotSession.cs','..\advisor\source\GoalWorkspace.cs')
    $resources = @('/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.Net.Http.dll',
        '/r:System.Web.Extensions.dll','/r:System.IO.Compression.dll','/r:System.IO.Compression.FileSystem.dll','/resource:catalog.tsv,catalog.tsv',
        '/resource:goal-catalog.tsv,goal-catalog.tsv','/resource:milestones.tsv,milestones.tsv',
        '/resource:CHANGELOG.txt,CHANGELOG.txt',"/resource:$($mod.Path),SkillAdvisor.dll","/resource:$pairFile,PilotPairId")
    & $compiler /nologo /optimize+ /platform:x64 /target:winexe /win32icon:MelvorPilot.ico '/out:Melvor Pilot.exe' @resources @sources
    if($LASTEXITCODE -ne 0){throw 'Desktop build failed'}
    if($Test) {
      $testDir = Join-Path (Join-Path $env:LOCALAPPDATA 'Temp') ("PilotTest-"+[Guid]::NewGuid().ToString('N').Substring(0,12))
      New-Item -ItemType Directory -Path $testDir | Out-Null
      $testExe = Join-Path $testDir 'DashboardTest.exe'
      & $compiler /nologo /platform:x64 /target:exe /main:DashboardTest "/out:$testExe" @resources @sources DashboardTest.cs UpdateTest.cs
      if($LASTEXITCODE -ne 0){throw 'Dashboard test build failed'}
      & $testExe
      if($LASTEXITCODE -ne 0){throw 'Dashboard smoke test failed'}
      & $testExe (Join-Path $PSScriptRoot 'Melvor Pilot.exe') '--updater-test'
      if($LASTEXITCODE -ne 0){throw 'Updater regression test failed'}
    }
  } finally {
    $metadata.Dispose()
    Remove-Item -LiteralPath $pairFile
  }
}finally{Pop-Location}
