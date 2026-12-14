# laplaya-daemon.ps1 -- the desktop la.playa session. no browser.
#
# architecture (oz, dec 13 2026): a local daemon speaking the player
# api language, mpd-style. it registers itself as the desktop
# session (sid desktop-daemon, class desktop), polls
# GET /api/player/command for target=desktop commands, heartbeats
# POST /api/player/now, reports plays POST /api/player/play after
# 30s listened, and plays audio locally. the ahk bar/keybinds talk
# to it through the driver cli (local named pipe, instant) -- the
# web session is not needed for desktop playback at all anymore.
#
# playback engine: wpf System.Windows.Media.MediaPlayer, in-box
# windows, zero installs (oz: no mpv dependency, write it
# ourselves). evaluated vs winmm mci (ancient, stringly, flaky
# seek/position) and raw media foundation com (capable, but a
# com-interop swamp from powershell). wpf wins: Open/Play/Pause/
# Stop, Position seek, Volume, IsMuted, NaturalDuration,
# MediaEnded/MediaFailed events. format limits, honestly: it
# plays what windows codecs play -- mp3/m4a/aac/wav/wma for sure,
# flac/ogg/opus only if codecs happen to be installed. the
# library is 1854/1854 mp3 (verified dec 13 2026), so this is
# not a practical limit today; a future flac track would surface
# as MediaFailed in the log, not silence.
# needs STA: relaunches itself with -STA if started otherwise.
#
# single instance via named mutex: a second launch exits quietly.
# no windows, ever -- window spam is structurally impossible.
# status: laplaya-status.json beside the script, rewritten ~1s.
# log: laplaya-daemon.log (capped). pure ascii (ps5.1 rule).
#
# switches: -Check prints status json and exits (engine/token/daemon).
#           -Once runs one poll cycle (tests).

param([switch]$Check, [switch]$Once, [switch]$ForceOld)

# RETIRED (oz dec 14 2026): the go daemon (laplaya.exe) is the
# only daemon. this ps1 daemon kept running beside it for
# hours, writing empty laplaya-status.json over the go
# daemon's (queue/now-playing flicker) and spamming command
# poll 401 every 2s with a dead token into the shared log.
# refuse to start when the go daemon is present (exe beside
# this script, or its lock marker in cache_dir) unless
# -ForceOld is passed explicitly. pure ascii (ps5.1 rule).
if (-not $Check -and -not $ForceOld) {
    $here = Split-Path -Parent $MyInvocation.MyCommand.Path
    $goExe = Join-Path $here 'laplaya.exe'
    $lock = Join-Path $here 'laplaya-daemon.lock'
    if ((Test-Path $goExe) -or (Test-Path $lock)) {
        Write-Host 'laplaya-daemon.ps1 is retired: the go daemon (laplaya.exe) owns playback/status. not starting. (-ForceOld overrides, expect flicker.)'
        exit 0
    }
}

$ErrorActionPreference = 'Continue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
. (Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) 'laplaya-common.ps1')

function Write-Log($msg) {
    $line = "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') $msg"
    try {
        if ((Test-Path $script:LaplayaLog) -and
            (Get-Item $script:LaplayaLog).Length -gt 262144) {
            $tail = Get-Content $script:LaplayaLog -Tail 200
            Set-Content $script:LaplayaLog $tail -Encoding Ascii
        }
        Add-Content $script:LaplayaLog $line -Encoding Ascii
    } catch { }
}

if ($Check) {
    $fresh = $false
    if (Test-Path $script:LaplayaStatus) {
        $age = (Get-Date) - (Get-Item $script:LaplayaStatus).LastWriteTime
        $fresh = $age.TotalSeconds -lt 10
    }
    Write-Output (@{
        ok = $true; engine = 'wpf-mediaplayer'
        has_token = [bool](Get-OzToken); daemon_fresh = $fresh
    } | ConvertTo-Json -Compress)
    exit 0
}

# wpf needs a single-threaded apartment; relaunch ourselves if not
if ([System.Threading.Thread]::CurrentThread.ApartmentState -ne 'STA') {
    $ps = Join-Path $PSHOME 'powershell.exe'
    Start-Process $ps -WindowStyle Hidden -ArgumentList @(
        '-NoProfile', '-STA', '-ExecutionPolicy', 'Bypass',
        '-File', "`"$($MyInvocation.MyCommand.Path)`"")
    exit 0
}
Add-Type -AssemblyName PresentationCore, WindowsBase

# --- single instance: the anti-window-spam guarantee, generalized
$mutex = New-Object System.Threading.Mutex($false, "Global\$script:PipeName")
if (-not $mutex.WaitOne(0)) {
    Write-Log 'another daemon holds the mutex; exiting'
    exit 0
}

# --- state
$script:Queue = @()          # track objects from data.json
$script:Index = -1
$script:Playing = $false
$script:Position = 0.0
$script:Duration = 0.0
$script:Volume = 0.8
$script:Muted = $false
$script:Shuffle = $false
$script:Repeat = 'off'       # off | all | one
$script:StartedAt = $null
$script:Listened = 0.0
$script:PlayCounted = $false
$script:LastPos = 0.0
$script:LibraryById = @{}

function Load-Library {
    try {
        $data = Get-Library
        $script:LibraryById = @{}
        foreach ($t in $data) { $script:LibraryById[$t.id] = $t }
        Write-Log "library loaded: $($data.Count) tracks"
    } catch {
        Write-Log "library load failed: $($_.Exception.Message)"
    }
}

function Current-Track {
    if ($script:Index -ge 0 -and $script:Index -lt $script:Queue.Count) {
        return $script:Queue[$script:Index]
    }
    return $null
}

# --- playback engine: wpf mediaplayer
$script:Player = New-Object System.Windows.Media.MediaPlayer
$script:Player.Volume = $script:Volume
$script:Player.add_MediaEnded({
    Next-Track
})
$script:Player.add_MediaFailed({
    param($sender, $e)
    Write-Log "media failed: $($e.ErrorException.Message)"
    $script:Playing = $false
    Write-Status
})
$script:Player.add_MediaOpened({
    if ($script:Player.NaturalDuration.HasTimeSpan) {
        $script:Duration = $script:Player.NaturalDuration.TimeSpan.TotalSeconds
    }
})

function Play-Index($i) {
    if ($i -lt 0 -or $i -ge $script:Queue.Count) { return }
    $script:Index = $i
    $t = Current-Track
    $script:StartedAt = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.fffZ')
    $script:Listened = 0.0
    $script:PlayCounted = $false
    $script:LastPos = 0.0
    $script:Position = 0.0
    $script:Duration = 0.0
    if ($t.duration_ms) { $script:Duration = $t.duration_ms / 1000.0 }
    $script:Player.Open([Uri]$t.audio_url)
    $script:Player.Play()
    $script:Playing = $true
    Write-Log "playing: $($t.title) -- $($t.artist)"
    Send-Heartbeat
}

function Next-Track {
    $rand = (Get-Random -Minimum 0 -Maximum 10000) / 10000.0
    $n = Resolve-NextIndex $script:Queue.Count $script:Index `
        $script:Repeat $script:Shuffle $rand
    if ($n -lt 0) {
        $script:Playing = $false
        $script:Player.Pause()
        Send-Heartbeat
        Write-Status
        return
    }
    Play-Index $n
}

function Apply-Command($cmd, $args) {
    switch ($cmd) {
        'play'   { $script:Player.Play(); $script:Playing = $true }
        'pause'  { $script:Player.Pause(); $script:Playing = $false }
        'toggle' {
            $script:Playing = -not $script:Playing
            if ($script:Playing) { $script:Player.Play() }
            else { $script:Player.Pause() }
        }
        'stop' {
            $script:Player.Stop()
            $script:Playing = $false
            $script:Position = 0.0
        }
        'shutdown' {
            Write-Log 'daemon shutdown via control pipe'
            [System.Windows.Threading.Dispatcher]::CurrentDispatcher.InvokeShutdown()
        }
        'next' { Next-Track }
        'prev' {
            if ($script:Position -gt 3 -or $script:Index -le 0) {
                Play-Index $script:Index
            } else {
                Play-Index ($script:Index - 1)
            }
        }
        'seek' {
            if ($null -ne $args.position) {
                $script:Player.Position = [TimeSpan]::FromSeconds([double]$args.position)
            } elseif ($null -ne $args.seconds) {
                $target = $script:Player.Position.TotalSeconds + [double]$args.seconds
                if ($target -lt 0) { $target = 0 }
                $script:Player.Position = [TimeSpan]::FromSeconds($target)
            }
            $script:LastPos = $script:Player.Position.TotalSeconds
        }
        'volume' {
            $script:Volume = [Math]::Max(0.0, [Math]::Min(1.0, [double]$args.level))
            $script:Player.Volume = $script:Volume
        }
        'mute' {
            if ($null -ne $args.muted) { $script:Muted = [bool]$args.muted }
            else { $script:Muted = -not $script:Muted }
            $script:Player.IsMuted = $script:Muted
        }
        'shuffle' {
            if ($null -ne $args.on) { $script:Shuffle = [bool]$args.on }
            else { $script:Shuffle = -not $script:Shuffle }
        }
        'repeat' {
            if ($args.mode) { $script:Repeat = $args.mode }
            else {
                $script:Repeat = switch ($script:Repeat) {
                    'off' { 'all' } 'all' { 'one' } default { 'off' }
                }
            }
        }
        'play-track' {
            $t = $script:LibraryById[$args.track_id]
            if (-not $t) { Load-Library; $t = $script:LibraryById[$args.track_id] }
            if ($t) {
                $script:Queue = @($t)
                Play-Index 0
            } else {
                Write-Log "unknown track_id: $($args.track_id)"
            }
        }
        'queue' {
            $t = $script:LibraryById[$args.track_id]
            if (-not $t) { Load-Library; $t = $script:LibraryById[$args.track_id] }
            if ($t) {
                if ($args.next -and $script:Index -ge 0) {
                    $before = @($script:Queue[0..$script:Index])
                    $after = @()
                    if ($script:Index + 1 -lt $script:Queue.Count) {
                        $after = @($script:Queue[($script:Index + 1)..($script:Queue.Count - 1)])
                    }
                    $script:Queue = $before + @($t) + $after
                } else {
                    $script:Queue = @($script:Queue) + @($t)
                    if ($script:Index -lt 0) { Play-Index 0 }
                }
            }
        }
    }
    Write-Status
}

function Send-Heartbeat {
    $t = Current-Track
    if (-not $t) { return }
    $token = Get-OzToken
    if (-not $token) { return }
    $body = @{
        track_id = $t.id
        title = $t.title
        artist = $t.artist
        is_playing = $script:Playing
        position = [Math]::Round($script:Position, 1)
        duration = [Math]::Round($script:Duration, 1)
        started_at = $script:StartedAt
        sid = $script:DaemonSid
        oztoken = $token
        device_class = $script:DaemonClass
        label = $script:DaemonLabel
        queue_position = $script:Index + 1
        queue_total = $script:Queue.Count
        shuffle = $script:Shuffle
        repeat = $script:Repeat
    }
    $r = Invoke-Api 'POST' '/api/player/now' $body
    if (-not $r.ok) {
        # brand-new downloads are not in the baked _meta yet: 400
        # unknown track until the next player deploy. playback is
        # unaffected; heartbeat resumes when meta catches up.
        Write-Log "heartbeat rejected ($($r.status))"
    }
}

function Maybe-CountPlay {
    $t = Current-Track
    if (-not $t -or $script:PlayCounted) { return }
    if ($script:Listened -lt 30) { return }
    $script:PlayCounted = $true
    $token = Get-OzToken
    $body = @{
        track_id = $t.id
        listened_seconds = [int]$script:Listened
        sid = $script:DaemonSid
        oztoken = $token
    }
    $r = Invoke-Api 'POST' '/api/player/play' $body
    Write-Log "play counted: $($t.title) (api $($r.status))"
}

function Write-Status {
    $t = Current-Track
    $status = [ordered]@{
        ok = $true
        daemon = $true
        title = if ($t) { $t.title } else { '' }
        artist = if ($t) { $t.artist } else { '' }
        track_id = if ($t) { $t.id } else { '' }
        is_playing = $script:Playing
        stale = $false
        position = [Math]::Round($script:Position, 1)
        duration = [Math]::Round($script:Duration, 1)
        volume = $script:Volume
        muted = $script:Muted
        shuffle = $script:Shuffle
        repeat = $script:Repeat
        queue_position = $script:Index + 1
        queue_total = $script:Queue.Count
        updated_at = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.fffZ')
    }
    try {
        $status | ConvertTo-Json -Compress |
            Set-Content $script:LaplayaStatus -Encoding UTF8
    } catch { }
}

function Poll-ApiCommands {
    $token = Get-OzToken
    if (-not $token) { return }
    $path = "/api/player/command?oztoken=$token&sid=$script:DaemonSid" +
            "&class=$script:DaemonClass&label=$script:DaemonLabel"
    $r = Invoke-Api 'GET' $path $null
    if (-not $r.ok) {
        if ($r.status -eq 401) { Write-Log 'command poll 401: token expired?' }
        return
    }
    foreach ($c in @($r.data.cmds)) {
        if ($c.cmd) { Apply-Command $c.cmd $c.args }
    }
}

# --- local control pipe: driver cli sends one json line, gets ok.
# ahk -> driver -> pipe -> here is the instant path; api poll is
# for remote senders (mcp, /remote/, phone).
$script:PipeServer = $null
$script:PipeTask = $null
function Start-ControlPipe {
    $script:PipeServer = New-Object System.IO.Pipes.NamedPipeServerStream(
        $script:PipeName, [System.IO.Pipes.PipeDirection]::InOut, 1,
        [System.IO.Pipes.PipeTransmissionMode]::Byte,
        [System.IO.Pipes.PipeOptions]::Asynchronous)
    $script:PipeTask = $script:PipeServer.WaitForConnectionAsync()
}
function Poll-ControlPipe {
    if (-not $script:PipeTask -or -not $script:PipeTask.IsCompleted) { return }
    try {
        $reader = New-Object System.IO.StreamReader($script:PipeServer)
        $writer = New-Object System.IO.StreamWriter($script:PipeServer)
        $writer.AutoFlush = $true
        $line = $reader.ReadLine()
        if ($line) {
            $msg = $line | ConvertFrom-Json
            Apply-Command $msg.cmd $msg.args
            $writer.WriteLine('{"ok":true}')
        }
    } catch {
        Write-Log "control pipe error: $($_.Exception.Message)"
    }
    try { $script:PipeServer.Disconnect() } catch { }
    $script:PipeTask = $script:PipeServer.WaitForConnectionAsync()
}

function Tick-Position {
    if (-not (Current-Track)) { return }
    $pos = $script:Player.Position.TotalSeconds
    if ($script:Playing) {
        $delta = $pos - $script:LastPos
        if ($delta -gt 0 -and $delta -lt 5) { $script:Listened += $delta }
    }
    $script:LastPos = $pos
    $script:Position = $pos
    if ($script:Player.NaturalDuration.HasTimeSpan) {
        $script:Duration = $script:Player.NaturalDuration.TimeSpan.TotalSeconds
    }
}

# --- main loop: dispatcher timers on the STA thread.
# api poll 2s, heartbeat+playcount 5s, status 1s, control pipe
# + position 250ms. MediaEnded arrives as a wpf event.
Load-Library
Start-ControlPipe
Write-Status
Write-Log 'daemon up: desktop session, wpf engine, no browser involved'

function New-Timer($ms, $action) {
    $timer = New-Object System.Windows.Threading.DispatcherTimer
    $timer.Interval = [TimeSpan]::FromMilliseconds($ms)
    $timer.add_Tick($action)
    $timer.Start()
    return $timer
}
$script:Timers = @(
    (New-Timer $script:PollMs { Poll-ApiCommands }),
    (New-Timer $script:HeartbeatMs { Send-Heartbeat; Maybe-CountPlay }),
    (New-Timer 1000 { Write-Status }),
    (New-Timer 250 { Poll-ControlPipe; Tick-Position })
)
Poll-ApiCommands
if ($Once) {
    Write-Status
    exit 0
}
[System.Windows.Threading.Dispatcher]::Run()
