<#
.SYNOPSIS
    一键切换「代理环境变量」在用户注册表 HKCU:\Environment 中的状态。

.DESCRIPTION
    代理环境变量（HTTP_PROXY / HTTPS_PROXY / ALL_PROXY / NO_PROXY）被写死在
    用户注册表 HKCU:\Environment 中，所有新启动的进程都会继承它们。

    这带来一个副作用：一旦关掉本机代理，127.0.0.1:7890 就不存在了，
    依赖这些变量的程序会直接
    ECONNREFUSED 失败，而无法回退到直连。

    本脚本把这四个变量的「开/关」变成一个可随时切换的开关：
      On   -> 写入注册表（恢复已保存的值），程序走本地代理
      Off  -> 从注册表移除这些变量，应用按各自的网络配置连接
      Toggle -> 在两者之间切换

    切换会广播 WM_SETTINGCHANGE，已运行的程序不受影响，需要重启该程序
    才会继承新的环境变量。

.PARAMETER Action
    Toggle（默认）/ On / Off / Status

.EXAMPLE
    .\ProxyToggle.ps1
    .\ProxyToggle.ps1 -Action Off
    .\ProxyToggle.ps1 -Action On
#>
[CmdletBinding()]
param(
    [ValidateSet('Toggle', 'On', 'Off', 'Status')]
    [string]$Action = 'Toggle',
    [switch]$Quiet
)

$ErrorActionPreference = 'Stop'

$RegPath      = 'HKCU:\Environment'
$StateDir     = Join-Path $env:LOCALAPPDATA 'ProxyToggle'
$StateFile    = Join-Path $StateDir 'state.json'
$ProxyVars    = @('HTTP_PROXY', 'HTTPS_PROXY', 'ALL_PROXY', 'NO_PROXY')
$Defaults     = @{
    HTTP_PROXY  = 'http://127.0.0.1:7890'
    HTTPS_PROXY = 'http://127.0.0.1:7890'
    ALL_PROXY   = 'socks5://127.0.0.1:7890'
    NO_PROXY    = 'localhost,127.0.0.1,::1,10.*,172.16.*,172.17.*,172.18.*,172.19.*,172.2*,172.30.*,172.31.*,192.168.*'
}
$ProxyPort    = 7890

function Write-Info { param($m) if (-not $Quiet) { Write-Host $m } }
function Write-Ok   { param($m) if (-not $Quiet) { Write-Host $m -ForegroundColor Green } }
function Write-Warn { param($m) if (-not $Quiet) { Write-Host $m -ForegroundColor Yellow } }

function Get-RegValues {
    $out = @{}
    foreach ($v in $ProxyVars) {
        $item = Get-ItemProperty -Path $RegPath -Name $v -ErrorAction SilentlyContinue
        if ($item -and $null -ne $item.$v -and "$($item.$v)" -ne '') {
            $out[$v] = "$($item.$v)"
        }
    }
    return $out
}

function Save-State {
    param([hashtable]$Values)
    if (-not (Test-Path $StateDir)) { New-Item -ItemType Directory -Path $StateDir -Force | Out-Null }
    $obj = [ordered]@{
        saved    = $Values
        updated  = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss')
    }
    $obj | ConvertTo-Json -Depth 5 | Set-Content -Path $StateFile -Encoding UTF8
}

function Load-State {
    if (Test-Path $StateFile) {
        try { return (Get-Content $StateFile -Raw | ConvertFrom-Json).saved } catch { return $null }
    }
    return $null
}

function Broadcast-EnvChange {
    $sig = @'
[DllImport("user32.dll", SetLastError=true, CharSet=CharSet.Auto)]
public static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, UIntPtr wParam, string lParam, uint fuFlags, uint uTimeout, out UIntPtr lpdwResult);
'@
    if (-not ('EnvBroadcast.Win32' -as [type])) {
        Add-Type -MemberDefinition $sig -Name Win32 -Namespace EnvBroadcast -ErrorAction SilentlyContinue
    }
    $r = [UIntPtr]::Zero
    [void][EnvBroadcast.Win32]::SendMessageTimeout([IntPtr]0xffff, 0x1A, [UIntPtr]::Zero, 'Environment', 2, 5000, [ref]$r)
}

function Test-ProxyPort {
    $c = Get-NetTCPConnection -LocalPort $ProxyPort -State Listen -ErrorAction SilentlyContinue
    if ($c) {
        $p = Get-Process -Id $c[0].OwningProcess -ErrorAction SilentlyContinue
        return @{ Up = $true; Proc = if ($p) { $p.ProcessName } else { 'unknown' } }
    }
    return @{ Up = $false; Proc = $null }
}

function Show-Status {
    $cur = Get-RegValues
    Write-Host ''
    Write-Host '  代理环境变量状态 (HKCU:\Environment)' -ForegroundColor Cyan
    Write-Host '  ---------------------------------------------'
    if ($cur.Keys.Count -eq 0) {
        Write-Host '  状态: OFF  —— 已从注册表移除，新进程将直连' -ForegroundColor Yellow
    } else {
        Write-Host '  状态: ON   —— 新进程将走本机代理' -ForegroundColor Green
        foreach ($v in $ProxyVars) {
            if ($cur.ContainsKey($v)) { Write-Host ("    {0,-12}= {1}" -f $v, $cur[$v]) }
        }
    }
    $st = Test-ProxyPort
    if ($st.Up) {
        Write-Host ("  本地代理端口 {0}: 正在监听 ({1})" -f $ProxyPort, $st.Proc) -ForegroundColor DarkGray
    } else {
        Write-Host ("  本地代理端口 {0}: 未监听  <-- ON 状态下使用该端口的请求可能失败" -f $ProxyPort) -ForegroundColor Red
    }
    $sv = Load-State
    if ($sv) {
        Write-Host '  已保存的取值（供 ON 恢复）:' -ForegroundColor DarkGray
        foreach ($k in $sv.PSObject.Properties.Name) {
            Write-Host ("    {0,-12}= {1}" -f $k, $sv.$k) -ForegroundColor DarkGray
        }
    }
    Write-Host ''
}

function Set-ProxyOn {
    $sv = Load-State
    $vals = @{}
    foreach ($v in $ProxyVars) {
        if ($sv -and $sv.PSObject.Properties.Name -contains $v -and "$($sv.$v)" -ne '') {
            $vals[$v] = "$($sv.$v)"
        } elseif ($Defaults.ContainsKey($v)) {
            $vals[$v] = $Defaults[$v]
        }
    }
    foreach ($k in $vals.Keys) {
        Set-ItemProperty -Path $RegPath -Name $k -Value $vals[$k] -Type String
    }
    Broadcast-EnvChange
    Save-State -Values $vals
    Write-Ok '  [ON ] 代理环境变量已写入注册表 —— 新进程将走本地代理'
    $st = Test-ProxyPort
    if (-not $st.Up) {
        Write-Warn ("  注意: 本地代理端口 {0} 当前没有监听，请先启动本地代理，否则走代理的程序会失败！" -f $ProxyPort)
    }
    return $vals
}

function Set-ProxyOff {
    $cur = Get-RegValues
    if ($cur.Keys.Count -gt 0) { Save-State -Values $cur }
    foreach ($v in $ProxyVars) {
        Remove-ItemProperty -Path $RegPath -Name $v -ErrorAction SilentlyContinue
    }
    Broadcast-EnvChange
    Write-Ok '  [OFF] 代理环境变量已从注册表移除 —— 新进程将直连'
    return $cur
}

# ------------------------------- 主流程 -------------------------------
if ($Action -eq 'Status') {
    Show-Status
    exit 0
}

$cur = Get-RegValues
$isOn = ($cur.Keys.Count -gt 0)

$target = switch ($Action) {
    'On'    { $true }
    'Off'   { $false }
    default { -not $isOn }
}

Write-Host ''
if ($target) { Set-ProxyOn | Out-Null } else { Set-ProxyOff | Out-Null }

Write-Info '  提示: 已运行的程序需要重新打开才会读取新设置'

Show-Status
exit 0
