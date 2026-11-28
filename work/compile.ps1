param([string]$GameDirectory = 'D:\SteamLibrary\steamapps\common\Melvor Idle 2')

$ErrorActionPreference="Stop"
$g=Join-Path $GameDirectory 'data_GamesByMalcs.Melvor2_windows_x86_64'
Add-Type -AssemblyName Microsoft.CodeAnalysis.CSharp
$refs = @((Get-ChildItem "$PSHOME\ref\*.dll").FullName) + @("$g\GamesByMalcs.Melvor2.dll","$g\GodotSharp.dll")
function Build($name,$source,$output,$references) {
  $metadata = [Microsoft.CodeAnalysis.MetadataReference[]]@($references | ForEach-Object { [Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($_) })
  $syntax = [Microsoft.CodeAnalysis.SyntaxTree[]]@($source | ForEach-Object { [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([IO.File]::ReadAllText((Resolve-Path $_))) })
  $opt = [Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new([Microsoft.CodeAnalysis.OutputKind]::DynamicallyLinkedLibrary)
  $assembly = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create($name,$syntax,$metadata,$opt)
  $stream=[IO.File]::Create($output)
  try {$result=$assembly.Emit($stream)} finally {$stream.Dispose()}
  if (!$result.Success) {throw ($result.Diagnostics -join [Environment]::NewLine)}
}
$loader = Join-Path $GameDirectory 'data_MelvorModLoader_windows_x86_64\MelvorModLoader.dll'
$modPath = Join-Path $PSScriptRoot 'advisor\mods\SkillAdvisor'
New-Item -ItemType Directory -Path $modPath -Force | Out-Null
Build SkillAdvisor ((Get-ChildItem (Join-Path $PSScriptRoot 'advisor\source\*.cs')).FullName) (Join-Path $modPath 'SkillAdvisor.dll') ($refs + $loader)
