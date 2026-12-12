# Discord Tunnel · Beta

[Русский](../README.md) · **English**

Discord Tunnel routes Discord desktop messages and voice calls through your proxy. By default, only Discord uses the tunnel. You can also add **Google Chrome**, **Microsoft Edge**, and the desktop versions of **Codex** and **Antigravity**. Other apps connect directly in selective mode.

**[Download for Windows x64](https://github.com/KLiToRoKK/DiscordTunnel/releases/download/v0.1.0-beta.4/DiscordTunnel-Windows-x64.zip)** · [Beta release notes](https://github.com/KLiToRoKK/DiscordTunnel/releases/tag/v0.1.0-beta.4)

## What changed in Entire PC mode in beta 4

- **Automatic IPv4 fallback.** Before connecting, Discord Tunnel tests IPv4 and IPv6 through your proxy. If IPv4 works and both IPv6 checks fail, the built-in DNS resolver returns only IPv4 addresses for the rest of the session. The app repeats the tests each time you connect.
- **Windows connection check.** Once TUN starts, the app checks the system route and contacts a test site over HTTPS. Separate status messages help distinguish routing problems from DNS or HTTPS failures.
- **Diagnostics for all apps.** After disconnecting, open `%LOCALAPPDATA%\DiscordTunnel\last-session.txt` to see the check result and combined TCP and UDP counts.

TUN still captures IPv6 traffic. Apps with their own secure DNS or cached addresses may still attempt IPv6 connections. Selective mode connects as before.

## Getting started

1. Extract the entire ZIP and run **DiscordTunnel.exe**. Windows will request administrator access to create the virtual network adapter. Select **EN** in the upper right to switch to English.
2. Paste your own VLESS, Hysteria 2, or Hysteria server link. The app checks the connection and displays the exit country if the check succeeds. Windows encrypts the saved link for your user account. Click the trash icon to delete it.
3. Leave **Discord only** selected and click **Enable TUN**. Once the tunnel is active, open Discord and join a voice channel. To use the built-in HTTP proxy as well, quit Discord from the system tray and click **Open Discord**.

![Starting Discord Tunnel with a sample link in the Russian interface](media/startup.gif)

## Add an app to the Discord tunnel

1. Turn off TUN if it is running. With **Discord only** selected, open **Settings → Add to TUN**.
2. Select the app you want to add, for example **Chrome**. The routing button changes to **Discord + Chrome**. The app remembers your selection between launches.
3. Click **Enable TUN**. All Chrome windows, tabs, and profiles now use the same proxy as Discord. Restart Chrome if an existing tab keeps using an earlier connection.

![Selecting Chrome in Settings and confirming the Discord + Chrome route in the Russian interface](media/add-chrome.gif)

You can select several apps at once. **Discord + 2** means two additional apps are selected. Hover over the button to see their names. If an app is missing, launch it and run the scan again.

To return to Discord alone, turn off TUN and clear all checkboxes. **Entire PC** routes all apps through the proxy and disables the app list.

## Beta features

- Automatic detection of Discord, Discord PTB, and Discord Canary. You can also select the executable manually.
- TCP and UDP support, a voice connectivity test, and selective or system-wide routing.
- VLESS over TCP, WebSocket, or gRPC, with TLS and REALITY support. Hysteria 2 with optional Salamander obfuscation and legacy Hysteria are also supported.
- English and Russian interfaces. Closing the window keeps the tunnel running in the system tray.

## Screenshots

| Main window | App selection |
| --- | --- |
| ![Discord Tunnel main window](media/home.png) | ![Settings with Chrome selected](media/settings.png) |

## Requirements and roadmap

You need Windows 10 or 11 x64, .NET Framework 4.8, and your own proxy link. The ZIP includes sing-box 1.14.2. We plan to support more proxy protocols in future releases. Use [GitHub Issues](https://github.com/KLiToRoKK/DiscordTunnel/issues) to request a protocol or report a bug.

[Detailed guide, troubleshooting, and build instructions in Russian](guide.md)
