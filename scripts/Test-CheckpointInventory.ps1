# Regression for player-checkpoint inventory record tolerance.
# Loading can create transient extra items; only missing saved records may fail.
$ErrorActionPreference = 'Stop'
Add-Type -Path "$PSHOME/Microsoft.CodeAnalysis.dll"
Add-Type -Path "$PSHOME/Microsoft.CodeAnalysis.CSharp.dll"

function Get-Members($file, $class, [string[]]$names) {
    $path = Join-Path $PSScriptRoot "../ScavPrototypeMP/$file.cs"
    $tree = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([IO.File]::ReadAllText($path))
    $type = $tree.GetRoot().DescendantNodes() | Where-Object {
        $_ -is [Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax] -and $_.Identifier.Text -eq $class
    }
    $members = @($type.Members | Where-Object { $_.Identifier.Text -in $names })
    if ($members.Count -ne $names.Count) { throw "Missing or ambiguous members in $class" }
    ($members | ForEach-Object ToString) -join "`n"
}

$helper = Get-Members Extras/PlayerCheckpoint PlayerCheckpoint @('RecreatedInventoryEnough')
$load = Get-Members Extras/PlayerCheckpoint PlayerCheckpoint @('TryLoadBodyOnly')
if ($load -notmatch 'RecreatedInventoryEnough\(savedItemCount, recreatedItemCount\)') {
    throw 'TryLoadBodyOnly must use the tolerant saved/recreated count check'
}
if ($load -match '_born\.Count\s*!=\s*\(\(JArray\)saved\["items"\]\)\.Count') {
    throw 'TryLoadBodyOnly still rejects extra transient inventory records'
}

$code = @"
public static class CheckpointInventory {
    $helper
}
public static class CheckpointInventoryTests {
    static void Check(bool result, string name) {
        if (!result) throw new System.Exception(name);
        System.Console.WriteLine("PASS " + name);
    }
    public static void Run() {
        Check(CheckpointInventory.RecreatedInventoryEnough(3, 3), "exact saved records pass");
        Check(CheckpointInventory.RecreatedInventoryEnough(3, 4), "extra transient records are tolerated");
        Check(!CheckpointInventory.RecreatedInventoryEnough(4, 3), "a missing saved record still fails");
        Check(CheckpointInventory.RecreatedInventoryEnough(0, 0), "empty inventory passes");
        System.Console.WriteLine("Checkpoint inventory tolerance passed.");
    }
}
"@
Add-Type -TypeDefinition $code
[CheckpointInventoryTests]::Run()
