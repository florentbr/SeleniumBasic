<#
.SYNOPSIS
  Checks that a build keeps the COM surface of SeleniumBasic 2.0.9.0.

.DESCRIPTION
  1. Builds tools/ComCompat (x86 and x64).
  2. Exports Selenium32.tlb / Selenium64.tlb from the built Selenium.dll, as
     TlbExp.exe did for the original release (written next to the DLL).
  3. Dumps both type libraries and the ProgID / CLSID registrations as text and
     compares them with compat/baseline/, which was taken from the original
     2.0.9.0 release (see compat/README.md).

  Fails on any difference in GUIDs, DispIds, vtable offsets, member kinds,
  parameter types, flags or default values, or in ProgIDs / CLSIDs.
  A difference in the upper/lower case of a name only is reported as a
  warning: a type library keeps one spelling per name for the whole library
  and takes the first one it meets, so the spelling follows the order in which
  the compiler emits the types. VBA and VBScript bind names without regard to
  case.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools/check-compat.ps1
#>
param(
    [string]$Dll = "$PSScriptRoot\..\Selenium\bin\Release\Selenium.dll"
)
$ErrorActionPreference = 'Stop'

$root     = (Resolve-Path "$PSScriptRoot\..").Path
$Dll      = (Resolve-Path $Dll).Path
$dllDir   = Split-Path $Dll
$baseline = Join-Path $root 'compat\baseline'
$work     = Join-Path $dllDir 'compat'
$toolSrc  = Join-Path $root 'tools\ComCompat\ComCompat.cs'
$toolBin  = Join-Path $root 'tools\ComCompat\bin'
New-Item -ItemType Directory -Force $work, $toolBin | Out-Null

# --- build the tool with the Roslyn compiler that ships with MSBuild
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$msbuild = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
$csc = Join-Path (Split-Path $msbuild) 'Roslyn\csc.exe'
foreach ($p in 'x86', 'x64') {
    & $csc -nologo -optimize "-platform:$p" "-out:$toolBin\ComCompat-$p.exe" $toolSrc
    if ($LASTEXITCODE -ne 0) { throw "ComCompat build failed ($p)" }
}

function Invoke-Tool([string]$platform, [string[]]$arguments, [string]$outFile) {
    $exe = "$toolBin\ComCompat-$platform.exe"
    if ($outFile) {
        $text = & $exe @arguments
        if ($LASTEXITCODE -ne 0) { throw "ComCompat $arguments failed" }
        [IO.File]::WriteAllText($outFile, (($text -join "`n") + "`n"))
    } else {
        & $exe @arguments | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "ComCompat $arguments failed" }
    }
}

# --- export and dump
Invoke-Tool x86 @('export', $Dll, "$dllDir\Selenium32.tlb", 'win32') $null
Invoke-Tool x64 @('export', $Dll, "$dllDir\Selenium64.tlb", 'win64') $null
Invoke-Tool x86 @('dumptlb', "$dllDir\Selenium32.tlb") "$work\Selenium32.tlb.txt"
Invoke-Tool x64 @('dumptlb', "$dllDir\Selenium64.tlb") "$work\Selenium64.tlb.txt"
Invoke-Tool x86 @('dumpreg', $Dll) "$work\registration.txt"

# --- compare
$failed = $false
foreach ($name in 'Selenium32.tlb.txt', 'Selenium64.tlb.txt', 'registration.txt') {
    $expected = [IO.File]::ReadAllText("$baseline\$name").Replace("`r`n", "`n").Split("`n")
    $actual   = [IO.File]::ReadAllText("$work\$name").Replace("`r`n", "`n").Split("`n")
    $hard = @(); $case = @()
    $n = [Math]::Max($expected.Length, $actual.Length)
    for ($i = 0; $i -lt $n; $i++) {
        $e = if ($i -lt $expected.Length) { $expected[$i] } else { '<missing>' }
        $a = if ($i -lt $actual.Length)   { $actual[$i] }   else { '<missing>' }
        if ($e -ceq $a) { continue }
        $entry = "  line $($i + 1)`n    expected: $e`n    actual:   $a"
        if ($e -eq $a) { $case += $entry } else { $hard += $entry }   # -eq ignores case
    }
    if ($hard.Count -gt 0) {
        $failed = $true
        Write-Host "FAIL $name : $($hard.Count) line(s) differ from SeleniumBasic 2.0.9.0" -ForegroundColor Red
        $hard | Select-Object -First 40 | ForEach-Object { Write-Host $_ }
    } else {
        Write-Host "OK   $name" -ForegroundColor Green
    }
    if ($case.Count -gt 0) {
        Write-Host "     warning: $($case.Count) line(s) differ only in the case of a name (no effect on binding)" -ForegroundColor Yellow
        if ($env:COMPAT_VERBOSE) { $case | ForEach-Object { Write-Host $_ } }
    }
}

if ($failed) { exit 1 }
Write-Host "COM surface identical to SeleniumBasic 2.0.9.0 (tlb: $dllDir)"
