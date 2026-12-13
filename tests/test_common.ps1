# unit checks for laplaya-common.ps1 pure logic.
# run: pwsh -NoProfile -File tests/test_common.ps1
# (windows powershell 5.1 works too; pure ascii on purpose)
$ErrorActionPreference = 'Stop'
. (Join-Path (Split-Path -Parent $PSScriptRoot) 'laplaya-common.ps1')

$script:Failures = 0
function Assert-Eq($got, $want, $name) {
    if ($got -ne $want) {
        Write-Output "FAIL $name : got $got want $want"
        $script:Failures++
    } else {
        Write-Output "ok $name"
    }
}

$data = @(
    [pscustomobject]@{ id = '1'; title = 'mvsk'; artist = 'yung innanet' },
    [pscustomobject]@{ id = '2'; title = 'aphid'; artist = 'an-kal-x-bad' },
    [pscustomobject]@{ id = '3'; title = 'mvsk reprise'; artist = 'someone' }
)
Assert-Eq @(Filter-Library $data 'mvsk').Count 2 'filter one term'
Assert-Eq @(Filter-Library $data 'yung mvsk').Count 1 'filter all terms'
Assert-Eq @(Filter-Library $data '').Count 3 'filter empty = all'
Assert-Eq @(Filter-Library $data 'zzz').Count 0 'filter none'
Assert-Eq @(Filter-Library $data 'mvsk' 1).Count 1 'filter cap'

Assert-Eq (Resolve-NextIndex 3 0 'off' $false 0.5) 1 'next plain'
Assert-Eq (Resolve-NextIndex 3 2 'off' $false 0.5) -1 'next end stops'
Assert-Eq (Resolve-NextIndex 3 2 'all' $false 0.5) 0 'next repeat all wraps'
Assert-Eq (Resolve-NextIndex 3 1 'one' $false 0.5) 1 'next repeat one'
Assert-Eq (Resolve-NextIndex 0 0 'off' $false 0.5) -1 'next empty queue'
$n = Resolve-NextIndex 5 2 'off' $true 0.4
if ($n -eq 2 -or $n -lt 0 -or $n -ge 5) {
    Write-Output "FAIL shuffle avoids current: $n"; $script:Failures++
} else { Write-Output 'ok shuffle avoids current' }

if ($script:Failures -gt 0) { exit 1 }
Write-Output 'all common tests passed'
