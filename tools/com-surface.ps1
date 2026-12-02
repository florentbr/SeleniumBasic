# Copyright (c) 2026, the SeleniumBasic fork contributors. BSD-3-Clause (see LICENSE.txt).
#
# Writes the COM surface of a Selenium.dll as sorted text, so two builds can be
# diffed: the type library id and version, every COM-visible class (CLSID,
# ProgID, class interface, default interface, event source) and every
# COM-visible interface (IID, kind, and each member with its DispId, name,
# kind, return type and parameters with their defaults).
#
# Existing macros bind to exactly these, so a change in this output is a change
# that can break a macro. Run it in its own process for each dll: two
# assemblies named Selenium cannot be loaded side by side.
#
#   powershell -File tools/com-surface.ps1 -Dll path\to\Selenium.dll -Out surface.txt

param(
    [Parameter(Mandatory = $true)][string]$Dll,
    [Parameter(Mandatory = $true)][string]$Out
)
$ErrorActionPreference = 'Stop'

$asm = [Reflection.Assembly]::LoadFile((Resolve-Path $Dll).Path)
$ri = [Runtime.InteropServices.Marshal]
$lines = New-Object System.Collections.Generic.List[string]

function AttrOf($member, [Type]$type) {
    $found = $member.GetCustomAttributes($type, $false)
    if ($found.Length -gt 0) { return $found[0] } else { return $null }
}

function TypeName([Type]$t) {
    if ($t -eq $null) { return 'void' }
    return $t.FullName -replace '^System\.', ''
}

function DefaultOf($p) {
    if (-not $p.IsOptional) { return '' }
    $value = $p.RawDefaultValue
    if ($value -eq [DBNull]::Value -or $value -is [Reflection.Missing]) { return ' = <missing>' }
    if ($value -eq $null) { return ' = null' }
    return " = $value"
}

$libGuid = (AttrOf $asm ([Runtime.InteropServices.GuidAttribute])).Value
$libVer = AttrOf $asm ([Runtime.InteropServices.TypeLibVersionAttribute])
$lines.Add("typelib $($libGuid.ToUpper()) v$($libVer.MajorVersion).$($libVer.MinorVersion)")

foreach ($t in $asm.GetExportedTypes()) {
    if (-not $ri::IsTypeVisibleFromCom($t)) { continue }
    $guid = $t.GUID.ToString().ToUpper()
    if ($t.IsInterface) {
        $kind = AttrOf $t ([Runtime.InteropServices.InterfaceTypeAttribute])
        $kindText = if ($kind) { $kind.Value } else { 'Dual' }
        $lines.Add("interface $($t.FullName) {$guid} $kindText")
        foreach ($m in $t.GetMembers()) {
            if ($m -is [Reflection.MethodInfo] -and $m.IsSpecialName) { continue }
            $dispAttr = AttrOf $m ([Runtime.InteropServices.DispIdAttribute])
            $disp = if ($dispAttr) { $dispAttr.Value } else { '-' }
            if ($m -is [Reflection.PropertyInfo]) {
                $access = @()
                if ($m.CanRead) { $access += 'get' }
                if ($m.CanWrite) { $access += 'set' }
                $params = ($m.GetIndexParameters() | ForEach-Object { "$(TypeName $_.ParameterType) $($_.Name)$(DefaultOf $_)" }) -join ', '
                $lines.Add("  $($t.FullName) dispid=$disp property $(TypeName $m.PropertyType) $($m.Name)[$params] {$($access -join ' ')}")
            } elseif ($m -is [Reflection.MethodInfo]) {
                $params = ($m.GetParameters() | ForEach-Object { "$(TypeName $_.ParameterType) $($_.Name)$(DefaultOf $_)" }) -join ', '
                $lines.Add("  $($t.FullName) dispid=$disp method $(TypeName $m.ReturnType) $($m.Name)($params)")
            }
        }
    } else {
        # The ProgID the class declares is what the installer registers, so
        # that is read first; GenerateProgIdForType (which refuses classes COM
        # cannot create) only fills in for creatable classes that declare none.
        $declared = AttrOf $t ([Runtime.InteropServices.ProgIdAttribute])
        $progId = '-'
        if ($declared) { $progId = $declared.Value }
        elseif ($t.GetConstructor([Type[]]@()) -ne $null -and -not $t.IsAbstract) {
            try { $progId = $ri::GenerateProgIdForType($t) } catch { $progId = '-' }
        }
        $ci = AttrOf $t ([Runtime.InteropServices.ClassInterfaceAttribute])
        $def = AttrOf $t ([Runtime.InteropServices.ComDefaultInterfaceAttribute])
        $src = AttrOf $t ([Runtime.InteropServices.ComSourceInterfacesAttribute])
        $creatable = ($t.IsClass -and -not $t.IsAbstract -and $t.GetConstructor([Type[]]@()) -ne $null)
        $lines.Add(("class {0} {{{1}}} progid={2} classinterface={3} default={4} source={5} creatable={6}" -f
            $t.FullName, $guid, $progId,
            $(if ($ci) { $ci.Value } else { '-' }),
            $(if ($def) { $def.Value.FullName } else { '-' }),
            $(if ($src) { $src.Value } else { '-' }),
            $creatable))
    }
}

$sorted = $lines | Sort-Object -CaseSensitive
[IO.File]::WriteAllLines($Out, [string[]]$sorted)
Write-Host "$($sorted.Count) lines -> $Out"
