# ProxyEnvToggle

[简体中文](README.md)

ProxyEnvToggle is a portable Windows utility that turns proxy environment variables on and off for the current user. A common use is to make a local proxy available to Antigravity, then remove the variables so programs launched later stop trying to reach that port.

## Using it with Antigravity

1. Start your local proxy client and confirm that its mixed port at `127.0.0.1:7890` accepts both HTTP and SOCKS5. Check your client settings for the actual port.
2. Download and open [ProxyEnvToggle.exe](https://github.com/JunperoH/ProxyEnvToggle/releases/latest/download/ProxyEnvToggle.exe), then click **开启代理** (Enable proxy). The window shows the variable status and whether the default port is listening.
3. Open a fresh terminal from the Start menu and run `agy` to launch the Antigravity CLI. For the desktop app, exit it fully and reopen it from the Start menu. Open terminals, applications, and their background processes may still have the old environment.
4. Click **关闭代理** (Disable proxy) when finished. If a running process still uses the proxy, close and reopen it.

A Windows user reported that passing `HTTPS_PROXY` explicitly from Command Prompt let them sign in to Antigravity. Other users reported versions of `agy` that bypassed these variables for some requests. Check your local proxy client's connection log to confirm where requests are going. [LINUX DO report](https://linux.do/t/topic/3250929/21) · [GitHub Issues discussion](https://github.com/google-antigravity/antigravity-cli/issues/113)

## Which settings it changes

The tool manages four values under `HKCU\Environment`. Windows system proxy settings, TUN mode, and the proxy client are configured separately.

| Variable | Default without a backup | Purpose |
| --- | --- | --- |
| `HTTP_PROXY` | `http://127.0.0.1:7890` | HTTP requests from clients that read this variable |
| `HTTPS_PROXY` | `http://127.0.0.1:7890` | HTTPS requests through the local HTTP proxy for clients that read this variable |
| `ALL_PROXY` | `socks5://127.0.0.1:7890` | SOCKS5 proxy for clients that read this variable |
| `NO_PROXY` | `localhost`, `127.0.0.1`, `::1`, and common private-network patterns | Hosts that compatible clients can reach without the proxy |

Disabling saves the existing values before removing them. Enabling restores saved values and fills missing entries from the defaults. The backup stays with the Windows user under `%LOCALAPPDATA%\ProxyToggle\state.json`. A listening port confirms that a process is listening. Protocol support and end-to-end connectivity are separate checks.

## Running and building

Run on Windows with .NET Framework 4.x. You can copy the EXE on its own. The repository includes the following command-line entry points.

```powershell
.\commands\ProxyEnvToggle.cmd Status
.\commands\ProxyEnvToggle.cmd On
.\commands\ProxyEnvToggle.cmd Off
.\commands\ProxyEnvToggle.cmd Toggle
```

Build from the repository root in PowerShell.

```powershell
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /target:winexe /platform:anycpu /optimize+ /out:ProxyEnvToggle.exe /win32icon:src\ProxyEnvToggle.ico /r:System.dll /r:System.Core.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll src\ProxyEnvToggle.cs
```

The application source and icon are in [src](src/). The older PowerShell version, icon generator, and screenshot utility are in [tools](tools/).

[MIT License](LICENSE)
