param([string]$GameDirectory='D:\SteamLibrary\steamapps\common\Melvor Idle 2')

$ErrorActionPreference='Stop'
Add-Type -AssemblyName Microsoft.CodeAnalysis.CSharp
$gameData=Join-Path $GameDirectory 'data_GamesByMalcs.Melvor2_windows_x86_64'
$gameLibraries = @(
    (Join-Path $gameData 'GodotSharp.dll'),
    (Join-Path $gameData 'GamesByMalcs.Melvor2.dll'),
    (Join-Path $GameDirectory 'data_MelvorModLoader_windows_x86_64\MelvorModLoader.dll')
)
$references=[Microsoft.CodeAnalysis.MetadataReference[]]@(
    (Get-ChildItem "$PSHOME/ref/*.dll").FullName + $gameLibraries | ForEach-Object {
        [Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($_)
    }
)
$files=(Get-ChildItem (Join-Path $PSScriptRoot 'advisor/source/*.cs')).FullName + (Join-Path $PSScriptRoot 'tests/SupplyTests.cs')
$syntax=[Microsoft.CodeAnalysis.SyntaxTree[]]@($files | ForEach-Object {
    [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText(
        [IO.File]::ReadAllText($_), $null, $_, $null, [Threading.CancellationToken]::None)
})
$options=[Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new(
    [Microsoft.CodeAnalysis.OutputKind]::DynamicallyLinkedLibrary)
$test=[Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create('MelvorPilot.SupplyTests',$syntax,$references,$options)
$buffer=[IO.MemoryStream]::new()
try {
    $result=$test.Emit($buffer)
    if(!$result.Success){throw (($result.Diagnostics | Where-Object Severity -eq Error) -join [Environment]::NewLine)}
    foreach($library in $gameLibraries){[void][Reflection.Assembly]::LoadFrom($library)}
    $assembly=[Reflection.Assembly]::Load($buffer.ToArray())
    $run=$assembly.GetType('SupplyTests').GetMethod('Run',[Reflection.BindingFlags]'Static, NonPublic')
    try { $run.Invoke($null,@()) }
    catch { throw $_.Exception.GetBaseException().Message }
} finally { $buffer.Dispose() }
