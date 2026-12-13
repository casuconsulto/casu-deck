# laplaya-driver.ps1 -- api/local cli for laplaya-remote.
#
# architecture (oz, dec 13 2026): this script interfaces the api
# and the local daemon; the autohotkey script is display + keybinds
# only and calls this. powershell because it is built into windows.
# pure ascii: ps5.1 reads bom-less files as ansi.
#
# subcommands (json on stdout, nothing else):
#   auth            passcode from env LAPLAYA_PASSCODE -> saves the
#                   oz token to the ini, prints {"ok":true}
#   auth-status     {"ok":true,"has_token":bool}
#   now             daemon status file if fresh, else api now
#   command <cmd> [level]   via daemon pipe (instant), else api
#                   POST target=desktop (daemon polls it)
#   play <track_id> / queue <track_id> [-Next]   same routing
#   search <words...>       filter cached library, json array cap 50
#   daemon-check    engine/token/daemon presence json
#
# the passcode is never saved. the token in the ini is the
# credential. exit codes: 0 ok, 2 unauthorized, 1 other.

param(
    [Parameter(Position = 0)][string]$Command,
    [Parameter(Position = 1)][string]$Arg1,
    [Parameter(Position = 2)][string]$Arg2,
    [Parameter(ValueFromRemainingArguments = $true)][string[]]$Rest,
    [switch]$Next
)

$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
. (Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) 'laplaya-common.ps1')

function Out-Json($obj) {
    Write-Output ($obj | ConvertTo-Json -Compress -Depth 5)
}
function Fail($msg, $code = 1) {
    Out-Json @{ ok = $false; error = $msg }
    exit $code
}

# instant local path: one json line to the daemon pipe.
# returns $true if the daemon took it.
function Send-Daemon($cmd, $argsObj) {
    try {
        $client = New-Object System.IO.Pipes.NamedPipeClientStream(
            '.', $script:PipeName, [System.IO.Pipes.PipeDirection]::InOut)
        $client.Connect(400)
        $writer = New-Object System.IO.StreamWriter($client)
        $writer.AutoFlush = $true
        $reader = New-Object System.IO.StreamReader($client)
        $msg = @{ cmd = $cmd; args = $argsObj } | ConvertTo-Json -Compress -Depth 5
        $writer.WriteLine($msg)
        $resp = $reader.ReadLine()
        $client.Close()
        return ($resp -match '"ok"\s*:\s*true')
    } catch {
        return $false
    }
}

function Send-Command($cmd, $extra) {
    if (Send-Daemon $cmd $extra) {
        Out-Json @{ ok = $true; via = 'daemon' }
        return
    }
    # daemon down: api queue, target desktop; daemon polls on start
    # (commands go stale after 60s server-side, by design)
    $token = Get-OzToken
    if (-not $token) { Fail 'unauthorized' 2 }
    $body = @{ cmd = $cmd; target = 'desktop'; token = $token }
    if ($extra) { foreach ($k in $extra.Keys) { $body[$k] = $extra[$k] } }
    $r = Invoke-Api 'POST' '/api/player/command' $body
    if (-not $r.ok) {
        if ($r.status -eq 401) { Fail 'unauthorized' 2 }
        Fail "api $($r.status)" 1
    }
    Out-Json @{ ok = $true; via = 'api'; queued = $r.data.queued }
}

switch ($Command) {
    'auth' {
        $passcode = $env:LAPLAYA_PASSCODE
        if (-not $passcode) { Fail 'no passcode supplied' 1 }
        $r = Invoke-Api 'POST' '/api/player/auth' @{ passcode = $passcode }
        if (-not $r.ok) {
            if ($r.status -eq 401) { Fail 'unauthorized' 2 }
            Fail "api $($r.status)" 1
        }
        Write-IniValue 'auth' 'token' $r.data.token
        Out-Json @{ ok = $true; expires_at = $r.data.expires_at }
    }
    'auth-status' {
        Out-Json @{ ok = $true; has_token = [bool](Get-OzToken) }
    }
    'daemon-check' {
        $fresh = $false
        if (Test-Path $script:LaplayaStatus) {
            $age = (Get-Date) - (Get-Item $script:LaplayaStatus).LastWriteTime
            $fresh = $age.TotalSeconds -lt 10
        }
        Out-Json @{
            ok = $true; engine = 'wpf-mediaplayer'
            has_token = [bool](Get-OzToken); daemon_fresh = $fresh
        }
    }
    'now' {
        if (Test-Path $script:LaplayaStatus) {
            $age = (Get-Date) - (Get-Item $script:LaplayaStatus).LastWriteTime
            if ($age.TotalSeconds -lt 10) {
                Write-Output (Get-Content $script:LaplayaStatus -Raw)
                break
            }
        }
        $r = Invoke-Api 'GET' '/api/player/now?target=desktop' $null
        if (-not $r.ok) { Fail "api $($r.status)" 1 }
        if (-not $r.data.track) {
            Out-Json @{ ok = $true; is_playing = $false; title = '' }
        } else {
            Out-Json @{
                ok = $true
                title = $r.data.track.title
                artist = $r.data.track.artist
                is_playing = [bool]$r.data.is_playing
                stale = [bool]$r.data.stale
                position = $r.data.position
                duration = $r.data.duration
            }
        }
    }
    'command' {
        if (-not $Arg1) { Fail 'command name required' 1 }
        $extra = @{}
        if ($Arg1 -eq 'volume') { $extra = @{ level = [double]$Arg2 } }
        Send-Command $Arg1 $extra
    }
    'play' {
        if (-not $Arg1) { Fail 'track_id required' 1 }
        Send-Command 'play-track' @{ track_id = $Arg1 }
    }
    'queue' {
        if (-not $Arg1) { Fail 'track_id required' 1 }
        $extra = @{ track_id = $Arg1 }
        if ($Next) { $extra['next'] = $true }
        Send-Command 'queue' $extra
    }
    'search' {
        $words = @()
        if ($Arg1) { $words += $Arg1 }
        if ($Arg2) { $words += $Arg2 }
        if ($Rest) { $words += $Rest }
        $query = ($words -join ' ').Trim()
        try {
            $data = Get-Library
        } catch {
            Fail "library fetch failed: $($_.Exception.Message)" 1
        }
        $results = @(Filter-Library $data $query 50 |
            ForEach-Object { [ordered]@{ id = $_.id; title = $_.title; artist = $_.artist } })
        Write-Output (ConvertTo-Json -InputObject @($results) -Compress -Depth 5)
    }
    default {
        Fail "unknown subcommand: $Command" 1
    }
}
