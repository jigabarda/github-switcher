# GitHub Account Switcher

Shows which GitHub account is in use in the Windows taskbar, and switches it in one click. A switch changes GitHub CLI, the login used by `git push`, and the name and email in your commits.

There are two versions: the **tray app**, described first, and the older [VS Code extension](#vs-code-extension). Both share the same settings, so you can use either.

## Tray app

### Requirements

- Windows 11
- [Git](https://git-scm.com/download/win) and [GitHub CLI](https://cli.github.com/)

The app uses GitHub CLI's stored sign-in and never reads or displays tokens. It downloads public profile pictures from GitHub once a day and keeps them in `%LOCALAPPDATA%\GitHubAccountSwitcher`.

### Install

With the [.NET SDK](https://dotnet.microsoft.com/download) installed, run this in PowerShell from this folder. Quit the app first if it is already running.

```powershell
dotnet build tray/Switcher -c Release
$to = "$env:LOCALAPPDATA\Programs\GitHub Account Switcher"
New-Item -ItemType Directory -Force $to | Out-Null
Copy-Item tray/Switcher/bin/Release/net48/GitHubAccountSwitcher.exe* $to
& "$to\GitHubAccountSwitcher.exe"
```

To use it on another computer, copy that folder. The .NET SDK is only needed to build.

Windows puts new icons behind the **^** arrow. Drag the icon to the taskbar once to keep it in view.

### Use

- The icon is the active account's GitHub profile picture, in a ring of that account's own color. Until the picture loads, it is the account's initial. If two accounts share an initial, the second uses the first letter that differs.
- Click it and choose an account to switch.
- An icon split in two colors with an exclamation mark means commits would be recorded as someone else. Click it to see why and fix it.
- **Add an account** signs in through your browser with a one-time code, then switches to that account.
- **Start with Windows** opens the app when you sign in to Windows. It is off until you turn it on.
- **Commit name and email** sets the identity for the active account. Until you do, commits use the account's GitHub noreply address, which keeps your real email private.

### Check your projects too

Tell the app which folder holds your projects, and it also warns when one of them has its own, different identity:

```sh
git config --global constitution.apps "C:/path/to/apps"
```

A switch never changes a project's own identity. For each one reported, choose to follow the active account or to keep it this way.

### Test

```sh
dotnet build tray/Switcher.Tests -c Release
tray/Switcher.Tests/bin/Release/net48/Switcher.Tests.exe
```

Set `TESTINGPLATFORM_TELEMETRY_OPTOUT=1` to stop the test runner sending usage data to Microsoft. Set `SWITCHER_PICTURES` to a folder to save a picture of every menu state.

The design is described in [DESIGN.md](DESIGN.md), and the choice of technology in [docs/decisions](docs/decisions/0001-windows-tray-app.md).

## VS Code extension

Switches GitHub accounts from the status bar.

### Requirements

- [GitHub CLI](https://cli.github.com/) installed. On Windows, the extension also checks the standard installation folder.
- At least one GitHub.com account authenticated with `gh auth login`.

The extension uses GitHub CLI's stored authentication and never reads or displays authentication tokens.

### Use

- Click `@username` in the bottom status bar and choose an account.
- Choose **Add another account** to sign in to one more. Then choose it from the same menu.
- Run **GitHub Accounts: Set Commit Name and Email** from the Command Palette to change the identity for the active account. Until you do, commits use the account's GitHub noreply address, which keeps your real email private.
- A warning color in the status bar means the open repository would commit as someone else. Click it and choose an account to fix it.

### What a switch changes

| Setting | Effect |
| --- | --- |
| GitHub CLI | The active account for `gh` |
| `git push` and `git pull` | Uses the active GitHub CLI account for github.com over HTTPS |
| Default commit identity | `user.name` and `user.email` in the global Git config |
| Open repositories | Updated only if they already have their own identity |

If a step fails, the previous commit identity is restored. Identities are saved in the global Git config as `constitution.<login>.name` and `constitution.<login>.email`, which the constitution's commit guard also reads.

It does not change SSH remotes, the browser, or VS Code's own GitHub and Copilot sign-in. Repositories that are not open and have their own identity keep it.

### Build

```sh
npm install
npm test
npx @vscode/vsce package
```

Install the result with:

```sh
code --install-extension github-account-switcher-0.1.0.vsix
```

To try it locally, open this folder in VS Code, press F5 to launch an Extension Development Host, then use the status bar item there.
