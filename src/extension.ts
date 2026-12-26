import * as vscode from 'vscode';
import { execFile } from 'node:child_process';
import { existsSync } from 'node:fs';
import { join } from 'node:path';
import { promisify } from 'node:util';
import { getEffectiveEmail, getIdentity, Runner, saveIdentity, switchEverything } from './accounts';

const execFileAsync = promisify(execFile);

interface GhAccount {
    login: string;
    active: boolean;
}

interface GhStatus {
    hosts: Record<string, GhAccount[]>;
}

function getGhExecutable(): string {
    if (process.platform === 'win32') {
        const programFiles = process.env.ProgramW6432 ?? process.env.ProgramFiles ?? 'C:\\Program Files';
        const installedPath = join(programFiles, 'GitHub CLI', 'gh.exe');
        if (existsSync(installedPath)) {
            return installedPath;
        }
    }
    return 'gh';
}

async function execute(file: string, args: string[], cwd?: string): Promise<string> {
    const { stdout } = await execFileAsync(file, args, {
        cwd,
        timeout: 15_000,
        windowsHide: true,
        maxBuffer: 1024 * 1024
    });
    return stdout.trim();
}

const run: Runner = {
    git: (args, cwd) => execute('git', args, cwd),
    gh: (args) => execute(getGhExecutable(), args)
};

function messageOf(error: unknown): string {
    return error instanceof Error ? error.message : String(error);
}

async function getAccounts(): Promise<GhAccount[]> {
    const output = await run.gh(['auth', 'status', '--hostname', 'github.com', '--json', 'hosts']);
    return (JSON.parse(output) as GhStatus).hosts['github.com'] ?? [];
}

/** The Git repositories that contain the open workspace folders. */
async function getOpenRepositories(): Promise<string[]> {
    const roots = new Set<string>();
    for (const folder of vscode.workspace.workspaceFolders ?? []) {
        if (folder.uri.scheme !== 'file') {
            continue;
        }
        try {
            roots.add(await run.git(['rev-parse', '--show-toplevel'], folder.uri.fsPath));
        } catch {
            // Not a Git repository.
        }
    }
    return [...roots];
}

export function activate(context: vscode.ExtensionContext): void {
    const statusBar = vscode.window.createStatusBarItem(vscode.StatusBarAlignment.Left, 1000);
    statusBar.command = 'github-account-switcher.switchAccount';
    statusBar.text = '$(github) GitHub';
    statusBar.show();
    context.subscriptions.push(statusBar);

    const refresh = async (showErrors: boolean): Promise<void> => {
        try {
            const active = (await getAccounts()).find((account) => account.active);
            statusBar.backgroundColor = undefined;
            if (!active) {
                statusBar.text = '$(github) Sign in';
                statusBar.tooltip = 'No GitHub.com account found. Click to sign in.';
                return;
            }

            const expected = (await getIdentity(run, active.login)).email.toLowerCase();
            const repos = await getOpenRepositories();
            const emails = await Promise.all((repos.length ? repos : [undefined])
                .map((repo) => getEffectiveEmail(run, repo)));
            const matches = emails.every((email) => email?.toLowerCase() === expected);

            statusBar.text = `$(${matches ? 'github' : 'warning'}) @${active.login}`;
            statusBar.tooltip = matches
                ? `GitHub CLI, git push, and commits use @${active.login}. Click to switch.`
                : `GitHub CLI uses @${active.login}, but commits here use another identity. Click and choose an account to fix it.`;
            if (!matches) {
                statusBar.backgroundColor = new vscode.ThemeColor('statusBarItem.warningBackground');
            }
        } catch (error) {
            statusBar.text = '$(github) Sign in';
            statusBar.tooltip = 'GitHub CLI is not available or no account is signed in. Click to set up.';
            if (showErrors) {
                void vscode.window.showErrorMessage(`Could not read GitHub accounts: ${messageOf(error)}`);
            }
        }
    };

    const addAccount = (): void => {
        const terminal = vscode.window.createTerminal({ name: 'GitHub account login' });
        terminal.show();
        const call = process.platform === 'win32' && /powershell|pwsh/i.test(vscode.env.shell) ? '& ' : '';
        terminal.sendText(`${call}"${getGhExecutable()}" auth login --hostname github.com --git-protocol https --web`);
    };

    const switchAccount = async (): Promise<void> => {
        try {
            const accounts = await getAccounts();
            const selected = await vscode.window.showQuickPick(
                [
                    ...accounts.map((account) => ({
                        label: `$(github) ${account.login}`,
                        description: account.active ? 'Active account' : undefined,
                        login: account.login as string | undefined
                    })),
                    { label: '$(add) Add another account', description: 'Sign in with GitHub CLI', login: undefined }
                ],
                { placeHolder: 'Use this account for GitHub CLI, git push, and commits' }
            );
            if (!selected) {
                return;
            }
            if (!selected.login) {
                addAccount();
                return;
            }

            const identity = await switchEverything(run, selected.login, await getOpenRepositories());
            void vscode.window.showInformationMessage(
                `Now using @${selected.login} for GitHub CLI, git push, and commits (${identity.email}).`
            );
        } catch (error) {
            void vscode.window.showErrorMessage(`Could not switch GitHub account: ${messageOf(error)}`);
        }
        await refresh(false);
    };

    const setIdentity = async (): Promise<void> => {
        try {
            const active = (await getAccounts()).find((account) => account.active);
            if (!active) {
                void vscode.window.showInformationMessage('Sign in to a GitHub account first.');
                return;
            }
            const current = await getIdentity(run, active.login);
            const name = await vscode.window.showInputBox({
                title: `Commit name for @${active.login}`,
                value: current.name,
                ignoreFocusOut: true,
                validateInput: (value) => value.trim() ? undefined : 'Enter a name.'
            });
            if (name === undefined) {
                return;
            }
            const email = await vscode.window.showInputBox({
                title: `Commit email for @${active.login}`,
                prompt: 'Use a personal or GitHub noreply address, never a work email. It is visible in every commit.',
                value: current.email,
                ignoreFocusOut: true,
                validateInput: (value) => /^[^\s@<>]+@[^\s@<>]+$/.test(value.trim()) ? undefined : 'Enter a valid email address.'
            });
            if (email === undefined) {
                return;
            }
            await saveIdentity(run, active.login, { name: name.trim(), email: email.trim() });
            await switchEverything(run, active.login, await getOpenRepositories());
            void vscode.window.showInformationMessage(`Commits as @${active.login} now use ${email.trim()}.`);
        } catch (error) {
            void vscode.window.showErrorMessage(`Could not save the commit identity: ${messageOf(error)}`);
        }
        await refresh(false);
    };

    context.subscriptions.push(
        vscode.commands.registerCommand('github-account-switcher.switchAccount', switchAccount),
        vscode.commands.registerCommand('github-account-switcher.addAccount', addAccount),
        vscode.commands.registerCommand('github-account-switcher.setIdentity', setIdentity),
        vscode.commands.registerCommand('github-account-switcher.refreshAccounts', () => refresh(true)),
        vscode.window.onDidCloseTerminal(() => void refresh(false)),
        vscode.workspace.onDidChangeWorkspaceFolders(() => void refresh(false)),
        vscode.window.onDidChangeWindowState((state) => {
            if (state.focused) {
                void refresh(false);
            }
        })
    );

    void refresh(false);
}

export function deactivate(): void {}
