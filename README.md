<div align="center">

# DiscordProxyStart

**一键为 Discord 桌面端配置局部代理的轻量启动器**

[![Release](https://img.shields.io/github/v/release/aiqinxuancai/DiscordProxyStart?style=flat-square&color=5865F2)](https://github.com/aiqinxuancai/DiscordProxyStart/releases)
[![Downloads](https://img.shields.io/github/downloads/aiqinxuancai/DiscordProxyStart/total?style=flat-square&color=3BA55C)](https://github.com/aiqinxuancai/DiscordProxyStart/releases)
[![Platform](https://img.shields.io/badge/platform-Windows-0078D6?style=flat-square&logo=windows)](https://github.com/aiqinxuancai/DiscordProxyStart/releases)
[![.NET](https://img.shields.io/badge/.NET-9.0-512BD4?style=flat-square&logo=dotnet)](https://dotnet.microsoft.com/)

**简体中文** · [English](README_EN.md)

[下载最新 Release](https://github.com/aiqinxuancai/DiscordProxyStart/releases) · [核心 DLL 项目 discord-proxy](https://github.com/aiqinxuancai/discord-proxy) · [提交 Issue](https://github.com/aiqinxuancai/DiscordProxyStart/issues)

</div>

---

## ✨ 为什么使用 DiscordProxyStart？

本项目基于 [discord-proxy](https://github.com/aiqinxuancai/discord-proxy) 打造，彻底免去手动下载/复制 `version.dll`、手动改写桌面快捷方式以及 Discord 更新后失效的麻烦：

- **零手工折腾**：自动查找已安装的 Discord（支持标准版、Canary 版及绿色便携版），自动检测 `Discord.exe` 的 PE 架构（x64 / x86）并部署对应 `version.dll`。
- **更新期自动护航**：监控 `Discord Updater` 窗口生命周期，版本升级产生新 `app-*` 目录时自动同步 `version.dll`。
- **兼容 Discord `1.0.9273+` 更新器**：自动规范化 `socks://` 为 `socks5://`，并向子进程注入 `ALL_PROXY` / `HTTP_PROXY` / `HTTPS_PROXY` 环境变量，确保新版 Rust 更新器（`updater.node`）同样走指定代理。
- **开箱支持认证代理**：配置含用户名/密码的代理地址时，自动通过内置 `gost` 在本地建立免密中转，无需 Chromium 反复弹窗输入密码。
- **支持语音频道 UDP 加速**：配合最新 [discord-proxy](https://github.com/aiqinxuancai/discord-proxy) 的 `version.dll`，可同时享受 **SOCKS5 UDP ASSOCIATE** 与 **UDP 首包 DPI 前导/诱饵** 双线路语音加速（无需额外全局 TUN）。

---

## 🚀 快速开始

### 1. 下载与解压
前往 [Releases 页面](https://github.com/aiqinxuancai/DiscordProxyStart/releases) 下载最新的 `DiscordProxyStart-win-amd64.zip`，完整解压到**任意目录**（请保持目录内的 `x64/`、`x86/`、`gost.exe` 与 `Config.ini` 完整）。

### 2. 编辑 `Config.ini`
打开解压目录下的 `Config.ini`，填入你的本地代理地址（`[UDP]` 保持默认即可自动生效，通常无需修改）：

```ini
[Config]
# 代理地址，支持 http / socks / socks5 及带账号密码认证格式
Proxy=socks5://127.0.0.1:10808

# 可选：手动指定 Discord 根目录（包含 Update.exe 和 app-1.0.xxxx 的那一层，不要填到 app-1.0.xxxx）
#Path=C:\Users\YourName\AppData\Local\Discord

[UDP]
# 语音频道加速模式：auto（默认）/ socks5 / dpi / off
Mode=auto
# 内置首包诱饵数量（0~8，默认 1）
DecoyCount=1
# 可选：自定义二进制前导包（放同目录 udp_payload.bin 也会自动识别）
#PayloadFile=udp_payload.bin
```

### 3. 启动 Discord
直接双击运行 `DiscordProxyStart.exe` 即可通过指定代理启动 Discord。

---

## ⚙️ 配置说明

### `Config.ini` 参数一览

| 配置节 | 键名 | 默认值 | 说明 |
| :--- | :--- | :---: | :--- |
| `[Config]` | `Proxy` | *(必填)* | 代理地址，支持 `http://`、`socks://`、`socks5://` 及 `user:password@` 认证 |
| `[Config]` | `Path` | 自动探测 | 可选，填写包含 `Update.exe` 和 `app-1.0.xxxx\` 文件夹的**那一层根目录**（✅ `...\AppData\Local\Discord`；❌ 不要填到 `app-1.0.xxxx` 子目录或 `.exe` 文件路径） |
| `[UDP]` | `Mode` | `auto` | 语音 UDP 加速模式，见下方说明 |
| `[UDP]` | `DecoyCount` | `1` | 线路 1 生效时，每次新语音连接前发送的内置伪装包数量（`0`~`8`，填 `0` 关闭） |
| `[UDP]` | `PayloadFile` | 同目录 `udp_payload.bin` | 可选，自定义二进制前导包路径（≤1200 字节），直接放同目录 `udp_payload.bin` 即可自动同步 |

**`[UDP] Mode` 四种模式怎么选？**

- **`auto`（默认，推荐）**：配 `socks5://` 时优先走 **SOCKS5 UDP 代理**，节点不支持 UDP 或使用 `http://` 代理时自动切换为 **UDP 首包防干扰（DPI）**，开箱即用。
- **`socks5`**：只尝试 **SOCKS5 UDP 代理**，失败后直接直连，不发送伪装包。
- **`dpi`**：不走代理转发语音，强制直连并发送前导/诱饵包（适合只想绕过语音 UDP 干扰的场景）。
- **`off`**：彻底关闭语音 UDP 接管（下次启动 Discord 时生效）。

> **同步与优先级说明**：启动时 `DiscordProxyStart` 会自动把 `[UDP]` 配置与托管前导包（`dps_udp_payload.bin`）同步到 Discord 的 `app-*` 目录（与 `version.dll` 同级），覆盖所有浏览器/语音子进程且保留原有其它配置键。若系统环境中手动设置了 `DISCORD_PROXY_UDP_*` 环境变量，其优先级高于 `Config.ini`；未配置 `PayloadFile` 且未在启动器目录放置 `udp_payload.bin` 时，若用户在 `app-*` 目录手动放置过 `udp_payload.bin`，`version.dll` 仍会自动发现它。

<details>
<summary><b>什么是自定义二进制前导包（<code>udp_payload.bin</code>）？怎么写？</b></summary>

- **这是什么**：当语音频道不走 SOCKS5 UDP（例如使用 HTTP 代理或 `Mode=dpi`）时，直连的第一个语音握手包可能被网络 DPI 识别并限速/丢包。`udp_payload.bin` 是一份**原始二进制字节文件**，每次建立新的语音连接时，程序会先把里面的字节原样发给语音服务器，再发真正的握手包，用来规避首包特征识别（服务端会安全忽略该前导包）。
- **需要自己写吗**：**一般不需要**。默认 `DecoyCount=1` 已自带随机伪装包；只有当你想自定义特定字节序列（或使用已有抓包/测试有效的 UDP 载荷文件）时才需要放它。
- **文件要求**：保存为**原始二进制字节**（不要把十六进制文本直接写进文件），建议 **32 ~ 512 字节**，上限 **1200 字节**（超出自动截断）。
- **怎么生成（任选一种）**：
  1. **直接复用现成样本**：将 Wireshark 导出的原始 UDP Payload（Raw bytes）保存为 `udp_payload.bin`。
  2. **PowerShell 一行生成 64 字节随机二进制文件**：
     ```powershell
     $b = New-Object byte[] 64; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b); [IO.File]::WriteAllBytes("udp_payload.bin", $b)
     ```
  3. **PowerShell 按指定十六进制字节生成**（或使用 HxD / VS Code Hex Editor 编辑）：
     ```powershell
     [IO.File]::WriteAllBytes("udp_payload.bin", [byte[]](0xC0,0x01,0x02,0x03,0x04,0x05,0x06,0x07,0x08,0x09,0x0A,0x0B,0x0C,0x0D,0x0E,0x0F))
     ```
- **怎么生效**：把 `udp_payload.bin` 直接放到 `DiscordProxyStart.exe` 同目录即可自动识别并同步（也可通过 `PayloadFile=` 指定自定义路径）；如果只想发这个文件、不想额外再发内置诱饵包，把 `DecoyCount=0` 即可。

</details>

### 支持的代理地址格式

```text
http://127.0.0.1:10808
http://user:password@127.0.0.1:10808
socks://127.0.0.1:10808
socks5://127.0.0.1:10808
socks5://user:password@127.0.0.1:10808
```

> **提示**：对于不带认证的代理，推荐优先填写 `socks5://127.0.0.1:<端口>`（配合支持 UDP 转发的代理客户端可获得最佳语音连接体验）。带认证的代理会由 `gost` 自动转换为本地免密 HTTP 代理使用。

---

## 🎙️ 语音频道加速（配合新版 `version.dll`）

当目录中的 `x64/version.dll` / `x86/version.dll` 为支持 UDP 双线路的 [discord-proxy](https://github.com/aiqinxuancai/discord-proxy) 版本时，默认 `Mode=auto` 开箱即用：

- **免密 `socks5://` 代理**：优先走 **SOCKS5 UDP**，节点不支持 UDP 时自动回退 **DPI 首包防干扰**；
- **`http://` 或带密码的认证代理**（经 `gost` 本地转为 HTTP）：自动启用 **DPI 首包防干扰**；
- 如需自定义前导包，直接把 `udp_payload.bin` 放到 `DiscordProxyStart.exe` 同目录（或在 `Config.ini` `[UDP]` 中配置）即可自动同步生效。更多底层细节详见 [discord-proxy 说明文档](https://github.com/aiqinxuancai/discord-proxy#readme)。

---

## 🔄 设置开机自启动

1. 按下 `Win + R`，输入 `shell:startup` 并回车打开系统“启动”文件夹；
2. 按住 `Alt` 键将 `DiscordProxyStart.exe` 拖入该目录创建快捷方式即可。

---

## ❓ 常见问题

<details>
<summary><b>1. 提示找不到 Discord 安装目录？</b></summary>

可在 `Config.ini` 的 `[Config]` 下手动添加 `Path=` 指向包含 `Update.exe` 和 `app-1.0.xxxx` 文件夹的**那一层根目录**（例如 `C:\Users\<用户名>\AppData\Local\Discord`，注意**不要**填到 `app-1.0.xxxx` 子目录或 `Discord.exe` 文件本身）。

</details>

<details>
<summary><b>2. 启动后卡在更新界面或提示无法连接？</b></summary>

- 确认本地代理软件已正常运行且端口与 `Config.ini` 一致；
- 确认分流规则未将 `discord.com`、`updates.discord.com`、`discordapp.net` 设为直连或拦截；
- 若开启了 Windows 系统代理且指向其它无效端口，请检查系统代理配置或升级至最新版 `version.dll`。

</details>

<details>
<summary><b>3. 语音频道一直「RTC 连接中」或延迟飙红？</b></summary>

- 建议在 `Config.ini` 中使用 `socks5://127.0.0.1:<端口>` 并在代理软件中开启 **UDP 转发**；
- 确认 `x64/version.dll` 已同步至包含 UDP 双线路支持的版本，或参考 [discord-proxy](https://github.com/aiqinxuancai/discord-proxy) 配置 `udp_payload.bin`。

</details>

---

## 🔗 相关项目

- **[discord-proxy](https://github.com/aiqinxuancai/discord-proxy)** — 核心 `version.dll` 局部代理与语音 UDP 双线路实现
- **[gost](https://github.com/ginuerzh/gost)** — 用于带账号密码代理的本地免密转发
