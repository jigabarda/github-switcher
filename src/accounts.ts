// Account switching logic, kept free of VS Code so it can be tested on its own.

export interface GitIdentity {
    name: string;
    email: string;
}

export interface Runner {
    /** Runs git and returns trimmed output. Rejects with a numeric `code` on failure. */
    git(args: string[], cwd?: string): Promise<string>;
    gh(args: string[]): Promise<string>;
}

type Scope = '--global' | '--local';

function hasExitCode(error: unknown, code: number): boolean {
    return typeof error === 'object' && error !== null && 'code' in error && error.code === code;
}

async function readConfig(run: Runner, scope: Scope, key: string, cwd?: string): Promise<string | undefined> {
    try {
        return await run.git(['config', scope, '--get', key], cwd);
    } catch (error) {
        if (hasExitCode(error, 1)) {
            return undefined;
        }
        throw error;
    }
}

async function writeConfig(
    run: Runner,
    scope: Scope,
    key: string,
    value: string | undefined,
    cwd?: string
): Promise<void> {
    if (value !== undefined) {
        await run.git(['config', scope, '--replace-all', key, value], cwd);
        return;
    }
    try {
        await run.git(['config', scope, '--unset-all', key], cwd);
    } catch (error) {
        if (!hasExitCode(error, 5)) { // 5 means the key was not set
            throw error;
        }
    }
}

/**
 * The commit identity for an account. The constitution's commit guard reads the
 * same `constitution.<login>.email` setting, so the two always agree.
 * Without a saved email, the account's GitHub noreply address is used.
 */
export async function getIdentity(run: Runner, login: string): Promise<GitIdentity> {
    const name = await readConfig(run, '--global', `constitution.${login}.name`) ?? login;
    const saved = await readConfig(run, '--global', `constitution.${login}.email`);
    if (saved) {
        return { name, email: saved };
    }
    const id = (await run.gh(['api', `users/${login}`, '--jq', '.id'])).trim();
    if (!/^\d+$/.test(id)) {
        throw new Error(`Could not look up the GitHub ID of @${login}.`);
    }
    return { name, email: `${id}+${login}@users.noreply.github.com` };
}

export async function saveIdentity(run: Runner, login: string, identity: GitIdentity): Promise<void> {
    await writeConfig(run, '--global', `constitution.${login}.name`, identity.name);
    await writeConfig(run, '--global', `constitution.${login}.email`, identity.email);
}

/** The identity Git would record in the given repository, or by default. */
export async function getEffectiveEmail(run: Runner, repo?: string): Promise<string | undefined> {
    const local = repo ? await readConfig(run, '--local', 'user.email', repo) : undefined;
    return local ?? await readConfig(run, '--global', 'user.email');
}

/**
 * Switches everything to one account: the default commit identity, any identity
 * set in the open repositories, the login used by git push, and GitHub CLI.
 * If a step fails, the commit identities are put back.
 */
export async function switchEverything(run: Runner, login: string, repos: string[]): Promise<GitIdentity> {
    const identity = await getIdentity(run, login);
    const undo: Array<() => Promise<void>> = [];

    const change = async (scope: Scope, key: string, value: string, cwd?: string): Promise<void> => {
        const previous = await readConfig(run, scope, key, cwd);
        if (previous === value) {
            return;
        }
        undo.unshift(() => writeConfig(run, scope, key, previous, cwd));
        await writeConfig(run, scope, key, value, cwd);
    };

    try {
        await change('--global', 'user.name', identity.name);
        await change('--global', 'user.email', identity.email);
        for (const repo of repos) {
            // Repositories without their own identity follow the default.
            if (await readConfig(run, '--local', 'user.name', repo) !== undefined) {
                await change('--local', 'user.name', identity.name, repo);
            }
            if (await readConfig(run, '--local', 'user.email', repo) !== undefined) {
                await change('--local', 'user.email', identity.email, repo);
            }
        }
        // Makes git push use whichever account is active in GitHub CLI.
        await run.gh(['auth', 'setup-git', '--hostname', 'github.com']);
        await run.gh(['auth', 'switch', '--hostname', 'github.com', '--user', login]);
    } catch (error) {
        for (const step of undo) {
            try {
                await step();
            } catch (undoError) {
                const message = undoError instanceof Error ? undoError.message : String(undoError);
                throw new Error(`The switch failed, and the previous commit identity could not be restored: ${message}`);
            }
        }
        throw error;
    }
    return identity;
}
