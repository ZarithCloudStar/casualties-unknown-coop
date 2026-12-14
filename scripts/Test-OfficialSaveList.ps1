# Inspect the compiled view, including the generated listener, without running Unity.
param(
    [ValidateSet('ShipFullgame','PlaytestFullgame')][string]$Configuration = 'ShipFullgame',
    [string]$GamePath = 'D:\steam\steamapps\common\Casualties Unknown'
)
$ErrorActionPreference = 'Stop'
Add-Type -Path "$GamePath\BepInEx\core\Mono.Cecil.dll"
$repo = Split-Path $PSScriptRoot -Parent
$assembly = [Mono.Cecil.AssemblyDefinition]::ReadAssembly("$repo\build\coop4-$Configuration\CasualtiesMP.dll")
function Assert-ListStructure($ok, $description) {
    if (!$ok) { throw "$Configuration failed $description" }
    "PASS $Configuration $description"
}
try {
    $view = $assembly.MainModule.GetType('Together.OfficialSaveList')
    $menu = $assembly.MainModule.GetType('Together.SaveSlotMenu')
    $all = (@($view.Methods.Body.Instructions) + @($view.NestedTypes.Methods.Body.Instructions)) -join ' '
    $row = ($view.Methods | Where-Object Name -eq AddRow).Body.Instructions -join ' '
    $scroll = ($view.Methods | Where-Object Name -eq BuildScroll).Body.Instructions -join ' '
    $bind = ($view.Methods | Where-Object Name -eq Bind).Body.Instructions
    $selection = ($menu.Methods | Where-Object Name -eq SelectRow).Body.Instructions -join ' '
    Assert-ListStructure ($all -match 'PreRunScript::savePrefab' -and $row -match 'cachedPrefab.*Object::Instantiate' -and
        $all -notmatch '::(LoadRun|RefreshSaves|saveContent|Submit)\b') 'clones the prefab without native list or load calls'
    Assert-ListStructure ($row -match 'newobj .*ButtonClickedEvent.*Button::set_onClick.*AddListener' -and
        $all -match 'Action.1<Together.SlotHead>::Invoke' -and $selection -match 'SlotPicker::Select' -and
        $selection -notmatch '::(Submit|Invoke|LoadRun)\b') 'replaces serialized click and previews only'
    $children = foreach ($instruction in $bind) {
        if ($instruction.Operand -like '*::GetChild(*') { $instruction.Previous.OpCode.Name }
        if ($instruction.Operand -like '*<Bind>g__Label*') { $instruction.Previous.Previous.OpCode.Name }
    }
    Assert-ListStructure ((($children | Sort-Object -Unique) -join ',') -eq 'ldc.i4.0,ldc.i4.2,ldc.i4.3,ldc.i4.4,ldc.i4.5,ldc.i4.6' -and
        $all -match 'BiomeIcon/.*Locale::GetOther.*Units::ConvertDistance.*Mathf::RoundToInt.*Units::DistanceUnit') 'native child indices and formatting'
    Assert-ListStructure ($scroll -match 'RectMask2D.*get_ContentHeight.*Scrollbar::set_handleRect.*ScrollRect::set_viewport.*ScrollRect::set_content' -and
        $scroll -match 'set_scrollSensitivity.*set_verticalScrollbarVisibility.*RowAt.*AddRow.*get_RowCount') 'masked dynamic content, wheel and scrollbar'
    Assert-ListStructure ($all -match 'GraphicRaycaster.*Canvas::set_sortingOrder.*Input shield' -and
        $all -match 'set_raycastTarget' -and $all -match 'IsChildOf.*SetSelectedGameObject' -and
        $all -match 'Object::Destroy' -and $menu.Methods.Body.Instructions.Operand -like '*OfficialSaveList::Dispose*') 'modal shield, focus isolation and cleanup'
    Assert-ListStructure ($assembly.CustomAttributes.AttributeType.Name -notcontains 'AssemblyConfigurationAttribute') 'clean assembly configuration'
} finally { $assembly.Dispose() }
