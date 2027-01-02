# 0001: Build the switcher as a C# Windows tray app

- **Date:** 2026-12-26
- **Status:** accepted

## Context

The VS Code extension only works while VS Code is open. Commits and pushes also happen in terminals and other tools, so the active account should be visible, and changeable, from the taskbar at all times. It is used on Windows 11 computers that should not need a runtime installed first.

## Decision

A C# app on .NET Framework 4.8, which is part of Windows 11. WPF draws the menu and the Windows notification area holds the icon. It has no runtime packages. The .NET SDK is needed only to build it.

It lives in `tray/`, beside the extension. Both use the same `constitution.<login>.name` and `constitution.<login>.email` Git settings, so they agree with each other and with the project charter's commit guard.

## Alternatives

- **Electron:** could reuse the TypeScript, but ships a browser of over 100 MB for one small menu.
- **Tauri:** small, but adds Rust and a web view for a program that is mostly native calls.
- **.NET 10:** current, but every computer would need the runtime, or a much larger file.
- **PowerShell script:** nothing to build, but hard to test, and it cannot meet the design.

## Consequences

- One small program to copy, with nothing else to install except Git and GitHub CLI.
- Windows only. macOS or Linux would need a separate app.
- The logic now exists in C# and TypeScript. The extension is to be retired once the tray app has proven itself.
- .NET Framework gets security fixes with Windows but no new features. Revisit this if Windows stops including it.
