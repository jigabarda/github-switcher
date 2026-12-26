const assert = require('node:assert/strict');
const { execFile } = require('node:child_process');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { test } = require('node:test');
const { promisify } = require('node:util');
const { getEffectiveEmail, getIdentity, saveIdentity, switchEverything } = require('../out/accounts.js');

const exec = promisify(execFile);

// Real Git against a temporary global config, and a fake GitHub CLI.
async function setup({ failSwitch = false } = {}) {
    const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'switcher-'));
    const env = { ...process.env, GIT_CONFIG_GLOBAL: path.join(dir, 'gitconfig') };
    fs.writeFileSync(env.GIT_CONFIG_GLOBAL, '');
    const calls = [];
    const run = {
        git: async (args, cwd) => (await exec('git', args, { cwd: cwd ?? dir, env })).stdout.trim(),
        gh: async (args) => {
            calls.push(args.join(' '));
            if (args[0] === 'api') return '42';
            if (failSwitch && args[1] === 'switch') throw new Error('switch failed');
            return '';
        }
    };
    const repo = path.join(dir, 'repo with space');
    await run.git(['init', '-q', repo]);
    await run.git(['config', '--global', 'user.name', 'old']);
    await run.git(['config', '--global', 'user.email', 'old@example.com']);
    return { run, repo, calls };
}

test('switches the default identity, push login, and GitHub CLI', async () => {
    const { run, repo, calls } = await setup();
    const identity = await switchEverything(run, 'octo', [repo]);
    assert.deepEqual(identity, { name: 'octo', email: '42+octo@users.noreply.github.com' });
    assert.equal(await getEffectiveEmail(run), identity.email);
    assert.equal(await getEffectiveEmail(run, repo), identity.email);
    assert.ok(calls.includes('auth setup-git --hostname github.com'));
    assert.ok(calls.includes('auth switch --hostname github.com --user octo'));
    await assert.rejects(run.git(['config', '--local', '--get', 'user.email'], repo));
});

test('updates an identity already set in an open repository', async () => {
    const { run, repo } = await setup();
    await run.git(['config', '--local', 'user.email', 'stale@example.com'], repo);
    await switchEverything(run, 'octo', [repo]);
    assert.equal(await getEffectiveEmail(run, repo), '42+octo@users.noreply.github.com');
});

test('uses the saved identity and does not need the network', async () => {
    const { run, calls } = await setup();
    await saveIdentity(run, 'octo', { name: 'Octo Cat', email: 'octo@example.com' });
    assert.deepEqual(await getIdentity(run, 'octo'), { name: 'Octo Cat', email: 'octo@example.com' });
    assert.equal(calls.length, 0);
});

test('switches back and forth between accounts', async () => {
    const { run } = await setup();
    await saveIdentity(run, 'one', { name: 'one', email: 'one@example.com' });
    await switchEverything(run, 'one', []);
    await switchEverything(run, 'two', []);
    assert.equal(await getEffectiveEmail(run), '42+two@users.noreply.github.com');
    await switchEverything(run, 'one', []);
    assert.equal(await getEffectiveEmail(run), 'one@example.com');
});

test('restores every identity when the switch fails', async () => {
    const { run, repo } = await setup({ failSwitch: true });
    await run.git(['config', '--local', 'user.email', 'local@example.com'], repo);
    await assert.rejects(switchEverything(run, 'octo', [repo]), /switch failed/);
    assert.equal(await getEffectiveEmail(run), 'old@example.com');
    assert.equal(await getEffectiveEmail(run, repo), 'local@example.com');
    assert.equal(await run.git(['config', '--global', '--get', 'user.name']), 'old');
});
