$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName Microsoft.CodeAnalysis.CSharp

# Compile the production policy and persistence code directly, with no game assemblies.
$sources = @(
    'advisor/source/AutomationOptions.cs', 'advisor/source/FundingBatch.cs',
    'advisor/source/GoalQueuePolicy.cs', 'advisor/source/GoalWorkspace.cs',
    'advisor/source/PilotSnapshot.cs', 'advisor/source/PlannedTransaction.cs',
    'advisor/source/RoutePlanner.cs', 'advisor/source/RuntimeState.cs', 'tests/UnitTests.cs',
    'advisor/source/GoalRunner.cs','advisor/source/QueueActionCounter.cs','tests/RunnerTests.cs'
)
$syntax = [Microsoft.CodeAnalysis.SyntaxTree[]]@($sources | ForEach-Object {
    $path = Join-Path $PSScriptRoot $_
    [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText(
        [IO.File]::ReadAllText($path), $null, $path, $null, [Threading.CancellationToken]::None)
})
$references = [Microsoft.CodeAnalysis.MetadataReference[]]@(Get-ChildItem "$PSHOME/ref/*.dll" | ForEach-Object {
    [Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($_.FullName)
})
$options = [Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new(
    [Microsoft.CodeAnalysis.OutputKind]::DynamicallyLinkedLibrary)
$compilation = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create('MelvorPilot.UnitTests', $syntax, $references, $options)
$stream = [IO.MemoryStream]::new()
try {
    $result = $compilation.Emit($stream)
    if (!$result.Success) { throw (($result.Diagnostics | Where-Object Severity -eq Error) -join [Environment]::NewLine) }
    $assembly = [Reflection.Assembly]::Load($stream.ToArray())
    $run = $assembly.GetType('UnitTests').GetMethod('Run', [Reflection.BindingFlags]'Static, NonPublic')
    try { $run.Invoke($null, @()) }
    catch { throw $_.Exception.GetBaseException().Message }
} finally {
    $stream.Dispose()
}
