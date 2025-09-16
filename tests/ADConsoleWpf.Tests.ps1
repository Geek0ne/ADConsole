# ============================================================
#  ADConsole (WPF) 逻辑层自动化测试
#  加载编译产物 ADConsole.exe，对纯函数做断言。
#  不触碰真实 AD，不执行任何写操作。
# ============================================================
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$ErrorActionPreference = 'Stop'
$projectDir = Join-Path (Split-Path -Parent $PSScriptRoot) 'ADConsoleWpf'
$temp = Join-Path ([System.IO.Path]::GetTempPath()) 'ADConsole.Tests'
if (-not (Test-Path $temp)) { New-Item -ItemType Directory -Path $temp | Out-Null }

$script:Pass = 0
$script:Fail = 0
$script:Failures = New-Object System.Collections.ArrayList

function Assert-True {
    param([string]$Name, [bool]$Condition, [string]$Detail = '')
    if ($Condition) {
        $script:Pass++
        Write-Host "  [PASS] $Name" -ForegroundColor Green
    }
    else {
        $script:Fail++
        [void]$script:Failures.Add("$Name  $Detail")
        Write-Host "  [FAIL] $Name  $Detail" -ForegroundColor Red
    }
}

function Assert-Eq {
    param([string]$Name, $Actual, $Expected)
    Assert-True $Name ($Actual -eq $Expected) "(实际='$Actual' 期望='$Expected')"
}

function Assert-Null {
    param([string]$Name, $Actual)
    Assert-True $Name ($null -eq $Actual) "(实际='$Actual' 期望=null)"
}

function Assert-NotNull {
    param([string]$Name, $Actual)
    Assert-True $Name ($null -ne $Actual) "(实际=null 期望=非null)"
}

# ---- 列表构造辅助 ----
# 注意 1：不能用 $args 收集行，PowerShell 会把嵌套数组打平成多个参数。
# 注意 2：函数 return 集合会被管道枚举，空集合会变成 $null，
#         必须用 Write-Output -NoEnumerate 原样传出。
function New-Headers {
    param([string[]]$Names)
    $list = New-Object 'System.Collections.Generic.List[string]'
    $list.AddRange($Names)
    Write-Output -NoEnumerate $list
}

function New-Data {
    $list = New-Object 'System.Collections.Generic.List[string[]]'
    Write-Output -NoEnumerate $list
}

function Add-Data {
    param($List, [string[]]$Cells)
    if ($null -eq $List) { throw 'Add-Data: 目标列表为 null（New-Data 未正确返回）' }
    $List.Add($Cells)
}

# ---------------- 加载被测代码 ----------------
Write-Host "`n=== 加载被测代码 ===" -ForegroundColor Cyan

$exePath = Join-Path $projectDir "bin\Release\ADConsole.exe"
if (-not (Test-Path $exePath)) { throw "未找到 $exePath，请先运行 ADConsoleWpf\build.ps1 -Rebuild" }
# PS 5.1 的 Add-Type -Path 不接受 .exe，改用 Assembly.LoadFrom
[void][System.Reflection.Assembly]::LoadFrom($exePath)
Write-Host "  已加载 $exePath"

$Ad  = [ADConsole.Services.AdService]
$Csv = [ADConsole.Services.CsvHelper]
$Err = [ADConsole.Services.AdError]

# ---------------- 1. sAMAccountName 校验 ----------------
Write-Host "`n=== 1. sAMAccountName 校验 ===" -ForegroundColor Cyan

Assert-NotNull "空登录名被拒"        ($Ad::ValidateSam($null))
Assert-NotNull "空串登录名被拒"      ($Ad::ValidateSam(''))
Assert-NotNull "21字符被拒"          ($Ad::ValidateSam('a' * 21))
Assert-Null    "20字符通过"          ($Ad::ValidateSam('a' * 20))
Assert-Null    "1字符通过"           ($Ad::ValidateSam('a'))
Assert-NotNull "含@被拒"             ($Ad::ValidateSam('user@1'))
Assert-NotNull "含/被拒"             ($Ad::ValidateSam('user/1'))
Assert-NotNull "含[]被拒"            ($Ad::ValidateSam('user[1]'))
Assert-NotNull "含冒号被拒"          ($Ad::ValidateSam('user:1'))
Assert-NotNull "含空格被拒"          ($Ad::ValidateSam('user 1'))
Assert-NotNull "点开头被拒"          ($Ad::ValidateSam('.abc'))
Assert-NotNull "点结尾被拒"          ($Ad::ValidateSam('abc.'))
Assert-Null    "带点的登录名通过"    ($Ad::ValidateSam('zhang.san'))
Assert-Null    "带下划线通过"        ($Ad::ValidateSam('zhang_san01'))
Assert-Null    "纯数字通过"          ($Ad::ValidateSam('10001'))
Assert-Null    "中文名通过(AD允许)"  ($Ad::ValidateSam('张三'))
# AD 只禁 ASCII 那 11 个字符，全角逗号不在受限列表内
Assert-Null    "全角逗号属合法字符"  ($Ad::ValidateSam('user，1'))
Assert-NotNull "半角逗号被拒"        ($Ad::ValidateSam('user,1'))

# ---------------- 2. 密码校验 ----------------
Write-Host "`n=== 2. 密码校验 ===" -ForegroundColor Cyan

Assert-NotNull "空密码被拒"   ($Ad::ValidatePassword($null))
Assert-NotNull "7位密码被拒"  ($Ad::ValidatePassword('a' * 7))
Assert-Null    "8位密码通过"  ($Ad::ValidatePassword('a' * 8))
Assert-Null    "16位密码通过" ($Ad::ValidatePassword('a' * 16))

# ---------------- 3. LDAP / RDN 转义 ----------------
Write-Host "`n=== 3. LDAP 转义 ===" -ForegroundColor Cyan

Assert-Eq "转义星号"     ($Ad::EscapeLdap('a*b'))      'a\2ab'
Assert-Eq "转义左括号"   ($Ad::EscapeLdap('a(b'))      'a\28b'
Assert-Eq "转义右括号"   ($Ad::EscapeLdap('a)b'))      'a\29b'
Assert-Eq "转义反斜杠"   ($Ad::EscapeLdap('a\b'))      'a\5cb'
Assert-Eq "转义斜杠"     ($Ad::EscapeLdap('a/b'))      'a\2fb'
Assert-Eq "多特殊字符"   ($Ad::EscapeLdap('a*b(c)'))   'a\2ab\28c\29'
Assert-Eq "尾部字符保留" ($Ad::EscapeLdap('x*'))       'x\2a'
Assert-Eq "普通字符不变" ($Ad::EscapeLdap('张三_01'))  '张三_01'
Assert-Eq "空值返回空"   ($Ad::EscapeLdap(''))         ''

Write-Host "  --- RDN 转义 ---" -ForegroundColor DarkGray
Assert-Eq "RDN 转义逗号"   ($Ad::EscapeRdn('Smith, John')) 'Smith\, John'
Assert-Eq "RDN 转义加号"   ($Ad::EscapeRdn('a+b'))         'a\+b'
Assert-Eq "RDN 转义引号"   ($Ad::EscapeRdn('a"b'))         'a\"b'
Assert-Eq "RDN 转义反斜杠" ($Ad::EscapeRdn('a\b'))         'a\\b'
Assert-Eq "RDN 转义等号"   ($Ad::EscapeRdn('a=b'))         'a\=b'
Assert-Eq "RDN 无特殊字符" ($Ad::EscapeRdn('张三'))        '张三'

# ---------------- 4. DN 剥离 RDN ----------------
Write-Host "`n=== 4. DN 剥离 RDN ===" -ForegroundColor Cyan

Assert-Eq "普通DN"         ($Ad::RemoveFirstRdn('CN=Users,DC=a,DC=cn'))    'DC=a,DC=cn'
Assert-Eq "三层DN"         ($Ad::RemoveFirstRdn('OU=IT,OU=HQ,DC=a,DC=cn')) 'OU=HQ,DC=a,DC=cn'
Assert-Eq "转义逗号"       ($Ad::RemoveFirstRdn('CN=Smith\, John,OU=IT,DC=a')) 'OU=IT,DC=a'
Assert-Eq "转义反斜杠"     ($Ad::RemoveFirstRdn('CN=a\b,DC=a'))            'DC=a'
Assert-Null "单段DN返回空" ($Ad::RemoveFirstRdn('DC=cn'))
Assert-Null "null 安全"    ($Ad::RemoveFirstRdn($null))

# ---------------- 5. 组作用域与类别 ----------------
Write-Host "`n=== 5. 组作用域与类别 ===" -ForegroundColor Cyan

Assert-Eq "全局组"            ($Ad::DescribeGroupScope(0x1))            '全局'
Assert-Eq "域本地组"          ($Ad::DescribeGroupScope(0x2))            '域本地'
Assert-Eq "通用组"            ($Ad::DescribeGroupScope(0x8))            '通用'
Assert-Eq "全局安全组作用域"  ($Ad::DescribeGroupScope(0x80000001L))    '全局'
Assert-Eq "域本地安全组作用域" ($Ad::DescribeGroupScope(0x80000002L))   '域本地'
Assert-Eq "通用安全组作用域"  ($Ad::DescribeGroupScope(0x80000008L))    '通用'
Assert-Eq "全局通讯组作用域"  ($Ad::DescribeGroupScope(0x1))            '全局'
Assert-Eq "无作用域位"        ($Ad::DescribeGroupScope(0x80000000L))    '未知'

Assert-Eq "安全组"       ($Ad::DescribeGroupCategory(0x80000001L)) '安全组'
Assert-Eq "通讯组"       ($Ad::DescribeGroupCategory(0x1))         '通讯组'
Assert-Eq "全局通讯组"   ($Ad::DescribeGroupCategory(0x1))         '通讯组'
Assert-Eq "域本地安全组" ($Ad::DescribeGroupCategory(0x80000002L)) '安全组'

# ---------------- 6. 4624 登录类型 ----------------
Write-Host "`n=== 6. 4624 登录类型映射 ===" -ForegroundColor Cyan

Assert-Eq "2 交互式"   ($Ad::DescribeLogonType(2))  '交互式'
Assert-Eq "3 网络"     ($Ad::DescribeLogonType(3))  '网络'
Assert-Eq "4 批处理"   ($Ad::DescribeLogonType(4))  '批处理'
Assert-Eq "5 服务"     ($Ad::DescribeLogonType(5))  '服务'
Assert-Eq "7 解锁"     ($Ad::DescribeLogonType(7))  '解锁'
Assert-Eq "8 网络明文" ($Ad::DescribeLogonType(8))  '网络明文'
Assert-Eq "9 新凭据"   ($Ad::DescribeLogonType(9))  '新凭据'
Assert-Eq "10 RDP"     ($Ad::DescribeLogonType(10)) '远程交互 (RDP)'
Assert-Eq "11 缓存"    ($Ad::DescribeLogonType(11)) '缓存凭据'
Assert-Eq "未知类型"   ($Ad::DescribeLogonType(99)) '类型99'

# ---------------- 7. 密码到期计算 ----------------
Write-Host "`n=== 7. 密码到期计算 ===" -ForegroundColor Cyan
$now = Get-Date

$r = $Ad::ComputeExpiry('张三','zhangsan','OU=IT,DC=a,DC=cn', $now, $now.AddDays(10), $false, $true)
Assert-Eq "剩余10天状态"     $r.Status '即将到期'
Assert-True "剩余10天数值"   (($r.DaysLeft -ge 9) -and ($r.DaysLeft -le 10)) "(实际=$($r.DaysLeft))"
Assert-Eq "所在OU显示完整DN" $r.OuDisplay 'OU=IT,DC=a,DC=cn'
Assert-Eq "到期时间格式化"   $r.ExpireDateText ($now.AddDays(10).ToString('yyyy-MM-dd HH:mm'))

$r = $Ad::ComputeExpiry('李四','lisi','OU=IT,DC=a,DC=cn', $now, $now.AddDays(-3), $false, $true)
Assert-Eq "过期状态"       $r.Status '已过期'
Assert-True "过期天数为负" ($r.DaysLeft -lt 0) "(实际=$($r.DaysLeft))"
Assert-True "过期剩余天数文本含'已过期'" ($r.DaysLeftText -like '已过期*') "(实际=$($r.DaysLeftText))"

$r = $Ad::ComputeExpiry('王五','wangwu','OU=IT,DC=a,DC=cn', $now, $null, $true, $true)
Assert-Eq "永不过期状态"         $r.Status '永不过期'
Assert-Null "永不过期无剩余天数" $r.DaysLeft
Assert-Eq "永不过期到期列显示破折号" $r.ExpireDateText '—'

$r = $Ad::ComputeExpiry('赵六','zhaoliu','OU=IT,DC=a,DC=cn', $null, $null, $false, $true)
Assert-Eq "从未设置状态"           $r.Status '从未设置密码'
Assert-Null "从未设置无到期日"     $r.ExpireDate
Assert-Eq "从未设置剩余天数为破折号" $r.DaysLeftText '—'

$r = $Ad::ComputeExpiry('钱七','qianqi','OU=IT,DC=a,DC=cn', $now, $now.AddDays(3), $false, $false)
Assert-Eq "已禁用优先显示" $r.Status '已禁用'

$r = $Ad::ComputeExpiry('孙八','sunba','OU=IT,DC=a,DC=cn', $now, $now.AddHours(1), $false, $true)
Assert-Eq "今日到期" $r.Status '今日到期'

$r = $Ad::ComputeExpiry('周九','zhoujiu','OU=IT,DC=a,DC=cn', $now, $now.AddDays(10), $false, $true)
Assert-True "正常剩余天数文本为'N 天'" ($r.DaysLeftText -match '^\d+ 天$') "(实际=$($r.DaysLeftText))"

# ---------------- 8. AD 错误翻译 ----------------
Write-Host "`n=== 8. AD 错误翻译 ===" -ForegroundColor Cyan

$hrCases = [ordered]@{
    '0x80072023' = '拒绝访问'
    '0x8007202F' = '违反密码策略'
    '0x8007052D' = '违反密码策略'
    '0x80072035' = '约束违规'
    '0x8007200D' = '对象不存在'
    '0x8007200E' = '命名冲突'
    '0x8007200A' = '属性或值不存在'
    '0x8007054C' = '登录名不可用'
    '0x80070005' = '拒绝访问'
}
foreach ($hrHex in $hrCases.Keys) {
    $hr = [Convert]::ToInt32($hrHex, 16)
    $ex = New-Object System.Runtime.InteropServices.COMException 'test', $hr
    $msg = $Err::Describe($ex)
    Assert-True "$hrHex 映射到友好提示" ($msg -like "*$($hrCases[$hrHex])*") "(实际='$msg')"
    Assert-True "$hrHex 不含原始英文消息" (-not $msg.Contains('test')) "(实际='$msg')"
}

Assert-Eq "未知异常回退到原始消息" ($Err::Describe((New-Object Exception('some failure')))) 'some failure'
Assert-Eq "null 异常"              ($Err::Describe($null)) '未知错误'

# DirectoryServicesCOMException 继承自 COMException，
# 我们的代码正是靠这个判断来取 HResult 的。
$dsEx = New-Object System.DirectoryServices.DirectoryServicesCOMException 'adsi failure'
Assert-True "DirectoryServicesCOMException 属于 COMException" ($dsEx -is [System.Runtime.InteropServices.COMException]) ""

# 注入真实 ADSI 错误码后，应走同一套 HResult 映射
$hrField = [System.Exception].GetField('_HResult', [System.Reflection.BindingFlags]'Instance,NonPublic')
if ($hrField) {
    $hrField.SetValue($dsEx, [Convert]::ToInt32('0x80072023', 16))
    $dsMsg = $Err::Describe($dsEx)
    Assert-True "DirectoryServicesCOMException 也走 HResult 映射" ($dsMsg -like '*拒绝访问*') "(实际='$dsMsg')"
}
else {
    Write-Host "  [SKIP] 取不到 Exception._HResult 私有字段" -ForegroundColor Yellow
}

# ---------------- 9. CSV 单行解析 ----------------
Write-Host "`n=== 9. CSV 单行解析 ===" -ForegroundColor Cyan

Assert-Eq "简单三列"       (($Csv::ParseLine('a,b,c') -join '|')) 'a|b|c'
Assert-Eq "带引号含逗号"   (($Csv::ParseLine('a,"b,c",d') -join '|')) 'a|b,c|d'
Assert-Eq "引号内转义引号" (($Csv::ParseLine('a,"b""c",d') -join '|')) 'a|b"c|d'
Assert-Eq "去除首尾空格"   (($Csv::ParseLine(' a , b ') -join '|')) 'a|b'
Assert-Eq "空行一个空单元格" (($Csv::ParseLine('') -join '|')) ''
Assert-Eq "末尾空列保留"   (($Csv::ParseLine('a,b,') -join '|')) 'a|b|'
Assert-Eq "引号包裹整列"   (($Csv::ParseLine('"hello",world') -join '|')) 'hello|world'
Assert-Eq "中文含逗号引号" (($Csv::ParseLine('"李,四",x') -join '|')) '李,四|x'

# ---------------- 10. CSV 表头映射与行校验 ----------------
Write-Host "`n=== 10. CSV 表头映射与行校验 ===" -ForegroundColor Cyan

# 10.1 英文标准表头
$h = New-Headers @('SamAccountName','Name','Password','OU','Department','Title','Email','Phone','Description')
$d = New-Data
Add-Data $d @('zhangsan','张三','P@ssw0rd!234','OU=IT,DC=a,DC=cn','研发','工程师','a@b.cn','13800000000','备注')
$r = $Csv::MapRows($h, $d, 'DC=a,DC=cn', $null)
Assert-Eq "英文表头行数"     $r.Count 1
Assert-Eq "英文表头首行单元格数" $d[0].Count 9
Assert-Eq "英文表头登录名"   $r[0].SamAccountName 'zhangsan'
Assert-Eq "英文表头姓名"     $r[0].Name '张三'
Assert-Eq "英文表头密码"     $r[0].Password 'P@ssw0rd!234'
Assert-Eq "英文表头OU"       $r[0].OuDn 'OU=IT,DC=a,DC=cn'
Assert-Eq "英文表头部门"     $r[0].Department '研发'
Assert-Eq "英文表头职位"     $r[0].Title '工程师'
Assert-Eq "英文表头邮箱"     $r[0].Email 'a@b.cn'
Assert-Eq "英文表头电话"     $r[0].Phone '13800000000'
Assert-Eq "英文表头说明"     $r[0].Description '备注'
Assert-True "合法行通过校验" $r[0].IsValid "(错误=$($r[0].Error))"
Assert-Null "合法行无错误"   $r[0].Error
Assert-Eq "合法行校验文本为通过" $r[0].ValidationText '通过'

# 10.2 表头别名：Email 本身必须能识别（最常见列名）
$hEmail = New-Headers @('Email')
$dEmail = New-Data
Add-Data $dEmail @('only@b.cn')
$rEmail = $Csv::MapRows($hEmail, $dEmail, 'DC=a,DC=cn', $null)
Assert-Eq "表头 Email 本身可识别" $rEmail[0].Email 'only@b.cn'

# 10.3 中文表头
$h2 = New-Headers @('登录名','姓名','密码','所在OU','部门','职位','邮箱','电话','说明')
$d2 = New-Data
Add-Data $d2 @('lisi','李四','P@ssw0rd!234','OU=IT,DC=a,DC=cn','财务','会计','c@d.cn','13900000000','x')
$r2 = $Csv::MapRows($h2, $d2, 'DC=a,DC=cn', $null)
Assert-Eq "中文表头登录名" $r2[0].SamAccountName 'lisi'
Assert-Eq "中文表头姓名"   $r2[0].Name '李四'
Assert-Eq "中文表头密码"   $r2[0].Password 'P@ssw0rd!234'
Assert-Eq "中文表头OU"     $r2[0].OuDn 'OU=IT,DC=a,DC=cn'
Assert-Eq "中文表头邮箱"   $r2[0].Email 'c@d.cn'
Assert-Eq "中文表头电话"   $r2[0].Phone '13900000000'
Assert-Eq "中文表头说明"   $r2[0].Description 'x'

# 10.4 大小写混排 + 别名
$h3 = New-Headers @('samaccountname','DisplayName','PWD','Path','DEPARTMENT','jobtitle','mail','phone','备注')
$d3 = New-Data
Add-Data $d3 @('wangwu','王五','P@ssw0rd!234','OU=IT,DC=a,DC=cn','采购','主管','e@f.cn','13700000000','y')
$r3 = $Csv::MapRows($h3, $d3, 'DC=a,DC=cn', $null)
Assert-Eq "小写 samaccountname"    $r3[0].SamAccountName 'wangwu'
Assert-Eq "别名 DisplayName 作姓名" $r3[0].Name '王五'
Assert-Eq "别名 PWD"               $r3[0].Password 'P@ssw0rd!234'
Assert-Eq "别名 Path 映射 OU"      $r3[0].OuDn 'OU=IT,DC=a,DC=cn'
Assert-Eq "别名 jobtitle"          $r3[0].Title '主管'
Assert-Eq "别名 Mail 映射邮箱"     $r3[0].Email 'e@f.cn'
Assert-Eq "别名备注"               $r3[0].Description 'y'

# 10.5 缺省值回退
$h4 = New-Headers @('SamAccountName','Name','Password')
$d4 = New-Data
Add-Data $d4 @('zhaoliu','赵六','P@ssw0rd!234')
$r4 = $Csv::MapRows($h4, $d4, 'OU=默认,DC=a,DC=cn', $null)
Assert-Eq "缺省OU回退到默认值" $r4[0].OuDn 'OU=默认,DC=a,DC=cn'

$d4b = New-Data
Add-Data $d4b @('qianqi','','P@ssw0rd!234')
$r4b = $Csv::MapRows($h4, $d4b, 'DC=a,DC=cn', $null)
Assert-Eq "缺省姓名回退到登录名" $r4b[0].Name 'qianqi'

# 10.6 各类校验失败
$d5 = New-Data
Add-Data $d5 (('a' * 21), '张三', 'P@ssw0rd!234')
Add-Data $d5 @('ok_user', '', 'P@ssw0rd!234')
Add-Data $d5 @('ok_user2', '李四', 'short')
Add-Data $d5 @('', '王五', 'P@ssw0rd!234')
Add-Data $d5 @('bad@name', '赵六', 'P@ssw0rd!234')
$r5 = $Csv::MapRows($h4, $d5, 'DC=a,DC=cn', $null)
Assert-Eq "校验输入为 5 行" $d5.Count 5
Assert-Eq "校验输出为 5 行" $r5.Count 5
Assert-True "超长登录名被拒"    ($r5[0].Error -like '*20*')    "(错误=$($r5[0].Error))"
Assert-NotNull "密码过短被拒"   $r5[2].Error
Assert-True "密码过短提示含8"   ($r5[2].Error -like '*8*')     "(错误=$($r5[2].Error))"
Assert-NotNull "登录名为空被拒" $r5[3].Error
Assert-NotNull "非法字符被拒"   $r5[4].Error
Assert-Eq "五行中四行不合法" (($r5 | Where-Object { -not $_.IsValid }).Count) 4
# 姓名留空是设计上的便利：自动用登录名回填（AD 的 CN 不能为空）
Assert-True "姓名为空时自动回填登录名" ($r5[1].Name -eq 'ok_user') "(实际='$($r5[1].Name)')"
Assert-True "回填后该行合法" $r5[1].IsValid "(错误=$($r5[1].Error))"

# 10.7 行号从第 2 行开始（表头占 1 行）
Assert-Eq "首数据行号为2"   $r5[0].LineNo 2
Assert-Eq "第二数据行号为3" $r5[1].LineNo 3
Assert-Eq "第五数据行号为6" $r5[4].LineNo 6

# 10.8 重复登录名检查（委托）
$dup = [Func[string, bool]] { param($sam) return ($sam -eq 'existing') }
$d7 = New-Data
Add-Data $d7 @('existing','张三','P@ssw0rd!234')
Add-Data $d7 @('newuser','李四','P@ssw0rd!234')
$r7 = $Csv::MapRows($h4, $d7, 'DC=a,DC=cn', $dup)
Assert-True "已存在登录名被拒" ($r7[0].Error -like '*已存在*') "(错误=$($r7[0].Error))"
Assert-True "新登录名通过"     $r7[1].IsValid "(错误=$($r7[1].Error))"

# 10.9 姓名含逗号（已由 CSV 解析阶段保护）
$h8 = New-Headers @('SamAccountName','Name','Password')
$d8 = New-Data
Add-Data $d8 @('commauser','李,四','P@ssw0rd!234')
$r8 = $Csv::MapRows($h8, $d8, 'DC=a,DC=cn', $null)
Assert-Eq "含逗号的姓名保留完整" $r8[0].Name '李,四'

# ---------------- 11. CSV 读表与编码识别 ----------------
Write-Host "`n=== 11. CSV 读表与编码识别 ===" -ForegroundColor Cyan

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$utf8Bom   = New-Object System.Text.UTF8Encoding($true)
$gbk       = [System.Text.Encoding]::GetEncoding(936)

# 11.1 普通 UTF-8，引号内含逗号
$p1 = Join-Path $temp 'test-import.csv'
[System.IO.File]::WriteAllText($p1,
    "SamAccountName,Name,Password`r`nuser1,`"张三`",P@ssw0rd!234`r`nuser2,`"李,四`",P@ssw0rd!5678`r`n",
    $utf8NoBom)
$t1 = $Csv::ReadTable($p1, $utf8NoBom)
Assert-Eq "读到 3 行" $t1.Count 3
Assert-Eq "表头三列"  $t1[0].Count 3
Assert-Eq "含逗号的姓名不拆列" $t1[2][1] '李,四'
Assert-Eq "第二行登录名" $t1[2][0] 'user2'

# 11.2 GBK 编码 CSV（表头中文）
$p2 = Join-Path $temp 'test-import-gbk.csv'
[System.IO.File]::WriteAllText($p2, "登录名,姓名,密码`r`nlisi,李四,P@ssw0rd!234`r`n", $gbk)
$rowsRef = $null
$h2b = $Csv::ParseWithEncodingAuto($p2, [ref]$rowsRef)
Assert-Eq "GBK 自动识别表头列数" $h2b.Count 3
Assert-Eq "GBK 表头首列不乱码"   $h2b[0] '登录名'
Assert-Eq "GBK 数据行数"         $rowsRef.Count 1
Assert-Eq "GBK 中文不乱码"       $rowsRef[0][1] '李四'

# 11.3 UTF-8 带 BOM
$p3 = Join-Path $temp 'test-import-bom.csv'
[System.IO.File]::WriteAllText($p3,
    "SamAccountName,Name,Password`r`nzhangsan,张三,P@ssw0rd!234`r`n", $utf8Bom)
$rowsRef3 = $null
$h3b = $Csv::ParseWithEncodingAuto($p3, [ref]$rowsRef3)
Assert-Eq "BOM 表头列数"      $h3b.Count 3
Assert-Eq "BOM 表头无残留BOM" $h3b[0] 'SamAccountName'
Assert-Eq "BOM 数据行数"      $rowsRef3.Count 1

# 11.4 无已知表头时应识别为"无法识别"而非误用
$p4 = Join-Path $temp 'test-import-bad.csv'
[System.IO.File]::WriteAllText($p4, "foo,bar`r`n1,2`r`n", $utf8NoBom)
$rowsRef4 = $null
$h4b = $Csv::ParseWithEncodingAuto($p4, [ref]$rowsRef4)
Assert-Eq "无已知表头时返回空表头" $h4b.Count 0

# ---------------- 12. CSV 写出 ----------------
Write-Host "`n=== 12. CSV 写出 ===" -ForegroundColor Cyan

$outCsv = Join-Path $temp 'test-export.csv'
$oh = New-Headers @('列A','列B')
$orows = New-Object 'System.Collections.Generic.List[System.Collections.Generic.List[string]]'
$inner1 = New-Object 'System.Collections.Generic.List[string]'; $inner1.AddRange([string[]]@('简单','值'))
$inner2 = New-Object 'System.Collections.Generic.List[string]'; $inner2.AddRange([string[]]@('含,逗号','含"引号'))
$orows.Add($inner1); $orows.Add($inner2)
$Csv::WriteCsv($outCsv, $oh, $orows)

$bytes = [System.IO.File]::ReadAllBytes($outCsv)
Assert-True "导出文件带 UTF-8 BOM" (($bytes[0] -eq 0xEF) -and ($bytes[1] -eq 0xBB) -and ($bytes[2] -eq 0xBF))
$exported = [System.IO.File]::ReadAllText($outCsv, $utf8NoBom)
Assert-True "含表头" ($exported -like '列A,列B*') ""
Assert-True "含逗号的单元格被引号包裹" ($exported -like '*"含,逗号"*') ""
Assert-True "含引号的单元格被转义" ($exported -like '*含""引号*') ""

$back = $Csv::ReadTable($outCsv, $utf8NoBom)
Assert-Eq "往返后 3 行" $back.Count 3
Assert-Eq "往返后含逗号的值" $back[2][0] '含,逗号'
Assert-Eq "往返后含引号的值" $back[2][1] '含"引号'

# ---------------- 13. 强密码生成 ----------------
Write-Host "`n=== 13. 强密码生成 ===" -ForegroundColor Cyan

$distinct = New-Object System.Collections.Generic.HashSet[string]
$badLen = 0; $badSpace = 0
for ($i = 0; $i -lt 300; $i++) {
    $p = [ADConsole.MainWindow]::GeneratePassword(16)
    if ($p.Length -ne 16) { $badLen++ }
    if ($p -match '\s')    { $badSpace++ }
    [void]$distinct.Add($p)
}
Assert-Eq "300 次生成长度均为 16"  $badLen 0
Assert-Eq "300 次生成均无空白字符" $badSpace 0
Assert-True "300 次生成全部互不相同" ($distinct.Count -eq 300) "(去重后 $($distinct.Count))"

$hasUpper = $false; $hasLower = $false; $hasDigit = $false; $hasSpecial = $false
foreach ($ch in [ADConsole.MainWindow]::GeneratePassword(16).ToCharArray()) {
    if ($ch -cmatch '[A-Z]') { $hasUpper = $true }
    if ($ch -cmatch '[a-z]') { $hasLower = $true }
    if ($ch -match '\d')     { $hasDigit = $true }
    if ($ch -match '[!@#$%^&*?\-_=+]') { $hasSpecial = $true }
}
Assert-True "含大写"     $hasUpper ""
Assert-True "含小写"     $hasLower ""
Assert-True "含数字"     $hasDigit ""
Assert-True "含特殊字符" $hasSpecial ""

# 12 位密码也应满足四类字符
$short = [ADConsole.MainWindow]::GeneratePassword(12)
$u = $false; $l = $false; $dg = $false; $s = $false
foreach ($ch in $short.ToCharArray()) {
    if ($ch -cmatch '[A-Z]') { $u = $true }
    if ($ch -cmatch '[a-z]') { $l = $true }
    if ($ch -match '\d')     { $dg = $true }
    if ($ch -match '[!@#$%^&*?\-_=+]') { $s = $true }
}
Assert-Eq "12位密码长度正确" $short.Length 12
Assert-True "12位密码四类字符齐全" ($u -and $l -and $dg -and $s) "($short)"

# ---------------- 14. 凭据存储（DPAPI 往返） ----------------
Write-Host "`n=== 14. 凭据存储 (DPAPI) ===" -ForegroundColor Cyan
$credPath = Join-Path $env:APPDATA 'ADConsole\credential.dat'
$Cs = [ADConsole.Services.CredentialStore]

if (Test-Path $credPath) {
    Write-Host "  [SKIP] 已存在真实凭据文件，跳过以免覆盖" -ForegroundColor Yellow
}
else {
    $c = New-Object ADConsole.Services.StoredCredential
    $c.Domain = 'example.com'; $c.UserName = 'testuser'
    $c.Password = 'S3cret!P@ssw0rd'; $c.RememberPassword = $true; $c.AutoLogin = $true
    $Cs::Save($c)

    Assert-True "凭据文件已写入" (Test-Path $credPath) ""
    if (Test-Path $credPath) {
        $raw = [System.Text.Encoding]::UTF8.GetString([System.IO.File]::ReadAllBytes($credPath))
        Assert-True "磁盘上是密文（不含明文密码）" (-not $raw.Contains('S3cret!P@ssw0rd')) ""
        Assert-True "磁盘上不含明文用户名"         (-not $raw.Contains('testuser')) ""
    }

    $loaded = $Cs::Load()
    Assert-NotNull "读回凭据" $loaded
    if ($loaded) {
        Assert-Eq "域名往返"   $loaded.Domain 'example.com'
        Assert-Eq "用户名往返" $loaded.UserName 'testuser'
        Assert-Eq "密码往返"   $loaded.Password 'S3cret!P@ssw0rd'
        Assert-True "记住密码标记往返" $loaded.RememberPassword ""
        Assert-True "自动登录标记往返" $loaded.AutoLogin ""
    }

    # 未勾选"记住密码"时，磁盘上不应出现密码
    $c2 = New-Object ADConsole.Services.StoredCredential
    $c2.Domain = 'x.cn'; $c2.UserName = 'u'; $c2.Password = 'PlainText!123'
    $c2.RememberPassword = $false; $c2.AutoLogin = $false
    $Cs::Save($c2)
    $raw2 = [System.Text.Encoding]::UTF8.GetString([System.IO.File]::ReadAllBytes($credPath))
    Assert-True "未勾选记住密码时不落盘密码" (-not $raw2.Contains('PlainText!123')) ""
    $l2 = $Cs::Load()
    Assert-Eq "未记住时密码为空" $l2.Password ''
    Assert-True "未记住时记住标记为 false" (-not $l2.RememberPassword) ""

    # 损坏文件不应抛异常
    [System.IO.File]::WriteAllText($credPath, 'not-a-valid-cipher', $utf8NoBom)
    Assert-Null "损坏的凭据文件返回 null（不抛异常）" $Cs::Load()

    $Cs::Delete()
    Assert-True "凭据文件已删除" (-not (Test-Path $credPath)) ""
    Assert-Null "删除后再读返回 null" $Cs::Load()
}

# ---------------- 15. 权限等级描述 ----------------
Write-Host "`n=== 15. 权限等级描述 ===" -ForegroundColor Cyan
$Ps = [ADConsole.Services.PermissionService]
$Lv = [ADConsole.Services.PermissionLevel]

Assert-Eq "只读短名"   $Ps::ShortName($Lv::ReadOnly) '只读'
Assert-Eq "委派短名"   $Ps::ShortName($Lv::Delegated) '可写（委派）'
Assert-Eq "管理员短名" $Ps::ShortName($Lv::DomainAdmin) '域管理员'
Assert-True "只读完整描述含'只读'"         ($Ps::Describe($Lv::ReadOnly) -like '*只读*') ""
Assert-True "管理员完整描述含'所有写操作'" ($Ps::Describe($Lv::DomainAdmin) -like '*所有写操作*') ""
Assert-True "委派完整描述含'写操作'"       ($Ps::Describe($Lv::Delegated) -like '*写操作*') ""

# 凭据校验：空值不抛异常且返回 false
Assert-True "空域名校验返回 false"   (-not $Ps::ValidateCredential('', 'u', 'p')) ""
Assert-True "空用户名校验返回 false" (-not $Ps::ValidateCredential('x.cn', '', 'p')) ""
Assert-True "空密码校验返回 false"   (-not $Ps::ValidateCredential('x.cn', 'u', '')) ""
Assert-True "全空校验返回 false"     (-not $Ps::ValidateCredential($null, $null, $null)) ""

# 高权限组只认 Domain Admins / Enterprise Admins
Assert-True "Domain Admins 视为管理员"     ($Ps::IsHighPrivilegeSid('S-1-5-21-1-2-3-512')) ""
Assert-True "Enterprise Admins 视为管理员"  ($Ps::IsHighPrivilegeSid('S-1-5-21-1-2-3-519')) ""
Assert-True "账户操作员不再视为管理员"      (-not $Ps::IsHighPrivilegeSid('S-1-5-21-1-2-3-548')) ""
Assert-True "本机管理员不再视为域管理员"    (-not $Ps::IsHighPrivilegeSid('S-1-5-32-544')) ""
Assert-True "空 SID 不视为管理员"           (-not $Ps::IsHighPrivilegeSid($null)) ""

# 写权限位判定：只有真正能改对象的权限才算写
$rights = [System.DirectoryServices.ActiveDirectoryRights]
Assert-True "GenericWrite 算写权限"   ($Ps::IsWriteRight($rights::GenericWrite)) ""
Assert-True "GenericAll 算写权限"     ($Ps::IsWriteRight($rights::GenericAll)) ""
Assert-True "Delete 算写权限"         ($Ps::IsWriteRight($rights::Delete)) ""
Assert-True "ReadProperty 不算写权限" (-not $Ps::IsWriteRight($rights::ReadProperty)) ""
Assert-True "ListChildren 不算写权限" (-not $Ps::IsWriteRight($rights::ListChildren)) ""

# ---------------- 16. 模型与枚举 ----------------
Write-Host "`n=== 16. 模型与枚举 ===" -ForegroundColor Cyan

$o = New-Object ADConsole.Services.AdObject
Assert-True "AdObject 默认已启用" $o.Enabled ""
Assert-Null "AdObject 默认显示名回退为空" $o.DisplayNameOrName
$o.DisplayName = '张三'
Assert-Eq "优先用 DisplayName" $o.DisplayNameOrName '张三'
$o.DisplayName = ' '
$o.Name = 'zhangsan'
Assert-Eq "空 DisplayName 回退到 Name" $o.DisplayNameOrName 'zhangsan'

$u = New-Object ADConsole.Services.AdObject
$u.Kind = [ADConsole.Services.AdKind]::User
$u.Enabled = $false
Assert-Eq "禁用用户状态列" $u.StatusText '已禁用'
$u.Enabled = $true
Assert-Eq "启用用户状态列" $u.StatusText '正常'
$u.LockedOut = $true
Assert-Eq "锁定用户状态列" $u.StatusText '已锁定'

$cc = New-Object ADConsole.Services.AdObject
$cc.Kind = [ADConsole.Services.AdKind]::Computer
$cc.Enabled = $false
Assert-Eq "禁用计算机状态列" $cc.StatusText '已禁用'
$cc.Enabled = $true
Assert-Eq "启用计算机状态列" $cc.StatusText '已启用'

$g = New-Object ADConsole.Services.AdObject
$g.Kind = [ADConsole.Services.AdKind]::Group
$g.GroupCategory = '安全组'
Assert-Eq "组状态列显示类别" $g.StatusText '安全组'

$ou = New-Object ADConsole.Services.AdObject
$ou.Kind = [ADConsole.Services.AdKind]::OrganizationalUnit
Assert-Eq "OU 状态列" $ou.StatusText 'OU'
$ou.Kind = [ADConsole.Services.AdKind]::Domain
Assert-Eq "域状态列" $ou.StatusText '域'
$ou.Kind = [ADConsole.Services.AdKind]::Container
Assert-Eq "容器状态列" $ou.StatusText '容器'

$t = New-Object ADConsole.Services.OuTreeNode
Assert-NotNull "OuTreeNode.Children 已初始化" $t.Children
Assert-Eq "Children 初始为空" $t.Children.Count 0
$t.Title = '研发中心'
Assert-Eq "ToString 返回 Title" $t.ToString() '研发中心'

# AdError 的回退顺序：先取 Message，取不到才用类型名
Assert-Eq "空消息异常回退到类型名" ($Err::Describe((New-Object System.Exception ''))) 'Exception'
Assert-True "默认消息的异常返回其消息" (($Err::Describe((New-Object System.Exception))) -like '*System.Exception*') ""

# ---------------- 17. 窗口布局结构（防按钮被裁） ----------------
Write-Host "`n=== 17. 窗口布局结构（防按钮被裁） ===" -ForegroundColor Cyan

$uiRoot = Join-Path (Split-Path -Parent $PSScriptRoot) 'ADConsoleWpf'

# 这些对话框全局是 Auto 行布局，若窗口高度写死，在长 DN/系统字体更大时会裁掉底部按钮。
# 现在统一改为 SizeToContent=Height（随内容自动变化，Min/Max 封顶）。
foreach ($f in @('Dialogs\ResetPasswordDialog.xaml', 'Dialogs\EditUserDialog.xaml', 'Dialogs\NewUserDialog.xaml')) {
    $head = (Get-Content (Join-Path $uiRoot $f) -TotalCount 12 -Encoding UTF8) -join ' '
    $nm = [IO.Path]::GetFileNameWithoutExtension($f)
    Assert-True "[$nm] 自适应高度 (SizeToContent=Height)"    ($head -match 'SizeToContent="Height"')
    Assert-True "[$nm] 有 Minimum 高度收口"                  ($head -match 'MinHeight="[0-9]+"')
    Assert-True "[$nm] 有 MaxHeight 封顶（长 DN 时窗口不无限增长）" ($head -match 'MaxHeight="[0-9]+"')
    $headNoMinMax = ($head -replace '(Min|Max)Height="[0-9]+"', '')
    Assert-True "[$nm] 整窗高度不再写死"                     ($headNoMinMax -notmatch 'Height="[0-9]+"')
}

# 数据表格类对话框：必须有 * 弹性行，窗口再挤也轮不到底栏被裁
foreach ($f in @('Dialogs\CsvImportDialog.xaml', 'Dialogs\PasswordExpiryDialog.xaml', 'Dialogs\LoginHistoryDialog.xaml')) {
    $body = Get-Content (Join-Path $uiRoot $f) -Raw -Encoding UTF8
    $nm = [IO.Path]::GetFileNameWithoutExtension($f)
    Assert-True "[$nm] 含 * 弹性行（底栏始终可见）" ($body -match '<RowDefinition Height="\*"\s*/>')
}

# 代码式对话框同样要求 Star 弹性行
foreach ($f in @('Dialogs\NewGroupDialog.cs', 'Dialogs\PickItemsDialog.cs', 'Dialogs\DomainInfoDialog.cs')) {
    $body = Get-Content (Join-Path $uiRoot $f) -Raw -Encoding UTF8
    $nm = [IO.Path]::GetFileNameWithoutExtension($f)
    Assert-True "[$nm] 含 Star 弹性行（底栏始终可见）" ($body -match 'GridUnitType\.Star')
}

# ---------------- 18. 域信息读取健壮性 ----------------
Write-Host "`n=== 18. 域信息读取健壮性 ===" -ForegroundColor Cyan

$adSrc = Get-Content (Join-Path $uiRoot 'Services\AdService.cs') -Raw -Encoding UTF8
$adObjSrc = Get-Content (Join-Path $uiRoot 'Services\AdObject.cs') -Raw -Encoding UTF8
$domDlgSrc = Get-Content (Join-Path $uiRoot 'Dialogs\DomainInfoDialog.cs') -Raw -Encoding UTF8

# 密码策略属性必须用真实架构名（曾误用 pwdHistoryCount / dcFunctionality）
Assert-True "密码历史属性用 pwdHistoryLength"      ($adSrc -match 'pwdHistoryLength')
Assert-True "不再请求不存在的 pwdHistoryCount"      ($adSrc -notmatch 'pwdHistoryCount')
Assert-True "不再请求不存在的 dcFunctionality"      ($adSrc -notmatch 'dcFunctionality')
Assert-True "密码策略改用 Base 搜索读取"            (($adSrc -match 'GetDomainPolicy[\s\S]{0,600}SearchScope\.Base'))
$policyBody = [regex]::Match($adSrc, 'GetDomainPolicy\(\)[\s\S]*?FunctionalLevelName').Value
Assert-True "密码策略方法内不再用 RefreshCache"     ($policyBody.Length -gt 0 -and $policyBody -notmatch 'RefreshCache')

# 单个页签失败不能再弹整窗错误框
Assert-True "域信息各页签独立容错"                  ($domDlgSrc -match 'Safe\("域概览"' -and $domDlgSrc -match 'Safe\("密码与锁定策略"')
Assert-True "域信息对话框不再整窗弹错"              ($domDlgSrc -notmatch 'MessageBox\.Show')
Assert-True "域控不可用错误有中文解释"              ($adObjSrc -match '0x8007203A')

# ---------------- 19. 权限模型（按目标对象判定） ----------------
Write-Host "`n=== 19. 权限模型（按目标对象判定） ===" -ForegroundColor Cyan

$permSrc = Get-Content (Join-Path $uiRoot 'Services\PermissionService.cs') -Raw -Encoding UTF8
$mwSrc = Get-Content (Join-Path $uiRoot 'MainWindow.xaml.cs') -Raw -Encoding UTF8

Assert-True "ACE 判定区分 Allow/Deny"       ($permSrc -match 'AccessControlType\.Deny')
Assert-True "不再把账户操作员当管理员"       ($permSrc -notmatch '"-548"')
Assert-True "不再把本机管理员当域管理员"     ($permSrc -notmatch '"-544"')
Assert-True "权限按目标 DN 判定"             ($permSrc -match 'GetLevel\(string targetDn')
Assert-True "主窗口按选中对象重算写权限"     ($mwSrc -match 'RefreshWriteGate')
Assert-True "主窗口缓存权限结果"             ($mwSrc -match '_permCache')
Assert-True "写操作门禁用当前对象权限"       ($mwSrc -match 'RunWrite[\s\S]{0,300}_effectiveLevel')

# ---------------- 20. 安全护栏与性能（P1） ----------------
Write-Host "`n=== 20. 安全护栏与性能（P1） ===" -ForegroundColor Cyan

$auditSrc = Get-Content (Join-Path $uiRoot 'Services\AuditLog.cs') -Raw -Encoding UTF8
$pwdDlgSrc = Get-Content (Join-Path $uiRoot 'Dialogs\PasswordExpiryDialog.xaml.cs') -Raw -Encoding UTF8

Assert-True "删除使用输入确认框"         ($mwSrc -match 'ConfirmDeleteDialog\.Confirm')
Assert-True "删除前有自我保护"           ($mwSrc -match 'AllowDelete')
Assert-True "叶子删除不再用 DeleteTree"  (($adSrc -match 'DeleteObject[\s\S]{0,900}Children\.Remove') -and ($adSrc -match 'public void DeleteTree'))
Assert-True "审计日志不含密码字段"       ($auditSrc -notmatch 'Password|_password')
Assert-True "写操作接入审计"             ($mwSrc -match 'AuditLog\.Write')
Assert-True "密码到期查询异步执行"       ($pwdDlgSrc -match 'Task\.Run')
Assert-True "密码到期在窗口加载后查询"   ($pwdDlgSrc -match 'Loaded \+= delegate \{ Query_Click')
Assert-True "域信息逐页异步加载"         ($domDlgSrc -match 'AddTabAsync' -and $domDlgSrc -match 'Task\.Run')
Assert-True "搜索结果有上限"             ($adSrc -match 'MaxSearchResults')
Assert-True "概览用单次查询"             ($adSrc -match 'GetOverview[\s\S]{0,2000}foreach \(SearchResult r in s\.FindAll\(\)\)')
Assert-True "所属组不再逐个回查"         ($adSrc -match 'memberOf 只包含组')

# ---------------- 21. 关于窗口 ----------------
Write-Host "`n=== 21. 关于窗口 ===" -ForegroundColor Cyan

$aboutSrc = Get-Content (Join-Path $uiRoot 'Dialogs\AboutDialog.cs') -Raw -Encoding UTF8

Assert-True "关于窗口由菜单打开"      ($mwSrc -match 'AboutDialog')
Assert-True "不再用消息框显示关于"    ($mwSrc -notmatch 'Menu_About[\s\S]{0,300}MessageBox\.Show')
Assert-True "包含开发者 Geek0ne"      ($aboutSrc -match 'Geek0ne')
Assert-True "声明开源免费"            ($aboutSrc -match '开源免费')
Assert-True "声明开发并维护"          ($aboutSrc -match '开发并维护')
Assert-True "包含网站链接"            ($aboutSrc -match 'https://geek0ne\.com')
Assert-True "包含 GitHub 链接"        ($aboutSrc -match 'https://github\.com/geek0ne')
Assert-True "链接用 Hyperlink 可点击" ($aboutSrc -match 'Hyperlink')
Assert-True "链接通过浏览器打开"      ($aboutSrc -match 'Process\.Start')
Assert-True "关于窗口自适应高度"      ($aboutSrc -match 'SizeToContent = SizeToContent\.Height')
Assert-True "关于窗口有高度上下限"    ($aboutSrc -match 'MinHeight' -and $aboutSrc -match 'MaxHeight')
Assert-True "关于窗口无重复关闭按钮"  ($aboutSrc -notmatch 'Content = "关闭"')
Assert-True "关于内容整体居中"        ($aboutSrc -match 'HorizontalAlignment\.Center')
Assert-True "关于链接悬停不变红"      ($aboutSrc -match 'Foreground = LinkForeground' -and $aboutSrc -match 'LinkForeground = CreateLinkBrush')

# ---------------- 22. 列表图标与状态样式 ----------------
Write-Host "`n=== 22. 列表图标与状态样式 ===" -ForegroundColor Cyan

$mwXamlSrc = Get-Content (Join-Path $uiRoot 'MainWindow.xaml') -Raw -Encoding UTF8

Assert-True "名称列使用模板列"        ($mwXamlSrc -match 'DataGridTemplateColumn Header="名称"')
Assert-True "名称列使用本地图标资源"  ($mwXamlSrc -match 'icons/emoji/')
Assert-True "名称列按对象类型换图标"  ($mwXamlSrc -match 'Binding="\{Binding Kind\}"' -and $mwXamlSrc -match 'group\.png' -and $mwXamlSrc -match 'computer\.png')
foreach ($iconName in @('user','group','computer','folder')) {
    Assert-True "存在图标 $iconName.png" (Test-Path (Join-Path $uiRoot ('icons\emoji\' + $iconName + '.png')))
}
Assert-True "状态列使用模板列"        ($mwXamlSrc -match 'DataGridTemplateColumn Header="状态"')
Assert-True "禁用状态有红色感叹号"    ($mwXamlSrc -match 'Value="已禁用"' -and $mwXamlSrc -match '#FFC62828')
Assert-True "锁定状态有橙色标记"      ($mwXamlSrc -match 'Value="已锁定"' -and $mwXamlSrc -match '#FFEF6C00')
Assert-True "工具栏可切换对象类型"    ($mwXamlSrc -match 'KindBox')
Assert-True "提供组与计算机视图"      ($mwXamlSrc -match 'Content="组"' -and $mwXamlSrc -match 'Content="计算机"')
Assert-True "切换类型触发重新加载"    ($mwSrc -match 'KindBox_SelectionChanged' -and $mwSrc -match 'SetMode\(AdKind\.Group\)')
Assert-True "部门/职位列默认隐藏"    ($mwXamlSrc -match 'x:Name="DeptColumn"[\s\S]{0,200}Visibility="Collapsed"' -and $mwXamlSrc -match 'x:Name="TitleColumn"[\s\S]{0,200}Visibility="Collapsed"')
Assert-True "工具栏有列显示勾选下拉"   ($mwXamlSrc -match 'x:Name="ColumnMenuButton"' -and $mwXamlSrc -match '<ContextMenu>' -and $mwXamlSrc -match 'x:Name="ShowDeptItem"[\s\S]{0,160}IsCheckable="True"' -and $mwXamlSrc -match 'x:Name="ShowTitleItem"[\s\S]{0,160}IsCheckable="True"' -and $mwXamlSrc -match 'StaysOpenOnClick="True"')
Assert-True "列勾选联动可见性与记忆"   ($mwSrc -match 'ColumnMenuButton_Click' -and $mwSrc -match 'ColumnItem_Click' -and $mwSrc -match 'ShowDeptItem\.IsChecked' -and $mwSrc -match 'ShowTitleItem\.IsChecked' -and $mwSrc -match 'DeptColumn\.Visibility' -and $mwSrc -match 's\["ShowDept"\] = ShowDeptItem\.IsChecked')
Assert-True "非用户视图禁用列勾选"     ($mwSrc -match 'ShowDeptItem\.IsEnabled = isUser' -and $mwSrc -match 'ShowTitleItem\.IsEnabled = isUser')
Assert-True "组/计算机隐藏无关列"     ($mwSrc -match 'LastLogonColumn\.Visibility' -and $mwSrc -match 'PwdSetColumn\.Visibility')
Assert-True "切换类型刷新列可见性"    ($mwSrc -match 'SetMode[\s\S]{0,200}UpdateColumnVisibility')
Assert-True "DN 列自适应填满宽度"     ($mwXamlSrc -match 'Header="Distinguished Name"[\s\S]{0,150}Width="\*"')
Assert-True "主窗口不再默认最大化"    ($mwXamlSrc -notmatch 'WindowState="Maximized"')
Assert-True "列表开启行虚拟化"        ($mwXamlSrc -match 'EnableRowVirtualization="True"')
Assert-True "虚拟化使用回收模式"      ($mwXamlSrc -match 'VirtualizationMode="Recycling"')
Assert-True "小图标按 16px 解码"      ($mwXamlSrc -match 'DecodePixelWidth="16"')

# ---------------- 23. 许可证 ----------------
Write-Host "`n=== 23. 许可证 ===" -ForegroundColor Cyan

$repoRoot = Split-Path -Parent $PSScriptRoot
$licensePath = Join-Path $repoRoot 'LICENSE'
$readmeSrc = Get-Content (Join-Path $repoRoot 'README.md') -Raw -Encoding UTF8

Assert-True "存在 LICENSE 文件"   (Test-Path $licensePath)
$licenseSrc = if (Test-Path $licensePath) { Get-Content $licensePath -Raw -Encoding UTF8 } else { '' }
Assert-True "许可证限非商业使用" ($licenseSrc -match '非商业|NON-COMMERCIAL')
Assert-True "许可证要求标注来源" ($licenseSrc -match '标注来源|credit')
Assert-True "许可证保留版权声明" ($licenseSrc -match 'Geek0ne')
Assert-True "README 链接许可证"  ($readmeSrc -match '\[LICENSE\]\(LICENSE\)')

# ---------------- 27. 集成测试脚本（只读） ----------------
Write-Host "`n=== 27. 集成测试脚本（只读） ===" -ForegroundColor Cyan

$integPath = Join-Path $repoRoot 'tests\ADConsole.Integration.ps1'
Assert-True "存在集成测试脚本" (Test-Path $integPath)
$integSrc = if (Test-Path $integPath) { Get-Content $integPath -Raw -Encoding UTF8 } else { '' }
Assert-True "集成测试只读（无写操作）" ($integSrc -notmatch 'SetPassword|DeleteObject|CreateUser|MoveObject|SetEnabled|AddMember')
Assert-True "集成测试覆盖连接与搜索"   ($integSrc -match 'Check ''连接域控''' -and $integSrc -match '搜索用户')

# ---------------- 24. P2 功能：移动 / 重命名 / 用户侧组管理 ----------------
Write-Host "`n=== 24. P2 功能：移动 / 重命名 / 用户侧组管理 ===" -ForegroundColor Cyan

$inputDlgSrc = Get-Content (Join-Path $uiRoot 'Dialogs\InputDialog.cs') -Raw -Encoding UTF8
$ouPickSrc = Get-Content (Join-Path $uiRoot 'Dialogs\OuPickerDialog.cs') -Raw -Encoding UTF8

Assert-True "服务层支持移动对象"     ($adSrc -match 'public void MoveObject' -and $adSrc -match 'MoveTo\(')
Assert-True "服务层支持重命名"       ($adSrc -match 'public void RenameObject' -and $adSrc -match '\.Rename\(')
Assert-True "移动前判断是否同容器"   ($adSrc -match 'RemoveFirstRdn\(dn\), newParentDn')
Assert-True "存在 OU 选择对话框"     ($ouPickSrc -match 'class OuPickerDialog')
Assert-True "OU 选择器预选当前容器"  ($ouPickSrc -match 'FindNode\(_tree\.Nodes, currentParentDn\)')
Assert-True "OU 树显示 + 号"          ($ouPickSrc -match 'ShowPlusMinus = true')
Assert-True "OU 树显示虚线"          ($ouPickSrc -match 'ShowLines = true')
Assert-True "每个容器前有类型图标"    ($ouPickSrc -match 'ImageKey')
Assert-True "存在通用输入对话框"     ($inputDlgSrc -match 'class InputDialog')
Assert-True "输入框校验非空"         ($inputDlgSrc -match '内容不能为空')
Assert-True "右键菜单含移动与重命名" ($mwSrc -match '移动到 OU' -and $mwSrc -match '重命名')
Assert-True "所属组右键可移除"       ($mwSrc -match '从该组中移除')
Assert-True "移动走统一写操作"       ($mwSrc -match 'RunWriteAsync\(targets\.Count == 1')

# 复制用户模板
$newUserSrc = Get-Content (Join-Path $uiRoot 'Dialogs\NewUserDialog.xaml.cs') -Raw -Encoding UTF8
Assert-True "服务层支持复制用户资料" ($adSrc -match 'CopyUserProfile')
Assert-True "复制用户会复制组关系"   ($adSrc -match 'AddMember\(g\.DistinguishedName, targetDn\)')
Assert-True "新建用户支持模板预填"   ($newUserSrc -match 'AdObject template')
Assert-True "模板预填部门属性"       ($newUserSrc -match 'DeptBox\.Text = template\.Department')
Assert-True "右键菜单含复制用户"     ($mwSrc -match '复制为新用户')
Assert-True "复制失败会提示组名"     ($mwSrc -match 'failedGroups')
Assert-True "计算机也能重置密码"     ($mwSrc -match 'AdKind\.User && o\.Kind != AdKind\.Computer')
Assert-True "设置密码失败自动走 LDAPS" ($adSrc -match ':636/' -and $adSrc -match 'SecureSocketsLayer')
Assert-True "LDAPS 失败给出排查提示"   ($adSrc -match '确认域控已启用 636 端口')
Assert-True "右键可复制 DN"           ($mwSrc -match '复制 DN' -and $mwSrc -match 'Menu_CopyDn')
Assert-True "右键可复制登录名"         ($mwSrc -match '复制登录名' -and $mwSrc -match 'Menu_CopySam')
Assert-True "列表支持多选"             ($mwXamlSrc -match 'SelectionMode="Extended"')
Assert-True "启用/禁用支持批量"        ($mwSrc -match 'SelectedUsers\(\)' -and $mwSrc -match 'foreach \(AdObject u in users\)')
Assert-True "移动支持批量"             ($mwSrc -match '批量移动对象' -and $mwSrc -match 'SelectedObjects\(\)')
Assert-True "F5 快捷键已绑定"          ($mwSrc -match 'MainWindow_PreviewKeyDown' -and $mwSrc -match 'Key\.F5')
Assert-True "列表快捷键已绑定"        ($mwSrc -match 'Key\.Enter' -and $mwSrc -match 'Key\.Delete' -and $mwSrc -match 'ModifierKeys\.Control')
Assert-True "快捷键不干扰输入框"      ($mwSrc -match 'IsKeyboardFocusWithin')
Assert-True "界面设置可持久化"        ($mwSrc -match 'ApplyUiSettings' -and $mwSrc -match 'SaveUiSettings')
Assert-True "关闭时保存界面状态"      ($mwSrc -match 'OnClosing' -and $mwSrc -match 'UiSettings\.Save')
Assert-True "工具栏可清空搜索"        ($mwXamlSrc -match 'ClearSearch_Click')
Assert-True "空结果有提示"            ($mwSrc -match '没有匹配的对象')
Assert-True "多选显示已选数量"        ($mwSrc -match '已选 ')
$dpiSrc = Get-Content (Join-Path $uiRoot 'app.manifest') -Raw -Encoding UTF8
Assert-True "启用高 DPI 感知"         ($dpiSrc -match 'PerMonitorV2')
Assert-True "OU 树有右键菜单"         ($mwXamlSrc -match 'TreeOu_RightClick' -and $mwSrc -match 'TreeOu.ContextMenu')
Assert-True "树菜单含新建/重命名/移动" ($mwSrc -match '新建用户…' -and $mwSrc -match '重命名…' -and $mwSrc -match '移动到 OU…')
Assert-True "树节点可查看属性"         ($mwSrc -match 'Menu_TreeProperties' -and $mwSrc -match 'RawAttributeDialog')
Assert-True "可设置账户到期时间"       ($adSrc -match 'SetAccountExpires' -and $adSrc -match 'accountExpires')
Assert-True "到期时间对话框已接入"     ($mwSrc -match 'AccountExpiryDialog' -and $mwSrc -match 'Menu_SetExpiry')
$expiryDlgSrc = Get-Content (Join-Path $uiRoot 'Dialogs\AccountExpiryDialog.cs') -Raw -Encoding UTF8
Assert-True "到期日期框宽度适中"       ($expiryDlgSrc -match 'Width = 190' -and $expiryDlgSrc -match 'HorizontalAlignment\.Left')
Assert-True "日历弹层有内边距"         ($expiryDlgSrc -match 'CalendarStyle' -and $expiryDlgSrc -match 'Thickness\(6\)')
Assert-True "对话框主操作按钮在左"     (($inputDlgSrc -match 'buttons\.Children\.Add\(ok\);[\s\S]{0,300}buttons\.Children\.Add\(cancel\)') -and ($expiryDlgSrc -match 'buttons\.Children\.Add\(ok\);[\s\S]{0,300}buttons\.Children\.Add\(cancel\)'))
Assert-True "可读取细粒度密码策略"     ($adSrc -match 'GetPsos' -and $adSrc -match 'Password Settings Container')
Assert-True "域信息含 PSO 页签"         ($domDlgSrc -match '细粒度密码策略')
Assert-True "查询失败可切换域控重试"   ($adSrc -match 'SwitchToAnotherDc' -and $adSrc -match 'CreateSearcher[\s\S]{0,500}SwitchToAnotherDc')
Assert-True "登录失败可重新发现域控"   ($adSrc -match '首选域控连接失败')
Assert-True "可读取 LAPS 密码"         ($adSrc -match 'GetLapsPassword' -and $adSrc -match 'ms-Mcs-AdmPwd')
Assert-True "LAPS 菜单已接入"          ($mwSrc -match '查看 LAPS 密码' -and $mwSrc -match 'Menu_LapsPassword')
Assert-True "可枚举回收站对象"         ($adSrc -match 'GetDeletedObjects' -and $adSrc -match 'Tombstone = true')
Assert-True "服务层可还原删除对象"     ($adSrc -match 'RestoreDeletedObject' -and $adSrc -match 'MoveTo\(parent')
Assert-True "存在回收站界面"           (Test-Path (Join-Path $uiRoot 'Dialogs\RecycleBinDialog.cs'))
Assert-True "工具菜单含回收站"         ($mwXamlSrc -match 'Menu_RecycleBin')

# 原始属性编辑器
$rawDlgSrc = Get-Content (Join-Path $uiRoot 'Dialogs\RawAttributeDialog.cs') -Raw -Encoding UTF8
Assert-True "服务层可读原始属性"     ($adSrc -match 'GetRawAttributes')
Assert-True "服务层可写原始属性"     ($adSrc -match 'SetRawAttribute')
Assert-True "空值表示清除属性"       ($adSrc -match 'col\.Clear\(\)')
Assert-True "二进制属性标记"         ($adSrc -match 'IsBinary')
Assert-True "存在原始属性编辑器"     ($rawDlgSrc -match 'class RawAttributeDialog')
Assert-True "只读账户不可编辑"       ($rawDlgSrc -match '_canWrite && !row\.IsBinary')
Assert-True "保存前二次确认"         ($rawDlgSrc -match 'MessageBoxButton\.YesNo')
Assert-True "属性值可复制"           ($rawDlgSrc -match '复制值' -and $rawDlgSrc -match 'Clipboard\.SetText')
Assert-True "右键菜单含原始属性"     ($mwSrc -match '原始属性编辑器')

# 按 DN / LDAP 过滤器搜索
$SM = [ADConsole.Services.SearchMode]
$AK = [ADConsole.Services.AdKind]
$dnFilter = [ADConsole.Services.AdService]::BuildFilter($AK::User, 'CN=张三,OU=研发,DC=example,DC=com', $SM::Dn)
Assert-True "DN 搜索生成 DN 过滤器" ($dnFilter -like '(distinguishedName=*')
Assert-True "DN 搜索保留逗号结构"   ($dnFilter -like '*OU=研发,DC=example*')
Assert-Eq "LDAP 过滤器原样使用"     ([ADConsole.Services.AdService]::BuildFilter($AK::User, '(&(objectClass=user)(cn=admin))', $SM::LdapFilter)) '(&(objectClass=user)(cn=admin))'
Assert-Eq "LDAP 过滤器自动补括号"   ([ADConsole.Services.AdService]::BuildFilter($AK::User, 'objectClass=user', $SM::LdapFilter)) '(objectClass=user)'
$emptyRejected = $false
try { [ADConsole.Services.AdService]::BuildFilter($AK::User, '   ', $SM::LdapFilter) | Out-Null } catch { $emptyRejected = $true }
Assert-True "空 LDAP 过滤器被拒绝"   $emptyRejected
$prefixFilter = [ADConsole.Services.AdService]::BuildFilter($AK::User, 'zhang', $SM::Prefix)
Assert-True "前缀搜索不带前导通配"   ($prefixFilter -match 'name=zhang\*' -and $prefixFilter -notmatch '=\*zhang')
Assert-True "工具栏有搜索方式选择"   ($mwXamlSrc -match 'SearchModeBox')
Assert-True "界面支持 LDAP 过滤器"   ($mwXamlSrc -match 'LDAP 过滤器')
Assert-True "列表查询传入搜索方式"   ($mwSrc -match 'SearchObjects\(mode, node\.DistinguishedName, kw, recursive, searchMode')

$loginXamlSrc = Get-Content (Join-Path $uiRoot 'LoginWindow.xaml') -Raw -Encoding UTF8
Assert-True "登录按钮与输入框左右对齐" ($loginXamlSrc -match 'Grid\.Row="5" Grid\.Column="1"' -and $loginXamlSrc -match 'x:Name="LoginBtn"[\s\S]{0,160}Width="Auto"')
$appXamlSrc = Get-Content (Join-Path $uiRoot 'App.xaml') -Raw -Encoding UTF8
Assert-True "表格单元格统一留白"       ($appXamlSrc -match 'TargetType="DataGridCell"' -and $appXamlSrc -match '<Setter Property="Padding" Value="8,2"/>')
$newUserXamlSrc = Get-Content (Join-Path $uiRoot 'Dialogs\NewUserDialog.xaml') -Raw -Encoding UTF8
$newGroupSrc = Get-Content (Join-Path $uiRoot 'Dialogs\NewGroupDialog.cs') -Raw -Encoding UTF8
$uiHelperSrc = Get-Content (Join-Path $uiRoot 'Dialogs\UiHelper.cs') -Raw -Encoding UTF8
Assert-True "新建用户/组表单居中显示" (($newUserXamlSrc -match '<Grid HorizontalAlignment="Center">') -and ($newGroupSrc -match 'Grid form = new Grid[\s\S]{0,180}HorizontalAlignment = HorizontalAlignment\.Center'))
Assert-True "新建表单标签右对齐贴近输入框" (($newUserXamlSrc -match 'Grid\.Column="0" HorizontalAlignment="Right"') -and ($newGroupSrc -match 'HorizontalAlignment = HorizontalAlignment\.Right') -and ($newGroupSrc -match 'Margin = new Thickness\(0, 0, 10, 8\)'))
Assert-True "必填项星号显示为红色"       (($newUserXamlSrc -match '<Run Text="\*" Foreground="#FFD93025"/>') -and ($newGroupSrc -match 'RequiredMarkBrush' -and $newGroupSrc -match 'new Run\("\*"\)'))
Assert-True "输入框内置浅色占位提示"     (([regex]::Matches($newUserXamlSrc, 'ui:UiHelper\.Hint="').Count -ge 8) -and ([regex]::Matches($newGroupSrc, 'UiHelper\.SetHint\(').Count -ge 2) -and ($newUserXamlSrc -match 'Hint="请输入登录名（≤20 个字符）"') -and ($newGroupSrc -match '请输入组登录名（≤20 个字符）'))
Assert-True "占位提示支持文本框与密码框" ($uiHelperSrc -match 'HintProperty' -and $uiHelperSrc -match 'ctrl is TextBox \|\| ctrl is PasswordBox' -and $uiHelperSrc -match 'class HintAdorner')
Assert-True "新建用户/组按钮居中显示"   (($newUserXamlSrc -match 'HorizontalAlignment="Center" Margin="0,10,0,0"') -and ($newGroupSrc -match 'HorizontalAlignment = HorizontalAlignment\.Center'))
Assert-True "新建用户按钮对齐输入列"     ($newUserXamlSrc -match '<StackPanel Grid\.Column="1" Grid\.ColumnSpan="2" Orientation="Horizontal" HorizontalAlignment="Center">' -and $newUserXamlSrc -match 'SharedSizeGroup="NewUserLabel"' -and $newUserXamlSrc -match 'Margin="12" Grid\.IsSharedSizeScope="True"')
Assert-True "新建窗底部按钮间距加大"     (($newUserXamlSrc -match 'Margin="20,0,0,0"') -and ($newGroupSrc -match 'new Thickness\(20, 0, 0, 0\)'))
Assert-True "新建组窗口紧凑无多余留白"   ($newGroupSrc -match 'Width = 400' -and $newGroupSrc -notmatch 'MinHeight = 330' -and $newGroupSrc -match 'Margin = new Thickness\(0, 10, 0, 0\)')
Assert-True "新建组按钮对齐输入框居中"   ($newGroupSrc -match 'Grid\.SetColumn\(buttons, 1\)' -and $newGroupSrc -match 'Grid\.SetRow\(buttons, 5\)' -and $newGroupSrc -match 'Visibility = Visibility\.Collapsed')
Assert-True "按钮统一为圆角强调样式"   ($appXamlSrc -match 'CornerRadius="4"' -and $appXamlSrc -match 'Property="IsDefault" Value="True"' -and $appXamlSrc -match '<Setter Property="Height" Value="30"/>')
Assert-True "重命名同步显示名"         ($adSrc -match 'updateDisplayName' -and $adSrc -match '重命名后同步显示名失败')
Assert-True "重命名提示说明显示名更新" ($mwSrc -match '同时更新显示名' -and $inputDlgSrc -match 'checkText')

# ---------------- 25. 日志与 CI（P2-12 / P2-13 / P2-15） ----------------
Write-Host "`n=== 25. 日志与 CI ===" -ForegroundColor Cyan

# AppLog 功能验证：用环境变量把日志目录指向临时目录，避免污染真实 APPDATA
$logDir = Join-Path $env:TEMP ('adconsole-log-' + [guid]::NewGuid().ToString('N'))
$oldLogDir = $env:ADCONSOLE_LOG_DIR
try {
    $env:ADCONSOLE_LOG_DIR = $logDir
    [ADConsole.Services.AppLog]::Write('测试日志消息', (New-Object System.Exception('boom')))
    $logPath = Join-Path $logDir 'app.log'
    Assert-True "日志文件已写入"   (Test-Path $logPath)
    $logText = if (Test-Path $logPath) { Get-Content $logPath -Raw -Encoding UTF8 } else { '' }
    Assert-True "日志含消息"       ($logText -match '测试日志消息')
    Assert-True "日志含异常信息"   ($logText -match 'boom')
}
finally {
    $env:ADCONSOLE_LOG_DIR = $oldLogDir
    if (Test-Path $logDir) { Remove-Item $logDir -Recurse -Force }
}

# 不允许再出现完全静默的 catch（AppLog 自身写日志失败的 catch 除外）
$emptyCatches = 0
foreach ($f in (Get-ChildItem $uiRoot -Recurse -Include *.cs -File | Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' -and $_.Name -ne 'AppLog.cs' })) {
    $t = Get-Content $f.FullName -Raw -Encoding UTF8
    $emptyCatches += ([regex]::Matches($t, 'catch\s*(\([^)]*\))?\s*\{\s*\}')).Count
}
Assert-Eq "没有完全静默的 catch" 0 $emptyCatches

$appSrc = Get-Content (Join-Path $uiRoot 'App.xaml.cs') -Raw -Encoding UTF8
Assert-True "全局异常写入日志" ($appSrc -match 'DispatcherUnhandledException' -and $appSrc -match 'AppLog\.Write')
Assert-True "菜单栏点击后才展开菜单" ($appXamlSrc -notmatch 'MenuItem_InstantExpand' -and $appXamlSrc -notmatch 'EventSetter Event="MouseEnter"' -and $appSrc -notmatch 'MenuItem_InstantExpand')
Assert-True "帮助菜单可打开日志目录" ($mwXamlSrc -match '打开日志目录')
Assert-True "打开日志目录用资源管理器" ($mwSrc -match 'Menu_OpenLogFolder' -and $mwSrc -match 'explorer\.exe')

$ciPath = Join-Path $repoRoot '.github\workflows\build.yml'
Assert-True "存在 CI 工作流" (Test-Path $ciPath)
$ciSrc = if (Test-Path $ciPath) { Get-Content $ciPath -Raw -Encoding UTF8 } else { '' }
Assert-True "CI 执行构建"   ($ciSrc -match 'build\.cmd')
Assert-True "CI 执行测试"   ($ciSrc -match 'ADConsoleWpf\.Tests\.ps1')

# ---------------- 26. 诊断导出 ----------------
Write-Host "`n=== 26. 诊断导出 ===" -ForegroundColor Cyan

$diagSrc = Get-Content (Join-Path $uiRoot 'Services\DiagnosticsReport.cs') -Raw -Encoding UTF8
Assert-True "存在诊断报告生成器"   ($diagSrc -match 'class DiagnosticsReport')
Assert-True "诊断报告不含密码参数" ($diagSrc -notmatch 'Password')
Assert-True "帮助菜单可导出诊断"   ($mwXamlSrc -match '导出诊断信息')

$tmp = Join-Path $env:TEMP ('diag-' + [guid]::NewGuid().ToString('N') + '.txt')
try {
    Set-Content $tmp @('line1','line2','line3','line4','line5') -Encoding UTF8
    $tail = [ADConsole.Services.DiagnosticsReport]::Tail($tmp, 2)
    Assert-True "日志尾部只取最后 N 行" ($tail -match 'line4' -and $tail -match 'line5' -and $tail -notmatch 'line1')

    $report = [ADConsole.Services.DiagnosticsReport]::Build('example.com','DC=example,DC=com','dc01.example.com','192.0.2.10','user1','只读',2)
    Assert-True "诊断报告含版本"       ($report -match '程序版本')
    Assert-True "诊断报告含连接信息"   ($report -match 'example\.com')
    Assert-True "诊断报告标注日志路径" ($report -match 'app\.log')
}
finally {
    if (Test-Path $tmp) { Remove-Item $tmp -Force }
}

# ---------------- 汇总 ----------------
Write-Host "`n" + ('=' * 60) -ForegroundColor Cyan
$total = $script:Pass + $script:Fail
Write-Host ("通过 {0} / {1}    失败 {2}" -f $script:Pass, $total, $script:Fail) -ForegroundColor Cyan
if ($script:Fail -gt 0) {
    Write-Host "`n失败项：" -ForegroundColor Red
    $script:Failures | ForEach-Object { Write-Host "  - $_" -ForegroundColor Red }
    exit 1
}
Write-Host "`n全部通过。" -ForegroundColor Green
exit 0
