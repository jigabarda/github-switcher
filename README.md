# GitHub Account Switcher

A VS Code extension that switches GitHub accounts from the status bar. One click changes GitHub CLI, the login used by `git push`, and the name and email in your commits.

## Requirements

- [GitHub CLI](https://cli.github.com/) installed. On Windows, the extension also checks the standard installation folder.
- At least one GitHub.com account authenticated with `gh auth login`.

The extension uses GitHub CLI's stored authentication and never reads or displays authentication tokens.

## Use

- Click `@username` in the bottom status bar and choose an account.
- Choose **Add another account** to sign in to one more. Then choose it from the same menu.
- Run **GitHub Accounts: Set Commit Name and Email** from the Command Palette to change the identity for the active account. Until you do, commits use the account's GitHub noreply address, which keeps your real email private.
- A warning color in the status bar means the open repository would commit as someone else. Click it and choose an account to fix it.

## What a switch changes

| Setting | Effect |
| --- | --- |
| GitHub CLI | The active account for `gh` |
| `git push` and `git pull` | Uses the active GitHub CLI account for github.com over HTTPS |
| Default commit identity | `user.name` and `user.email` in the global Git config |
| Open repositories | Updated only if they already have their own identity |

If a step fails, the previous commit identity is restored. Identities are saved in the global Git config as `constitution.<login>.name` and `constitution.<login>.email`, which the constitution's commit guard also reads.

It does not change SSH remotes, the browser, or VS Code's own GitHub and Copilot sign-in. Repositories that are not open and have their own identity keep it.

## Build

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
