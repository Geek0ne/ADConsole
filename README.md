# ADConsole · AD 域控管理控制台

![Release](https://img.shields.io/github/v/release/Geek0ne/ADConsole?label=release&color=2D6CDF)
![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078D4)
![.NET](https://img.shields.io/badge/.NET%20Framework-4.8-512BD4)
![License](https://img.shields.io/badge/license-Non--Commercial-orange)
![Tests](https://img.shields.io/badge/tests-419%2F419-brightgreen)

基于 **.NET Framework 4.8 + WPF + System.DirectoryServices（纯 LDAP/ADSI）** 的 Active Directory
桌面管理客户端。无需安装 RSAT，无需 Visual Studio，编译后为单个 `ADConsole.exe`。

> 本项目只维护 WPF 客户端。旧的 PowerShell/WinForms 版本已从仓库移除，
> 如仍需查阅，可在 Git 历史中找回。
>
> 项目主页：<https://geek0ne.github.io/ADConsole/>

## 为什么还要一个 AD 控制台？

微软自带的 ADUC（`dsa.msc`）功能全面，但它依赖 **RSAT**，只能装在 Windows 客户端上，
且与系统版本绑定。ADConsole 的定位是“轻量化的日常运维控制台”：

- **零依赖**：单个 `ADConsole.exe` + .NET Framework 4.8，无需 RSAT、无需安装
- **聚焦高频操作**：快速搜索、用户/组/计算机切换、批量导入、密码到期、登录历史
- **可控的权限门禁**：按选中对象的 ACL 动态判定，OU 委派管理员不会被误判为只读
- **可定制**：审计日志、诊断导出、原始属性编辑器，方便按团队流程扩展
- **补充而非替代**：复杂架构操作仍建议使用 ADUC，本工具负责日常重复劳动

## 目录

- [功能](#功能)
- [下载与发布](#下载与发布)
- [环境要求](#环境要求)
- [构建](#构建)
- [运行](#运行)
- [凭据与安全](#凭据与安全)
- [权限模型](#权限模型)
- [项目结构](#项目结构)
- [测试](#测试)
- [写操作验证清单](#写操作验证清单)
- [已知限制](#已知限制)
- [许可证](#许可证)

## 功能

### 目录浏览

- OU 树：域根、OU、常用内置容器，节点带图标
- 用户 / 组 / 计算机列表：名称列带对象类型图标，状态列高亮禁用与锁定
- 属性面板：DN、状态、部门、职位、邮箱、电话、密码时间、最后登录等
- 关键字搜索、递归查询、包含子容器；支持按完整 DN 或自定义 LDAP 过滤器查询
- 列表按类型切换（用户 / 组 / 计算机），类型图标、工具栏「显示列」下拉勾选（带 √ 标记）、按类型自动隐藏无关列
- 新建用户 / 新建组对话框：表单居中、必填项红色星号、输入框内置浅色占位提示、窗口紧凑、按钮相对输入列居中

### 对象管理

| 类别 | 操作 |
|---|---|
| 用户 | 新建、编辑属性、重置密码、启用 / 禁用、解锁、删除、移动、重命名、复制为新用户 |
| 组 | 新建组、添加 / 移除成员、查看成员（含嵌套）、用户侧移出组 |
| 计算机 | 查看、启用 / 禁用、删除 |
| 通用 | 原始属性编辑器（查看 / 筛选 / 修改 LDAP 属性） |

### 工具

- 域信息与密码策略（域概览、FSMO 角色、全局编录、域控列表、密码/锁定策略、细粒度密码策略 PSO）
- 密码到期提醒、登录历史查询
- CSV 批量导入用户、导出当前列表
- 操作审计日志（`%APPDATA%\ADConsole\audit.log`）
- 诊断导出（环境信息 + 最近日志，不含凭据）

### 权限门禁

- 状态栏显示「域管理员 / 可写（委派）/ 只读」徽标
- 按**当前选中对象**的 ACL 动态判定，OU 级委派可正确识别
- 只读账户的写操作菜单自动禁用
- 所有写操作均由用户主动触发，不做后台静默修改

## 下载与发布

最新版本见 [Releases](https://github.com/Geek0ne/ADConsole/releases)：

- `ADConsole.exe`：直接双击运行
- `ADConsole-v1.x.x-win-x64.zip`：可执行程序 + README + LICENSE

## 环境要求

- Windows 10 / Windows 11（或 Windows Server 2012 及以上）
- **.NET Framework 4.8**（运行必需）
  - Windows 10 1903+ 与 Windows 11 通常已内置；Windows 7 SP1 / 8.1 / 早期 Win10 需单独安装
  - 官方下载：https://dotnet.microsoft.com/download/dotnet-framework/net48
- 已加入目标域，或能通过网络访问域控的 LDAP 端口（389）
- 读操作：普通域账户即可
- 写操作：需要相应 OU 的委派权限或域管理员权限

> 程序为框架依赖发布（单个 `ADConsole.exe`），不打包运行时。
> 若目标机器缺少 .NET Framework 4.8，请先安装上面的官方运行时。

## 构建

项目使用旧式 csproj + Windows 自带的 .NET Framework MSBuild，不需要 Visual Studio。

**方式一：构建脚本**

```bat
ADConsoleWpf\build.cmd
```

或：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\ADConsoleWpf\build.ps1 -Rebuild
```

**方式二：直接调用 MSBuild**

```bat
set MSBUILD=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe
"%MSBUILD%" ADConsoleWpf\ADConsoleWpf.csproj /t:Rebuild /p:Configuration=Release /p:Platform=x64
```

输出：

```
ADConsoleWpf\bin\Release\ADConsole.exe
```

> 修改代码后建议先删除 `ADConsoleWpf\obj` 和 `ADConsoleWpf\bin` 再执行 `Rebuild`。
> 源文件需保存为 **UTF-8 with BOM**（`build.ps1` 会自动补齐），否则中文可能乱码。

## 运行

双击 `ADConsoleWpf\bin\Release\ADConsole.exe`，输入域服务器、用户名、密码登录。

- 域服务器可填：`domain.example.com`、`192.0.2.10` 或 `dc01.domain.example.com`
- 用户名只需登录名，不需要带 `DOMAIN\` 前缀
- 首次登录后可勾选「记住密码」和「自动登录」

## 凭据与安全

| 项目 | 说明 |
|---|---|
| 凭据文件 | `%APPDATA%\ADConsole\credential.dat` |
| 加密方式 | Windows DPAPI，`CurrentUser` 作用域 |
| 明文落盘 | 否；未勾选「记住密码」时密码不保存 |
| 写操作 | 由当前登录的域账户权限决定，界面按权限禁用 |
| 审计日志 | `%APPDATA%\ADConsole\audit.log`，记录账户 / 动作 / 目标 / 结果，不含密码 |
| 日志 | 不记录密码 |

连接时会把域名解析为 IPv4 并固定走同一台域控，避免 LDAP 主机名解析和 DC 自动发现
造成的长时间等待。主窗口先显示，权限、OU 树和对象列表在后台加载。

## 权限模型

权限通过当前账户的 `tokenGroups`（传递组 SID）判定，并按**当前选中对象**的 DACL 判断写权限
（AD 已把父级继承 ACE 合并进子对象）：

| 级别 | 判定依据 | 界面表现 |
|---|---|---|
| 域管理员 | 命中 Domain Admins(-512) / Enterprise Admins(-519) | 绿色「域管理员」徽标 |
| 可写（委派） | 对当前选中对象存在 Allow 写 ACE，且未被 Deny ACE 拒绝 | 橙色「可写（委派）」徽标 |
| 只读 | 以上都不满足 | 灰色「只读」徽标，写操作菜单禁用 |

切换树节点或列表行时会重新判定（结果按 DN 缓存）。因此只对某个 OU 有委派权限的账户，
选中该 OU 时写操作即可用，不再被误判为只读。

## 项目结构

```
.
├─ ADConsoleWpf/
│  ├─ ADConsoleWpf.csproj
│  ├─ App.xaml / App.xaml.cs
│  ├─ LoginWindow.xaml / LoginWindow.xaml.cs
│  ├─ MainWindow.xaml / MainWindow.xaml.cs
│  ├─ Services/
│  │  ├─ AdObject.cs
│  │  ├─ AdService.cs
│  │  ├─ AppLog.cs
│  │  ├─ AuditLog.cs
│  │  ├─ CredentialStore.cs
│  │  ├─ CsvHelper.cs
│  │  ├─ DiagnosticsReport.cs
│  │  ├─ PermissionService.cs
│  │  └─ UiIcons.cs
│  ├─ Dialogs/                 # 新建用户、编辑属性、重置密码、CSV 导入、关于 等对话框
│  ├─ icons/                   # 域 / OU / 容器 / 用户图标
│  ├─ app.ico
│  ├─ build.cmd
│  └─ build.ps1
├─ tests/
│  ├─ ADConsoleWpf.Tests.ps1       # 逻辑层自动化测试
│  └─ ADConsole.Integration.ps1    # 只读集成冒烟（需真实域）
├─ docs/
│  ├─ index.html / styles.css / app.js  # 项目介绍网站（GitHub Pages）
│  ├─ assets/                  # 网站图标与界面截图
│  ├─ ROADMAP.md               # 待办与进度
│  └─ releases/                # 各版本发布说明
├─ .github/workflows/build.yml # CI：构建 + 测试
├─ .editorconfig
├─ .gitattributes
├─ .gitignore
├─ LICENSE
└─ README.md
```

## 测试

先构建，再运行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\ADConsoleWpf.Tests.ps1
```

当前结果：**419 / 419 通过**。测试只加载编译产物做纯逻辑断言，不连接 AD、不执行任何写操作。
若本机已存在真实凭据文件，DPAPI 往返测试会自动跳过，避免覆盖。

## 写操作验证清单

读路径已在真实域验证；写操作尚未在生产域实测。首次投入使用前，请用**测试账号 + 测试 OU**
按下表逐项验证，不要直接在真实用户对象上试。

| # | 操作 | 验证要点 | 预期结果 |
|---|---|---|---|
| 1 | 登录 / 权限判定 | 普通账号与域管理员账号分别登录，看状态栏徽标 | 只读账号显示灰色「只读」且写菜单禁用；管理员显示绿色徽标 |
| 2 | 新建用户 | 在测试 OU 建用户，勾选「必须修改密码」 | 用户出现在测试 OU；`dsa.msc` 中 `pwdLastSet=0`、账号已启用 |
| 3 | 编辑属性 | 改部门 / 职位 / 邮箱 / 电话 / 说明后保存，重开对话框 | 值已持久化；邮箱格式非法时应给出提示 |
| 4 | 重置密码 | 重置为随机强密码与指定密码各一次，用新密码登录 | 新密码可登录，旧密码失效 |
| 5 | 启用 / 禁用 / 解锁 | 对测试账号依次禁用、启用、连续输错密码后解锁 | 状态列同步变化；解锁后 `lockoutTime=0` |
| 6 | 删除用户 | 对测试账号执行删除，输入对象名确认 | 对象从 AD 移除且不可恢复（仅测试对象） |
| 7 | 组管理 | 新建组、添加成员、移除成员、查看嵌套成员 | 成员列表与 `dsa.msc` 一致 |
| 8 | 计算机管理 | 测试计算机启用 / 禁用 / 删除 | 状态同步，操作有二次确认 |
| 9 | CSV 导入 | 用 3–5 行含中文、逗号、引号的 CSV 导入到测试 OU | 逐行结果有成功/失败提示，失败行不中断整批 |
| 10 | CSV 导出 | 导出当前列表后用 Excel 打开 | 中文不乱码，字段顺序与表头一致 |
| 11 | 权限边界 | 用仅对某个测试 OU 委派的账号，操作该 OU 之外的对象 | 越权操作应失败并给出明确错误，不静默成功 |

记录每项的账号、OU、时间与结果，全部通过后再对生产对象操作。

## 已知限制

- **写操作尚未在生产域实测**。读取路径已验证；重置密码、删除、CSV 导入、编辑属性保存等
  请先按上面的验证清单在测试账号 / 测试 OU 上逐项确认。
- 删除操作有输入确认，但不可恢复。
- 组成员查询使用递归方式，超大组（数千成员）可能稍慢。
- 用户选择器单次最多返回 500 条，可用关键字缩小范围。
- 固定使用登录时解析出的单台域控，该域控不可用时需要重新登录。

## 许可证

本项目源码公开、**可免费用于非商业用途**，但不可用于商业用途；
二次开发或再分发（尤其是开源发布）时必须标注来源。详见 [LICENSE](LICENSE)。

| 项目 | 说明 |
|---|---|
| 免费使用 | 允许，限非商业用途 |
| 商业使用 | 需作者书面授权（联系 https://geek0ne.com） |
| 修改 / 再分发 | 允许，须保留许可证并标注来源 |
| 来源标注 | ADConsole by Geek0ne，https://github.com/Geek0ne/ADConsole |

## 路线图与待办

完整清单见 [docs/ROADMAP.md](docs/ROADMAP.md)，近期计划：

- 批量选择操作（批量启用 / 禁用 / 移动 / 删除）
- 计算机账户重置密码与移动
- 回收站查看与还原
- DC 故障切换与重试
- LDAPS 密码设置兼容
- LAPS / 细粒度密码策略
- 代码签名、集成测试、迁移 .NET 8 评估

## 相关文档

- [项目主页](https://geek0ne.github.io/ADConsole/)
- [路线图与待办](docs/ROADMAP.md)
- [发布说明](docs/releases/)
