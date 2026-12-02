# COM compatibility baseline

`baseline/` holds the COM surface of the original SeleniumBasic 2.0.9.0
release, as text. `tools/check-compat.ps1` compares every build against it
(locally and in CI) and fails if anything a VBA / VBScript caller binds to has
changed: type library GUID and version, CLSIDs, IIDs, ProgIDs, DispIds, vtable
offsets, member kinds, parameter types and flags, default values.

| file | what it is |
|---|---|
| `Selenium32.tlb.txt` | dump of `Selenium32.tlb` from the 2.0.9.0 installer |
| `Selenium64.tlb.txt` | dump of `Selenium64.tlb` from the 2.0.9.0 installer |
| `registration.txt`  | ProgID / CLSID pairs of the 2.0.9.0 `Selenium.dll` |

## How the baseline was taken (2026-12-03)

Source: `SeleniumBasic-2.0.9.0.exe` from
https://github.com/florentbr/SeleniumBasic/releases/tag/v2.0.9.0

| file | SHA-256 |
|---|---|
| SeleniumBasic-2.0.9.0.exe | `0020a7bbd6d68635cd564de4b49d38418ca228a2ce3b2e89df0c7db116748ddb` |
| Selenium.dll   | `5a8004866871f931d6be232ec1aa02d9d08a56ebd93a2a103ca419ec27aa78f7` |
| Selenium32.tlb | `89c4f83d32800be1d20c59364addce6b96c5dfaa1e44471ef5c7e37c35dfe2bd` |
| Selenium64.tlb | `a4adfee175c53671ae7916d09aedb5fb913aa82c2c2ce2ea6fb684d7015f324c` |

    SeleniumBasic-2.0.9.0.exe /VERYSILENT /DIR=<dir>
    ComCompat-x86.exe dumptlb <dir>\Selenium32.tlb  > baseline\Selenium32.tlb.txt
    ComCompat-x64.exe dumptlb <dir>\Selenium64.tlb  > baseline\Selenium64.tlb.txt
    ComCompat-x86.exe dumpreg <dir>\Selenium.dll    > baseline\registration.txt

The exporter in `tools/ComCompat` was checked against TlbExp.exe: exporting the
original 2.0.9.0 `Selenium.dll` with it gives a dump identical, line for line,
to that of the type libraries shipped in the installer (32 and 64 bit).

## Known difference: the case of some names

A type library keeps a single spelling for each name across the whole
library, and takes the first one it meets while the types are exported. The
original DLL was compiled by the pre-Roslyn C# compiler, which emits the types
in a different order, so a build today spells some names differently
(`TakeScreenShot` for `TakeScreenshot`, `Id` for `id`, parameter `className`
for `classname`, ...). Binding is not affected: VBA and VBScript look names up
without regard to case. The VBA editor may however re-case a word in a macro
to the spelling of the referenced library. `check-compat.ps1` reports these
lines as warnings (`COMPAT_VERBOSE=1` lists them).
