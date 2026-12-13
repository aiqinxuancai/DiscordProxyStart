<div align="center">

# DiscordProxyStart

**A lightweight one-click launcher that starts desktop Discord through a dedicated proxy — no global VPN or system proxy required.**

[![Release](https://img.shields.io/github/v/release/aiqinxuancai/DiscordProxyStart?style=flat-square&color=5865F2)](https://github.com/aiqinxuancai/DiscordProxyStart/releases)
[![Downloads](https://img.shields.io/github/downloads/aiqinxuancai/DiscordProxyStart/total?style=flat-square&color=3BA55C)](https://github.com/aiqinxuancai/DiscordProxyStart/releases)
[![Platform](https://img.shields.io/badge/platform-Windows-0078D6?style=flat-square&logo=windows)](https://github.com/aiqinxuancai/DiscordProxyStart/releases)
[![.NET](https://img.shields.io/badge/.NET-9.0-512BD4?style=flat-square&logo=dotnet)](https://dotnet.microsoft.com/)

[简体中文](README.md) · **English**

[Download Latest Release](https://github.com/aiqinxuancai/DiscordProxyStart/releases) · [Core DLL: discord-proxy](https://github.com/aiqinxuancai/discord-proxy) · [Report an Issue](https://github.com/aiqinxuancai/DiscordProxyStart/issues)

</div>

---

## ✨ Key Features

Powered by [discord-proxy](https://github.com/aiqinxuancai/discord-proxy), `DiscordProxyStart` eliminates manual `version.dll` copying and shortcut editing:

- **Zero Manual Setup**: Automatically locates Discord (Standard, Canary, or Portable), inspects `Discord.exe` PE architecture (`x64` / `x86`), and deploys the matching `version.dll`.
- **Update-Resilient Sync**: Watches the `Discord Updater` window and keeps `version.dll` synchronized whenever Discord creates a new `app-*` version directory.
- **Discord `1.0.9273+` Updater Compatible**: Normalizes `socks://` to `socks5://` and injects `ALL_PROXY` / `HTTP_PROXY` / `HTTPS_PROXY` into child processes so the Rust-based `updater.node` routes reliably through your configured proxy.
- **Authenticated Proxy Support**: Automatically spins up a local `gost` forwarder whenever your proxy URL contains `user:password` credentials, avoiding repeated Chromium auth prompts.
- **Voice UDP Acceleration Ready**: Works seamlessly with the dual-route UDP engine in the latest [discord-proxy](https://github.com/aiqinxuancai/discord-proxy) `version.dll` (**SOCKS5 UDP ASSOCIATE** with automatic **UDP DPI preamble/decoy** fallback).

---

## 🚀 Getting Started

### 1. Download & Extract
Grab the latest `DiscordProxyStart-win-amd64.zip` from the [Releases page](https://github.com/aiqinxuancai/DiscordProxyStart/releases) and extract the entire archive to **any directory** (keep `x64/`, `x86/`, `gost.exe`, and `Config.ini` together).

### 2. Configure `Config.ini`
Open `Config.ini` in the extracted folder and set your proxy address (`[UDP]` defaults to `auto` and works out of the box):

```ini
[Config]
# Proxy URL supporting http / socks / socks5 (with optional user:password auth)
Proxy=socks5://127.0.0.1:10808

# Optional: Discord root folder containing Update.exe and app-1.0.xxxx (do NOT point to app-1.0.xxxx or an .exe file)
#Path=C:\Users\YourName\AppData\Local\Discord

[UDP]
# Voice UDP mode: auto (default) / socks5 / dpi / off
Mode=auto
# Built-in decoy packets per new voice flow (0..8, default 1)
DecoyCount=1
# Optional: custom binary preamble file (udp_payload.bin next to the launcher is auto-detected)
#PayloadFile=udp_payload.bin
```

### 3. Launch Discord
Double-click `DiscordProxyStart.exe` to start Discord through your configured proxy.

---

## ⚙️ Configuration Reference

### `Config.ini` Options

| Section | Key | Default | Description |
| :--- | :--- | :---: | :--- |
| `[Config]` | `Proxy` | *(required)* | Proxy endpoint (`http://`, `socks://`, `socks5://`, with optional `user:password@`) |
| `[Config]` | `Path` | Auto-detect | Optional. The **parent install folder** that directly contains `Update.exe` and `app-1.0.xxxx\` (✅ `...\AppData\Local\Discord`; ❌ do **not** point to the inner `app-1.0.xxxx` subfolder or `.exe` file) |
| `[UDP]` | `Mode` | `auto` | Voice UDP routing mode (see below) |
| `[UDP]` | `DecoyCount` | `1` | Built-in decoy packets sent before a new direct voice flow (`0`–`8`; `0` disables decoys) |
| `[UDP]` | `PayloadFile` | `udp_payload.bin` | Optional custom binary preamble file (≤ 1200 bytes); auto-synced if `udp_payload.bin` is placed next to the launcher |

**Choosing `[UDP] Mode`:**

- **`auto` (default, recommended)**: Uses **SOCKS5 UDP** when a `socks5://` proxy is configured and supports UDP; automatically falls back to **UDP DPI preamble/decoy** if the proxy is HTTP or rejects UDP.
- **`socks5`**: Uses **SOCKS5 UDP** only (falls back to plain direct UDP without decoys on failure).
- **`dpi`**: Always sends voice UDP directly with DPI preamble/decoy packets (bypasses SOCKS5 UDP relay).
- **`off`**: Completely disables voice UDP hooks (applied on next Discord launch).

> **Multi-process sync & precedence**: `DiscordProxyStart` automatically syncs `[UDP]` settings and any managed preamble (`dps_udp_payload.bin`) into Discord's `app-*` folder next to `version.dll`, ensuring all Electron/Renderer/voice processes read the same config while preserving unrelated existing keys. Note that OS-level `DISCORD_PROXY_UDP_*` environment variables (if manually set) take precedence over `Config.ini`, and if no launcher payload is configured, `version.dll` still auto-discovers a manually placed `app-*\udp_payload.bin`.

<details>
<summary><b>What is a custom binary preamble file (<code>udp_payload.bin</code>), and how do I create one?</b></summary>

- **What it is**: When voice traffic goes direct (`Mode=dpi`, or `auto` falling back from HTTP / non-UDP proxies), the initial Discord voice handshake packet (IP Discovery / STUN) can be fingerprinted and throttled by DPI middleboxes. `udp_payload.bin` is a **raw binary file** whose bytes are transmitted right before the real handshake on every new voice UDP flow (or after 60 s idle) to disrupt first-packet fingerprinting, while the Discord voice server safely ignores the unrecognized bytes.
- **Do I need one?**: **Usually no.** Built-in decoy generation (`DecoyCount=1`) works out of the box. You only need `udp_payload.bin` if you want to send a specific custom byte sequence or a known-working UDP payload capture.
- **Format rules**: Must contain **raw bytes** (not ASCII hex text), recommended **32–512 bytes**, capped at **1200 bytes** to avoid IP fragmentation.
- **How to create one**:
  1. **Use an existing capture**: Export raw UDP payload bytes from Wireshark and save as `udp_payload.bin`.
  2. **Generate 64 random bytes in PowerShell**:
     ```powershell
     $b = New-Object byte[] 64; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b); [IO.File]::WriteAllBytes("udp_payload.bin", $b)
     ```
  3. **Write specific hex bytes in PowerShell** (or edit with HxD / VS Code Hex Editor):
     ```powershell
     [IO.File]::WriteAllBytes("udp_payload.bin", [byte[]](0xC0,0x01,0x02,0x03,0x04,0x05,0x06,0x07,0x08,0x09,0x0A,0x0B,0x0C,0x0D,0x0E,0x0F))
     ```
- **How to use**: Drop `udp_payload.bin` next to `DiscordProxyStart.exe` (or point `PayloadFile=` to it). Set `DecoyCount=0` if you want to send only your custom preamble without extra built-in decoys.

</details>

### Supported Proxy URL Formats

```text
http://127.0.0.1:10808
http://user:password@127.0.0.1:10808
socks://127.0.0.1:10808
socks5://127.0.0.1:10808
socks5://user:password@127.0.0.1:10808
```

> **Tip**: For proxies without authentication, `socks5://127.0.0.1:<port>` is recommended when your proxy client supports UDP forwarding, as it unlocks native SOCKS5 UDP voice routing. Authenticated proxies are automatically bridged locally to a password-free HTTP endpoint via `gost`.

---

## 🎙️ Voice Channel UDP Acceleration

When paired with a UDP-capable build of [discord-proxy](https://github.com/aiqinxuancai/discord-proxy) `version.dll`, default `Mode=auto` works automatically:

- **Unauthenticated `socks5://` proxies**: Routes voice UDP over **SOCKS5 UDP ASSOCIATE**, falling back to **DPI preamble/decoy** if the server does not support UDP.
- **`http://` or `gost`-bridged authenticated proxies**: Automatically uses **DPI preamble/decoy** to mitigate voice connection stalls and high-ping spikes.
- To use a custom preamble payload, simply place `udp_payload.bin` next to `DiscordProxyStart.exe` (or configure `[UDP]` in `Config.ini`). See [discord-proxy](https://github.com/aiqinxuancai/discord-proxy) for advanced details.

---

## 🔄 Auto-Start with Windows

1. Press `Win + R`, type `shell:startup`, and press Enter to open the Windows Startup folder.
2. Hold `Alt` and drag `DiscordProxyStart.exe` into that folder to create a shortcut.

---

## ❓ Troubleshooting

<details>
<summary><b>1. Discord installation directory not found?</b></summary>

Add `Path=C:\Users\<YourName>\AppData\Local\Discord` under `[Config]` in `Config.ini`, pointing to the **root folder** that directly contains `Update.exe` and `app-1.0.xxxx\` (do **not** point to `app-1.0.xxxx` or `Discord.exe`).

</details>

<details>
<summary><b>2. Stuck on "Checking for updates" or unable to connect?</b></summary>

- Verify that your local proxy client is running and listening on the port configured in `Config.ini`.
- Make sure rule-based clients (Clash / Mihomo / v2rayN, etc.) route `discord.com`, `updates.discord.com`, and `discordapp.net` through the proxy.

</details>

<details>
<summary><b>3. Voice channel stuck on "RTC Connecting" or 5000ms ping?</b></summary>

- Prefer `socks5://127.0.0.1:<port>` in `Config.ini` with **UDP forwarding enabled** in your proxy client.
- Ensure `x64/version.dll` includes the dual-route UDP engine from [discord-proxy](https://github.com/aiqinxuancai/discord-proxy) (or configure a custom `udp_payload.bin`).

</details>

---

## 🔗 Related Projects

- **[discord-proxy](https://github.com/aiqinxuancai/discord-proxy)** — Core `version.dll` per-app proxy & dual-route voice UDP engine
- **[gost](https://github.com/ginuerzh/gost)** — Local credential-stripping forwarder for authenticated proxies
