# DuckDNS Client for Windows

一个轻量、无第三方依赖的 Windows 托盘版 DuckDNS 动态域名更新客户端。

## 界面预览

![DuckDNS Client 设置窗口](docs/images/settings-window.png)

## 功能

- 启动后立即更新一次 DNS 记录，之后按设置的间隔自动更新（1–1440 分钟，默认 5 分钟）。
- IPv4 由 DuckDNS 自动识别；检测到 Windows 全局 IPv6 时同时更新 AAAA 记录。
- IPv4、IPv6 分行显示探测地址和明确的更新成功/失败状态。
- 设置窗口和托盘右键菜单均支持“立即更新 DNS”；手动更新会显示进行中状态和完成通知。
- 左键单击托盘图标即可打开设置窗口，右键菜单提供“打开设置…”。
- 首次启动会显示设置窗口并驻留托盘；重复运行 EXE 会激活已有进程的设置窗口。
- 设置窗口始终只有一个，连续双击托盘图标不会创建重复窗口。
- IPv4、IPv6 状态均带更新时间，窗口内保留最近 50 条带时间的运行日志。
- 支持随当前用户登录 Windows 自动启动，无需管理员权限。
- 自动更新遇到网络断开、超时或服务端异常时不弹窗，下个更新周期自动重试；手动更新会明确通知结果。
- 单实例运行，并保留最大约 256 KB 的循环日志。

## 项目结构

```text
src/DuckDNSClient/
├── Application/       托盘生命周期、单实例和进程间唤醒
├── Configuration/     配置文件与开机自启
├── Diagnostics/       本地循环日志
├── Networking/        DuckDNS API、IPv4/IPv6 探测与更新结果
├── Properties/        程序集配置
├── UI/                WinForms 设置窗口
├── Program.cs
└── DuckDNSClient.csproj

tests/DuckDNSClient.Tests/
├── DuckDNSClient.Tests.csproj
└── Program.cs          无第三方测试框架的自动化测试入口
```

## 配置与日志

```text
%LocalAppData%\DuckDNSClient\config.json
%LocalAppData%\DuckDNSClient\DuckDNSClient.log
```

`config.json` 示例：

```json
{
  "Domain": "my-home",
  "Token": "your-duckdns-token",
  "UpdateIntervalMinutes": 5,
  "StartWithWindows": false
}
```

Domain 一般只填写 DuckDNS 子域名，例如 `my-home`，无需添加 `.duckdns.org`。

> Token 会以明文保存在当前用户的本地配置目录中。不要提交或分享自己的配置和 Token 截图。

## 编译环境

- Windows 10 或 Windows 11
- .NET 8 SDK 或更高版本（仅编译电脑需要）

## 一键构建

```powershell
.\build.ps1
```

默认生成自包含的 Windows x64 单文件：

```text
dist\win-x64\DuckDNSClient.exe
```

Windows ARM64：

```powershell
.\build.ps1 -Runtime win-arm64
```

目标电脑不需要安装 .NET、Java、Python 或其他运行环境。

## 下载发行版

预编译的 Windows x64 与 ARM64 程序可从 [GitHub Releases](https://github.com/qwmnerbvqwmn/DuckDNSClientGUI/releases) 下载。

推送符合 `v主版本.次版本.修订版本` 格式的标签会自动测试、构建并发布，例如：

```powershell
git tag v1.0.0
git push origin v1.0.0
```

每个 Release 包含 x64、ARM64 两个 ZIP 文件及 `SHA256SUMS.txt`。

## 开发运行

```powershell
dotnet run --project .\src\DuckDNSClient\DuckDNSClient.csproj
```

## 测试

运行不修改真实 DNS 的测试：

```powershell
dotnet run --project .\tests\DuckDNSClient.Tests\DuckDNSClient.Tests.csproj -c Release
```

在没有全局 IPv6 的 CI 环境中跳过物理网络环境测试：

```powershell
dotnet run --project .\tests\DuckDNSClient.Tests\DuckDNSClient.Tests.csproj -c Release -- --skip-environment-tests
```

使用 `%LocalAppData%` 中的现有配置执行一次真实 DuckDNS IPv4/IPv6 更新：

```powershell
dotnet run --project .\tests\DuckDNSClient.Tests\DuckDNSClient.Tests.csproj -c Release -- --live
```

真实测试不会输出 Token，但会修改配置域名的 DuckDNS 记录。

## 许可证

本项目使用 [MIT License](LICENSE)。
