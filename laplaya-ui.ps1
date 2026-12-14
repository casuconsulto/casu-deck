# laplaya-ui.ps1 -- sleek bar + global hotkeys for the daemon.
#
# in-box windows wpf (xaml hosted by powershell), no autohotkey:
# global hotkeys via user32 RegisterHotKey interop + HwndSource
# message hook, tray via winforms NotifyIcon. playback control
# goes to the daemon's local named pipe only; library search and
# auth use laplaya-common.ps1. config: laplaya-remote.ini (see
# readme). pure ascii (ps5.1 rule). needs STA; relaunches itself.

param([switch]$Check)

$ErrorActionPreference = 'Continue'
trap {
    $msg = "laplaya ui error: $($_.Exception.Message)`n" +
        "log: laplaya-daemon.log next to the scripts"
    try {
        Add-Type -AssemblyName PresentationFramework
        [void][System.Windows.MessageBox]::Show($msg, 'la.playa remote')
    } catch { Write-Host $msg }
    exit 1
}
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
. (Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) 'laplaya-common.ps1')

if ($Check) {
    Write-Output (@{ ok = $true; ui = 'wpf'; hotkeys = 'RegisterHotKey' } |
        ConvertTo-Json -Compress)
    exit 0
}
if ([System.Threading.Thread]::CurrentThread.ApartmentState -ne 'STA') {
    $ps = Join-Path $PSHOME 'powershell.exe'
    Start-Process $ps -WindowStyle Hidden -ArgumentList @(
        '-NoProfile', '-STA', '-ExecutionPolicy', 'Bypass',
        '-File', "`"$($MyInvocation.MyCommand.Path)`"")
    exit 0
}
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase
Add-Type -AssemblyName System.Windows.Forms, System.Drawing

# single ui instance
$mutex = New-Object System.Threading.Mutex($false, "Global\$script:PipeName-ui")
if (-not $mutex.WaitOne(0)) {
    [void][System.Windows.MessageBox]::Show(
        'laplaya ui is already running (check the tray / bar).',
        'la.playa remote')
    exit 0
}

# ---------------------------------------------------------- daemon link
$script:DaemonLastLaunch = [DateTime]::MinValue
function Daemon-Fresh {
    if (-not (Test-Path $script:LaplayaStatus)) { return $false }
    $age = (Get-Date) - (Get-Item $script:LaplayaStatus).LastWriteTime
    return $age.TotalSeconds -lt 10
}
function Ensure-Daemon($force = $false) {
    if (Daemon-Fresh) { return }
    if (-not $force -and
        ((Get-Date) - $script:DaemonLastLaunch).TotalSeconds -lt 30) { return }
    $script:DaemonLastLaunch = Get-Date
    $daemon = Join-Path $script:LaplayaDir 'laplaya-daemon.ps1'
    $ps = Join-Path $PSHOME 'powershell.exe'
    Start-Process $ps -WindowStyle Hidden -ArgumentList @(
        '-NoProfile', '-STA', '-ExecutionPolicy', 'Bypass',
        '-File', "`"$daemon`"")
}
function Send-Daemon($cmd, $argsObj) {
    try {
        $client = New-Object System.IO.Pipes.NamedPipeClientStream(
            '.', $script:PipeName, [System.IO.Pipes.PipeDirection]::InOut)
        $client.Connect(400)
        $writer = New-Object System.IO.StreamWriter($client)
        $writer.AutoFlush = $true
        $reader = New-Object System.IO.StreamReader($client)
        $writer.WriteLine((@{ cmd = $cmd; args = $argsObj } |
            ConvertTo-Json -Compress -Depth 5))
        $resp = $reader.ReadLine()
        $client.Close()
        return ($resp -match '"ok"\s*:\s*true')
    } catch { return $false }
}
function Send-Command($cmd, $extra = @{}) {
    # local control channel only; if the daemon is down, start it
    # and retry once (remote senders use the api queue instead)
    if (Send-Daemon $cmd $extra) { return }
    Ensure-Daemon $true
    Start-Sleep -Milliseconds 800
    [void](Send-Daemon $cmd $extra)
}

# ---------------------------------------------------------- prompts
function Show-Prompt($title, $label, $default, $password) {
    $xaml = @"
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
 Title="$title" SizeToContent="WidthAndHeight" WindowStartupLocation="CenterScreen"
 Background="#0A0A0A" Topmost="True" ResizeMode="NoResize">
 <StackPanel Margin="16">
  <TextBlock Text="$label" Foreground="#39FF6A" FontFamily="Consolas" Margin="0,0,0,8"/>
  <PasswordBox Name="Pw" Width="360" Visibility="$(if ($password) {'Visible'} else {'Collapsed'})"/>
  <TextBox Name="Tx" Width="360" Text="$default" Visibility="$(if ($password) {'Collapsed'} else {'Visible'})"/>
  <Button Name="Ok" Content="ok" Margin="0,10,0,0" IsDefault="True"/>
 </StackPanel>
</Window>
"@
    $win = [Windows.Markup.XamlReader]::Parse($xaml)
    $result = @{ value = $null }
    $win.FindName('Ok').add_Click({
        $result.value = if ($password) { $win.FindName('Pw').Password }
                        else { $win.FindName('Tx').Text }
        $win.Close()
    }.GetNewClosure())
    [void]$win.ShowDialog()
    return $result.value
}

function Do-Login {
    $passcode = Show-Prompt 'laplaya login' 'la.playa passcode:' '' $true
    if (-not $passcode) { return $false }
    $r = Invoke-Api 'POST' '/api/player/auth' @{ passcode = $passcode }
    if (-not $r.ok) { return $false }
    Write-IniValue 'auth' 'token' $r.data.token
    Ensure-Daemon $true
    return $true
}

# first run: base url + passcode, written to ini config
if (-not (Read-IniValue 'config' 'api_base_url') -and
    -not (Read-IniValue 'config' 'player_base_url')) {
    $url = Show-Prompt 'laplaya setup' `
        'la.playa api base url (web url works too, api is derived):' `
        'https://tunes.casuconsulto.click' $false
    if (-not $url) { $url = 'https://tunes.casuconsulto.click' }
    Write-IniValue 'config' 'api_base_url' $url
    $bases = Get-DerivedBases $url ''
    $script:LaplayaBase = $bases.web
    $script:LaplayaApi = $bases.api
}
if (-not (Get-OzToken)) { [void](Do-Login) }

# ---------------------------------------------------------- bar window
$script:Volume = 0.8
$v = Read-IniValue 'state' 'volume'
if ($v) { $script:Volume = [double]$v }
$script:Anchor = Read-IniValue 'ui' 'anchor'
if (-not $script:Anchor) { $script:Anchor = 'bottom-right' }
$script:Results = @()
$script:Library = $null

$xaml = @'
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
 Title="la.playa remote" SizeToContent="WidthAndHeight"
 WindowStyle="None" ResizeMode="NoResize" Topmost="True"
 ShowInTaskbar="False" Background="#0A0A0A" BorderBrush="#00E5FF"
 BorderThickness="1" FontFamily="Consolas">
 <StackPanel Margin="6,5,6,5">
  <StackPanel Orientation="Horizontal">
   <Button Name="Prev" Content="|&lt;" Width="36" Height="30"/>
   <Button Name="Play" Content="|&gt;" Width="42" Height="30" Margin="4,0,0,0"/>
   <Button Name="Next" Content="&gt;|" Width="36" Height="30" Margin="4,0,0,0"/>
   <TextBlock Name="Now" Text="nothing playing" Width="238" Height="30"
     Margin="8,0,0,0" VerticalAlignment="Center" Foreground="#FF2EC4"
     FontSize="13" TextTrimming="CharacterEllipsis"/>
   <Button Name="VolDown" Content="-" Width="28" Height="30"/>
   <TextBlock Name="Vol" Text="80%" Width="44" Height="30"
     VerticalAlignment="Center" TextAlignment="Center"
     Foreground="#39FF6A" FontSize="12"/>
   <Button Name="VolUp" Content="+" Width="28" Height="30"/>
   <Button Name="Find" Content="find" Width="48" Height="30" Margin="4,0,0,0"/>
  </StackPanel>
  <StackPanel Name="SearchPanel" Visibility="Collapsed">
   <TextBox Name="SearchBox" Width="522" Height="30" Margin="0,5,0,0"
     Background="#111111" Foreground="#39FF6A" FontSize="14"/>
   <ListBox Name="SearchList" Width="522" Height="220"
     Background="#0A0A0A" Foreground="#00E5FF" FontSize="13"/>
   <TextBlock Name="SearchHint" Foreground="#888888" FontSize="10"
     Text="up/down pick - enter play - shift+enter queue next - esc close"/>
  </StackPanel>
 </StackPanel>
</Window>
'@
$script:Win = [Windows.Markup.XamlReader]::Parse($xaml)
function El($name) { return $script:Win.FindName($name) }

# anchors: corners + edge-centers inside the work area
function Anchor-Pos($anchor, $w, $h) {
    $wa = [System.Windows.SystemParameters]::WorkArea
    $l = $wa.Left; $t = $wa.Top; $r = $wa.Right; $b = $wa.Bottom
    switch ($anchor) {
        'bottom-right'  { return @(($r - $w), ($b - $h)) }
        'bottom-left'   { return @($l, ($b - $h)) }
        'bottom-center' { return @(($l + ($r - $l - $w) / 2), ($b - $h)) }
        'top-right'     { return @(($r - $w), $t) }
        'top-left'      { return @($l, $t) }
        'top-center'    { return @(($l + ($r - $l - $w) / 2), $t) }
        'left-center'   { return @($l, ($t + ($b - $t - $h) / 2)) }
        default         { return @(($r - $w), ($t + ($b - $t - $h) / 2)) }
    }
}
$script:AnchorList = @('bottom-right','bottom-center','bottom-left',
    'top-right','top-center','top-left','right-center','left-center')
function Place-Bar {
    $script:Win.UpdateLayout()
    $pos = Anchor-Pos $script:Anchor $script:Win.ActualWidth $script:Win.ActualHeight
    $script:Win.Left = $pos[0]
    $script:Win.Top = $pos[1]
}
function Snap-Bar {
    $best = $script:Anchor; $bestD = [double]::MaxValue
    foreach ($a in $script:AnchorList) {
        $pos = Anchor-Pos $a $script:Win.ActualWidth $script:Win.ActualHeight
        $d = [Math]::Pow($pos[0] - $script:Win.Left, 2) +
             [Math]::Pow($pos[1] - $script:Win.Top, 2)
        if ($d -lt $bestD) { $bestD = $d; $best = $a }
    }
    $script:Anchor = $best
    Write-IniValue 'ui' 'anchor' $best
    Place-Bar
}
# alt-drag only, snap to anchor on release; plain drag does nothing
$script:Win.add_MouseLeftButtonDown({
    param($sender, $e)
    if ([System.Windows.Input.Keyboard]::Modifiers -band
        [System.Windows.Input.ModifierKeys]::Alt) {
        $script:Win.DragMove()
        Snap-Bar
    }
})

function Update-Volume {
    (El 'Vol').Text = "$([int]($script:Volume * 100))%"
}
function Set-Volume($delta) {
    $script:Volume = [Math]::Max(0.0, [Math]::Min(1.0, $script:Volume + $delta))
    Write-IniValue 'state' 'volume' ([Math]::Round($script:Volume, 2))
    Send-Command 'volume' @{ level = [Math]::Round($script:Volume, 2) }
    Update-Volume
}

(El 'Prev').add_Click({ Send-Command 'prev' })
(El 'Play').add_Click({ Send-Command 'toggle' })
(El 'Next').add_Click({ Send-Command 'next' })
(El 'VolDown').add_Click({ Set-Volume -0.05 })
(El 'VolUp').add_Click({ Set-Volume 0.05 })

# ---------------------------------------------------------- search
function Toggle-Search($show) {
    $panel = El 'SearchPanel'
    $open = if ($null -eq $show) {
        $panel.Visibility -ne 'Visible'
    } else { $show }
    $panel.Visibility = if ($open) { 'Visible' } else { 'Collapsed' }
    Place-Bar
    if ($open) {
        $script:Win.Show()
        $script:Win.Activate()
        (El 'SearchBox').Focus()
        Run-Search
    }
}
$script:SearchTimer = New-Object System.Windows.Threading.DispatcherTimer
$script:SearchTimer.Interval = [TimeSpan]::FromMilliseconds(300)
$script:SearchTimer.add_Tick({
    $script:SearchTimer.Stop()
    Run-Search
})
function Run-Search {
    if (-not $script:Library) {
        try { $script:Library = Get-Library } catch { return }
    }
    $q = (El 'SearchBox').Text
    $script:Results = @(Filter-Library $script:Library $q 50)
    $list = El 'SearchList'
    $list.Items.Clear()
    foreach ($t in $script:Results) {
        [void]$list.Items.Add("$($t.title) -- $($t.artist)")
    }
    if ($list.Items.Count -gt 0) { $list.SelectedIndex = 0 }
    (El 'SearchHint').Text =
        "$($script:Results.Count) results - enter play - shift+enter queue next - esc close"
}
(El 'SearchBox').add_TextChanged({
    $script:SearchTimer.Stop()
    $script:SearchTimer.Start()
})
function Play-Selected($queueNext) {
    $i = (El 'SearchList').SelectedIndex
    if ($i -lt 0 -or $i -ge $script:Results.Count) { return }
    $t = $script:Results[$i]
    if ($queueNext) {
        Send-Command 'queue' @{ track_id = $t.id; next = $true }
    } else {
        Send-Command 'play-track' @{ track_id = $t.id }
    }
    Toggle-Search $false
}
(El 'SearchList').add_MouseDoubleClick({ Play-Selected $false })
(El 'Find').add_Click({ Toggle-Search $null })
$script:Win.add_PreviewKeyDown({
    param($sender, $e)
    if ((El 'SearchPanel').Visibility -ne 'Visible') { return }
    $shift = [System.Windows.Input.Keyboard]::Modifiers -band
        [System.Windows.Input.ModifierKeys]::Shift
    switch ($e.Key) {
        'Return' { Play-Selected ([bool]$shift); $e.Handled = $true }
        'Escape' { Toggle-Search $false; $e.Handled = $true }
        'Down' {
            $list = El 'SearchList'
            if ($list.SelectedIndex -lt $list.Items.Count - 1) {
                $list.SelectedIndex++
            }
            $e.Handled = $true
        }
        'Up' {
            $list = El 'SearchList'
            if ($list.SelectedIndex -gt 0) { $list.SelectedIndex-- }
            $e.Handled = $true
        }
    }
})

# ---------------------------------------------------------- keybinds
# one data table registers the hotkeys AND renders the cheat
# sheet. ini [keybinds] slug=ctrl+win+kp6 overrides any bind.
$script:Binds = @(
    @{ slug='next';    group='transport'; keys='ctrl+win+kp6';     action='next';                cmd='next' },
    @{ slug='previous';group='transport'; keys='ctrl+win+kp4';     action='previous';            cmd='prev' },
    @{ slug='toggle';  group='transport'; keys='ctrl+win+kp5';     action='play / pause';        cmd='toggle' },
    @{ slug='stop';    group='transport'; keys='ctrl+win+kp0';     action='stop';                cmd='stop' },
    @{ slug='shuffle'; group='transport'; keys='ctrl+win+kp*';     action='shuffle';             cmd='shuffle' },
    @{ slug='repeat';  group='transport'; keys='ctrl+win+kp+';     action='repeat';              cmd='repeat' },
    @{ slug='mute';    group='transport'; keys='ctrl+alt+kp.';     action='mute';                cmd='mute' },
    @{ slug='bar';     group='bar + daemon'; keys='ctrl+win+kp/';  action='show / hide bar';     fn='bar' },
    @{ slug='daemon';  group='bar + daemon'; keys='ctrl+win+kp-';  action='daemon status';       fn='daemon' },
    @{ slug='keybinds';group='bar + daemon'; keys='ctrl+alt+/';    action='this keybinds list';  fn='keybinds' },
    @{ slug='sem-toggle'; group='semantic'; keys='ctrl+alt+win+space'; action='play / pause';   cmd='toggle' },
    @{ slug='sem-previous';group='semantic';keys='ctrl+alt+win+left';  action='previous';       cmd='prev' },
    @{ slug='sem-next'; group='semantic'; keys='ctrl+alt+win+right'; action='next';            cmd='next' },
    @{ slug='sem-volume-up'; group='semantic'; keys='ctrl+alt+win+up'; action='volume up';     fn='volup' },
    @{ slug='sem-volume-down';group='semantic';keys='ctrl+alt+win+down';action='volume down'; fn='voldown' },
    @{ slug='sem-mute'; group='semantic'; keys='ctrl+alt+win+m';     action='mute';            cmd='mute' },
    @{ slug='sem-search';group='semantic'; keys='ctrl+alt+win+f';     action='search tracks';   fn='search' },
    @{ slug='sem-bar';  group='semantic'; keys='ctrl+alt+win+h';     action='show / hide bar'; fn='bar' },
    @{ slug='sem-daemon';group='semantic';keys='ctrl+alt+win+p';     action='daemon status';   fn='daemon' },
    @{ slug='sem-kill';  group='semantic';keys='ctrl+alt+win+x';     action='kill player (ui + daemon, no confirm)'; fn='kill' }
)
foreach ($b in $script:Binds) {
    $override = Read-IniValue 'keybinds' $b.slug
    # ctrl+win+enter/kpenter is windows narrator; a saved bind
    # for it (any slug, incl. the retired search slug, which no
    # longer exists above) is ignored, never registered.
    if ($override -and $override -notmatch '^(?i)ctrl\+win\+(kpenter|enter|return)$' -and
        $override -notmatch '^\^#(NumpadEnter|Enter)$') { $b.keys = $override }
}

$script:KeybindWin = $null
function Toggle-Keybinds {
    if ($script:KeybindWin -and $script:KeybindWin.IsVisible) {
        $script:KeybindWin.Hide()
        return
    }
    if (-not $script:KeybindWin) {
        $lines = @()
        $group = ''
        foreach ($b in $script:Binds) {
            if ($b.group -ne $group) {
                $group = $b.group
                $lines += ''
                $lines += $group
            }
            $lines += ('  {0,-24} {1}' -f $b.keys, $b.action)
        }
        $text = ($lines -join "`n").Trim()
        $xaml = @"
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
 Title="la.playa keybinds" SizeToContent="WidthAndHeight"
 WindowStartupLocation="CenterScreen" WindowStyle="None"
 ResizeMode="NoResize" Topmost="True" ShowInTaskbar="False"
 Background="#0A0A0A" BorderBrush="#FF2EC4" BorderThickness="1"
 FontFamily="Consolas">
 <StackPanel Margin="18,14,18,14">
  <TextBlock Text="la.playa keybinds" Foreground="#FF2EC4"
    FontSize="16" FontWeight="Bold"/>
  <TextBlock Text="$([System.Security.SecurityElement]::Escape($text))"
    Foreground="#39FF6A" FontSize="13"/>
  <TextBlock Text="esc or ctrl+alt+/ closes" Foreground="#888888"
    FontSize="10" Margin="0,10,0,0"/>
 </StackPanel>
</Window>
"@
        $script:KeybindWin = [Windows.Markup.XamlReader]::Parse($xaml)
        $script:KeybindWin.add_PreviewKeyDown({
            param($sender, $e)
            if ($e.Key -eq 'Escape') { $script:KeybindWin.Hide() }
        })
    }
    $script:KeybindWin.Show()
    $script:KeybindWin.Activate()
}

function Invoke-Bind($b) {
    if ($b.cmd) { Send-Command $b.cmd; return }
    switch ($b.fn) {
        'search'   { $script:Win.Show(); Toggle-Search $true }
        'bar'      {
            if ($script:Win.IsVisible) { $script:Win.Hide() }
            else { $script:Win.Show(); Place-Bar }
        }
        'daemon'   { Ensure-Daemon; Update-Now; Show-Balloon }
        'keybinds' { Toggle-Keybinds }
        'volup'    { Set-Volume 0.05 }
        'voldown'  { Set-Volume -0.05 }
        'kill'     {
            # kill means kill, no confirm: daemon shutdown, ui exit
            [void](Send-Daemon 'shutdown' @{})
            $script:Tray.Visible = $false
            [System.Windows.Application]::Current.Shutdown()
        }
    }
}

# RegisterHotKey interop: no autohotkey needed
Add-Type -Namespace Laplaya -Name Hotkey -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern bool RegisterHotKey(System.IntPtr hWnd, int id, uint fsModifiers, uint vk);
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern bool UnregisterHotKey(System.IntPtr hWnd, int id);
'@
$script:KeyMap = @{
    'kp0'=0x60; 'kp1'=0x61; 'kp2'=0x62; 'kp3'=0x63; 'kp4'=0x64
    'kp5'=0x65; 'kp6'=0x66; 'kp7'=0x67; 'kp8'=0x68; 'kp9'=0x69
    'kp*'=0x6A; 'kp+'=0x6B; 'kp-'=0x6D; 'kp.'=0x6E; 'kp/'=0x6F
    'kpenter'=0x0D; 'enter'=0x0D; 'space'=0x20
    'left'=0x25; 'up'=0x26; 'right'=0x27; 'down'=0x28
    '/'=0xBF; 'esc'=0x1B
}
function Parse-Bind($keys) {
    $mods = 0x4000  # MOD_NOREPEAT
    $vk = 0
    foreach ($part in ($keys.ToLower() -split '\+')) {
        switch ($part) {
            'ctrl' { $mods = $mods -bor 0x0002 }
            'alt'  { $mods = $mods -bor 0x0001 }
            'shift'{ $mods = $mods -bor 0x0004 }
            'win'  { $mods = $mods -bor 0x0008 }
            default {
                if ($script:KeyMap.ContainsKey($part)) {
                    $vk = $script:KeyMap[$part]
                } elseif ($part.Length -eq 1) {
                    $vk = [int][char]$part.ToUpper()
                }
            }
        }
    }
    return @{ mods = $mods; vk = $vk }
}

# ---------------------------------------------------------- tray
$script:Tray = New-Object System.Windows.Forms.NotifyIcon
$script:Tray.Icon = [System.Drawing.SystemIcons]::Application
$script:Tray.Text = 'laplaya-remote'
$script:Tray.Visible = $true
function Show-Balloon {
    $title = (El 'Now').Text
    $script:Tray.ShowBalloonTip(2000, 'laplaya-remote', $title,
        [System.Windows.Forms.ToolTipIcon]::Info)
}
$menu = New-Object System.Windows.Forms.ContextMenuStrip
$startupLnk = Join-Path ([Environment]::GetFolderPath('Startup')) 'laplaya-remote.lnk'
function Add-Menu($label, $action) {
    $item = $menu.Items.Add($label)
    $item.add_Click($action)
    return $item
}
[void](Add-Menu 'daemon status' { Ensure-Daemon; Update-Now; Show-Balloon })
[void](Add-Menu 'start daemon' { Ensure-Daemon $true })
[void](Add-Menu 'search' { $script:Win.Show(); Toggle-Search $true })
[void](Add-Menu 'keybinds (ctrl+alt+/)' { Toggle-Keybinds })
$anchorMenu = New-Object System.Windows.Forms.ToolStripMenuItem('anchor')
foreach ($a in $script:AnchorList) {
    $item = $anchorMenu.DropDownItems.Add($a)
    $item.Tag = $a
    $item.add_Click({
        param($sender, $e)
        $script:Anchor = $sender.Tag
        Write-IniValue 'ui' 'anchor' $script:Anchor
        Place-Bar
    })
}
[void]$menu.Items.Add($anchorMenu)
$startupItem = Add-Menu 'start with windows' {
    if (Test-Path $startupLnk) {
        Remove-Item $startupLnk
    } else {
        $shell = New-Object -ComObject WScript.Shell
        $lnk = $shell.CreateShortcut($startupLnk)
        $lnk.TargetPath = Join-Path $PSHOME 'powershell.exe'
        $lnk.Arguments = '-NoProfile -STA -WindowStyle Hidden ' +
            '-ExecutionPolicy Bypass -File "' +
            (Join-Path $script:LaplayaDir 'laplaya-ui.ps1') + '"'
        $lnk.WorkingDirectory = $script:LaplayaDir
        $lnk.Save()
    }
}
$startupItem.Checked = Test-Path $startupLnk
[void](Add-Menu 're-login' {
    Write-IniValue 'auth' 'token' ''
    [void](Do-Login)
})
[void](Add-Menu 'exit' {
    $script:Tray.Visible = $false
    [System.Windows.Application]::Current.Shutdown()
})
$script:Tray.ContextMenuStrip = $menu
$script:Tray.add_DoubleClick({ Ensure-Daemon; Update-Now; Show-Balloon })

# ---------------------------------------------------------- now poll
function Update-Now {
    $title = ''; $artist = ''; $playing = $false; $pos = 0
    if (Test-Path $script:LaplayaStatus) {
        try {
            $st = Get-Content $script:LaplayaStatus -Raw -Encoding UTF8 |
                ConvertFrom-Json
            $title = $st.title; $artist = $st.artist
            $playing = [bool]$st.is_playing; $pos = [double]$st.position
        } catch { }
    }
    if ($title) {
        $glyph = if ($playing) { '|> ' } else { '|| ' }
        $mm = [int][Math]::Floor($pos / 60)
        $ss = '{0:00}' -f ([int]$pos % 60)
        (El 'Now').Text = "$glyph$title -- $artist $mm`:$ss"
        (El 'Play').Content = if ($playing) { '||' } else { '|>' }
    } else {
        (El 'Now').Text = if (Daemon-Fresh) { 'nothing playing' }
                          else { 'daemon starting...' }
        (El 'Play').Content = '|>'
    }
}
$pollMs = Get-ConfigInt 'LAPLAYA_UI_POLL_MS' 'ui_poll_ms' 1000
$timer = New-Object System.Windows.Threading.DispatcherTimer
$timer.Interval = [TimeSpan]::FromMilliseconds($pollMs)
$timer.add_Tick({ Update-Now })
$timer.Start()

# fade until hovered (ini ui fade=0 disables)
if ((Read-IniValue 'ui' 'fade') -ne '0') {
    $idle = 205
    $v = Read-IniValue 'ui' 'idle_opacity'
    if ($v) { $idle = [int]$v }
    $fadeTimer = New-Object System.Windows.Threading.DispatcherTimer
    $fadeTimer.Interval = [TimeSpan]::FromMilliseconds(250)
    $fadeTimer.add_Tick({
        $script:Win.Opacity = if ($script:Win.IsMouseOver) { 1.0 }
                              else { $idle / 255.0 }
    }.GetNewClosure())
    $fadeTimer.Start()
}

# ---------------------------------------------------------- go
Ensure-Daemon $true
$script:Win.Show()
Place-Bar
Update-Volume
Update-Now

# register hotkeys once the window has a handle
$script:Win.add_SourceInitialized({
    $helper = New-Object System.Windows.Interop.WindowInteropHelper($script:Win)
    $source = [System.Windows.Interop.HwndSource]::FromHwnd($helper.Handle)
    $source.AddHook({
        param($hwnd, $msg, $wParam, $lParam, $handled)
        if ($msg -eq 0x0312) {  # WM_HOTKEY
            $id = $wParam.ToInt32()
            if ($id -ge 1 -and $id -le $script:Binds.Count) {
                Invoke-Bind $script:Binds[$id - 1]
                $handled.Value = $true
            }
        }
        return [IntPtr]::Zero
    })
    for ($i = 0; $i -lt $script:Binds.Count; $i++) {
        $p = Parse-Bind $script:Binds[$i].keys
        if ($p.vk -ne 0) {
            [void][Laplaya.Hotkey]::RegisterHotKey(
                $helper.Handle, $i + 1, $p.mods, $p.vk)
        }
    }
})

$app = New-Object System.Windows.Application
[void]$app.Run()
