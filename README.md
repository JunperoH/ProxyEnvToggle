# ProxyEnvToggle

[English](README.en.md)

ProxyEnvToggle 是一个免安装的 Windows 小工具，用来开启和关闭当前用户的代理环境变量。一个常见用法是使用 Antigravity 前让它能读到本机代理地址，用完后移除这些变量，避免后续启动的程序继续尝试连接该端口。

## 给 Antigravity 开启代理

1. 启动本地代理客户端，确认它在 `127.0.0.1:7890` 的混合端口提供 HTTP 和 SOCKS5 服务。实际端口以客户端设置为准。
2. 从 GitHub 下载 [ProxyEnvToggle.exe](https://github.com/JunperoH/ProxyEnvToggle/releases/latest/download/ProxyEnvToggle.exe) 并双击运行，点击 **开启代理**。窗口会显示变量状态和默认端口的监听情况。
3. 从开始菜单重新打开终端，在新终端中启动 Antigravity CLI（命令为 `agy`）。如果使用桌面版，先完全退出，再从开始菜单重新打开。已有终端、应用及其后台进程可能还保留旧变量。
4. 用完后点击 **关闭代理**。如果已有进程仍在使用代理，退出并重新打开该进程。

社区用户曾报告，从 CMD 显式传入 `HTTPS_PROXY` 后，Windows 上的 Antigravity 登录成功。也有用户报告，部分 `agy` 版本的初始化或后续请求会绕过这些变量。实际走向可以在本地代理客户端的连接记录里确认。 [LINUX DO 实测](https://linux.do/t/topic/3250929/21) · [GitHub Issues 讨论](https://github.com/google-antigravity/antigravity-cli/issues/113)

## 工具修改哪些设置

工具只管理当前用户注册表 `HKCU\Environment` 中的四个变量。系统代理、TUN 和代理客户端本身由各自的设置管理。

| 变量 | 无备份时的默认值 | 用途 |
| --- | --- | --- |
| `HTTP_PROXY` | `http://127.0.0.1:7890` | 供支持该变量的客户端发起 HTTP 请求 |
| `HTTPS_PROXY` | `http://127.0.0.1:7890` | 供支持该变量的客户端通过本地 HTTP 代理发起 HTTPS 请求 |
| `ALL_PROXY` | `socks5://127.0.0.1:7890` | 供支持该变量的客户端选择 SOCKS5 代理 |
| `NO_PROXY` | `localhost`、`127.0.0.1`、`::1` 和常见私网地址模式 | 让支持该变量的客户端绕过代理访问相应地址 |

关闭时先备份已设置的值，再移除这四项。开启时优先恢复备份，缺失项使用默认值。备份位于 `%LOCALAPPDATA%\ProxyToggle\state.json`，跟随 Windows 用户账户。端口监听表示有进程占用该端口，实际代理协议及连通性需要另行确认。

## 运行与构建

在装有 .NET Framework 4.x 的 Windows 上运行。EXE 可单独复制使用。仓库包含以下命令行入口。

```powershell
.\commands\ProxyEnvToggle.cmd Status
.\commands\ProxyEnvToggle.cmd On
.\commands\ProxyEnvToggle.cmd Off
.\commands\ProxyEnvToggle.cmd Toggle
```

从仓库根目录在 PowerShell 中编译。

```powershell
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /target:winexe /platform:anycpu /optimize+ /out:ProxyEnvToggle.exe /win32icon:src\ProxyEnvToggle.ico /r:System.dll /r:System.Core.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll src\ProxyEnvToggle.cs
```

主程序源码和图标在 [src](src/)，旧版 PowerShell 脚本、图标生成器和截图工具在 [tools](tools/)。

[MIT 许可证](LICENSE)
