<#
只读集成冒烟测试：连接真实域，验证登录、对象搜索与域信息读取。
不执行任何写操作（不建号、不改密、不删除、不移动）。

用法：
  powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\ADConsole.Integration.ps1 `
      -Server dc01.example.com -User admin -Password '******'

可选用 -BaseDn 指定搜索起点（默认域根）。
#>
param(
    [Parameter(Mandatory = $true)][string]$Server,
    [Parameter(Mandatory = $true)][string]$User,
    [Parameter(Mandatory = $true)][string]$Password,
    [string]$BaseDn
)

$ErrorActionPreference = 'Stop'
$exe = Join-Path (Split-Path -Parent $PSScriptRoot) 'ADConsoleWpf\bin\Release\ADConsole.exe'
if (-not (Test-Path $exe)) { throw "未找到 $exe，请先运行 ADConsoleWpf\build.cmd。" }

Add-Type -Path $exe

$script:passed = 0
$script:failed = 0
function Check([string]$name, [scriptblock]$body) {
    try {
        & $body | Out-Null
        $script:passed++
        Write-Host "[PASS] $name" -ForegroundColor Green
    }
    catch {
        $script:failed++
        Write-Host "[FAIL] $name - $($_.Exception.Message)" -ForegroundColor Red
    }
}

$svc = New-Object ADConsole.Services.AdService
$cred = New-Object ADConsole.Services.StoredCredential
$cred.Domain = $Server
$cred.UserName = $User
$cred.Password = $Password

Check '连接域控' { $svc.Connect($cred) }
Check '读取域根' { if (-not $svc.RootDn) { throw 'RootDn 为空' } }

$dn = if ($BaseDn) { $BaseDn } else { $svc.RootDn }

Check '搜索用户' {
    $list = $svc.SearchObjects([ADConsole.Services.AdKind]::User, $dn, '', $true)
    if ($null -eq $list) { throw '返回 null' }
}
Check '搜索组' {
    $list = $svc.SearchObjects([ADConsole.Services.AdKind]::Group, $dn, '', $true)
    if ($null -eq $list) { throw '返回 null' }
}
Check '读取密码策略' {
    $rows = $svc.GetDomainPolicy()
    if ($rows.Count -eq 0) { throw '无结果' }
}
Check '枚举域控' {
    $dcs = $svc.GetDomainControllers()
    if ($dcs.Count -eq 0) { throw '无结果' }
}
Check '构建 OU 树' {
    $tree = $svc.BuildOuTree()
    if ($null -eq $tree) { throw '返回 null' }
}
Check '读取原始属性' {
    $rows = $svc.GetRawAttributes($dn)
    if ($rows.Count -eq 0) { throw '无结果' }
}
Check '枚举全局编目' {
    $gcs = $svc.GetGlobalCatalogs()
    if ($null -eq $gcs) { throw '返回 null' }
}

Write-Host ""
Write-Host ("通过 {0} / {1}" -f $script:passed, ($script:passed + $script:failed))
if ($script:failed -gt 0) { exit 1 }
