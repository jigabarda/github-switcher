using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Switcher
{
    /// <summary>Runs Git and GitHub CLI. Returns trimmed output, or throws <see cref="CommandException"/>.</summary>
    internal interface IRunner
    {
        Task<string> Git(string[] args, string? directory = null);
        Task<string> Gh(string[] args);
    }

    internal sealed class CommandException : Exception
    {
        public CommandException(int exitCode, string message) : base(message) => ExitCode = exitCode;
        public int ExitCode { get; }
    }

    internal sealed record Account(string Login, bool Active, bool SignedOut);

    internal sealed record Identity(string Name, string Email);

    /// <summary>A project whose own commit identity differs from the active account.</summary>
    internal sealed record ProjectMismatch(string Name, string Folder, string Email);

    /// <summary>
    /// Account switching, free of any interface code. The project charter's commit guard reads the same
    /// <c>constitution.&lt;login&gt;.email</c> setting, so the two always agree.
    /// </summary>
    internal sealed class AccountService
    {
        private const string Global = "--global";
        private const string Local = "--local";
        private const string KeepKey = "constitution.keepIdentity";
        private readonly IRunner run;

        public AccountService(IRunner run) => this.run = run;

        public async Task<List<Account>> GetAccounts()
        {
            var json = await run.Gh(new[] { "auth", "status", "--hostname", "github.com", "--json", "hosts" });
            return ParseAccounts(json);
        }

        internal static List<Account> ParseAccounts(string json)
        {
            var result = new List<Account>();
            var root = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
            if (root == null || !root.TryGetValue("hosts", out var hosts)
                || hosts is not Dictionary<string, object> byHost
                || !byHost.TryGetValue("github.com", out var list) || list is not object[] entries)
            {
                return result;
            }
            foreach (var entry in entries.OfType<Dictionary<string, object>>())
            {
                string Text(string key) => entry.TryGetValue(key, out var value) ? value as string ?? "" : "";
                var login = Text("login");
                if (!IsLogin(login))
                {
                    continue;
                }
                // Being offline is also reported as an error, so only a rejected token counts as signed out.
                var signedOut = Text("state") == "error" && Text("error").Contains("HTTP 401");
                result.Add(new Account(login, entry.TryGetValue("active", out var active) && active is true, signedOut));
            }
            return result;
        }

        internal static bool IsLogin(string value) => Regex.IsMatch(value, @"\A[A-Za-z0-9][A-Za-z0-9_-]*\z");

        internal static bool IsEmail(string value) => Regex.IsMatch(value, @"\A[^\s@<>]+@[^\s@<>]+\.[^\s@<>.]+\z");

        public async Task<string> GetName(string login) =>
            await Read(Global, $"constitution.{login}.name") ?? login;

        /// <summary>The commit identity for an account. Without a saved email, its GitHub noreply address.</summary>
        public async Task<Identity> GetIdentity(string login)
        {
            var name = await GetName(login);
            var saved = await Read(Global, $"constitution.{login}.email");
            if (!string.IsNullOrEmpty(saved))
            {
                return new Identity(name, saved!);
            }
            var id = (await run.Gh(new[] { "api", $"users/{login}", "--jq", ".id" })).Trim();
            if (!Regex.IsMatch(id, @"\A[0-9]+\z"))
            {
                throw new InvalidOperationException($"GitHub did not return an ID for {login}.");
            }
            return new Identity(name, $"{id}+{login}@users.noreply.github.com");
        }

        public async Task SaveIdentity(string login, Identity identity)
        {
            await Write(Global, $"constitution.{login}.name", identity.Name);
            await Write(Global, $"constitution.{login}.email", identity.Email);
        }

        /// <summary>
        /// Switches the default commit identity, the login used by git push, and GitHub CLI to one account.
        /// If a step fails, the commit identity is put back. Projects with their own identity are left alone.
        /// </summary>
        public async Task<Identity> Switch(string login)
        {
            var identity = await GetIdentity(login);
            var undo = new Stack<Func<Task>>();

            async Task Change(string key, string value)
            {
                var previous = await Read(Global, key);
                if (previous == value)
                {
                    return;
                }
                undo.Push(() => Write(Global, key, previous));
                await Write(Global, key, value);
            }

            try
            {
                await Change("user.name", identity.Name);
                await Change("user.email", identity.Email);
                // Makes git push use whichever account is active in GitHub CLI.
                await run.Gh(new[] { "auth", "setup-git", "--hostname", "github.com" });
                await run.Gh(new[] { "auth", "switch", "--hostname", "github.com", "--user", login });
            }
            catch
            {
                await Restore(undo);
                throw;
            }
            return identity;
        }

        private static async Task Restore(Stack<Func<Task>> undo)
        {
            Exception? failure = null;
            foreach (var step in undo)
            {
                try
                {
                    await step();
                }
                catch (Exception error)
                {
                    failure = error;
                }
            }
            if (failure != null)
            {
                throw new RestoreException(failure);
            }
        }

        /// <summary>The email new commits get by default, or null when none is set.</summary>
        public Task<string?> GetDefaultEmail() => Read(Global, "user.email");

        /// <summary>Whether commits with this email belong to the account. Needs no network.</summary>
        public async Task<bool> Owns(string login, string? email)
        {
            if (string.IsNullOrEmpty(email))
            {
                return false;
            }
            var saved = await Read(Global, $"constitution.{login}.email");
            return string.IsNullOrEmpty(saved)
                ? Regex.IsMatch(email!, $@"\A([0-9]+\+)?{Regex.Escape(login)}@users\.noreply\.github\.com\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
                : string.Equals(saved, email, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Projects in the watched folder that would commit as someone else, unless that was accepted.</summary>
        public async Task<List<ProjectMismatch>> FindMismatches(string login)
        {
            var result = new List<ProjectMismatch>();
            var root = await Read(Global, "constitution.apps", path: true);
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
            {
                return result;
            }
            foreach (var folder in Directory.GetDirectories(root!).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                var git = Path.Combine(folder, ".git");
                if (!Directory.Exists(git) && !File.Exists(git))
                {
                    continue;
                }
                try
                {
                    var email = await Read(Local, "user.email", folder);
                    if (email == null || await Owns(login, email) || await Read(Local, KeepKey, folder) == email)
                    {
                        continue;
                    }
                    result.Add(new ProjectMismatch(Path.GetFileName(folder), folder, email));
                }
                catch (CommandException)
                {
                    // Git cannot read this folder, so it cannot commit there either.
                }
            }
            return result;
        }

        /// <summary>Removes a project's own identity, so it follows the active account.</summary>
        public async Task FollowActive(string folder)
        {
            await Write(Local, "user.name", null, folder);
            await Write(Local, "user.email", null, folder);
            await Write(Local, KeepKey, null, folder);
        }

        /// <summary>Accepts a project's identity as it is now. A later change to it is reported again.</summary>
        public Task KeepIdentity(ProjectMismatch project) => Write(Local, KeepKey, project.Email, project.Folder);

        private async Task<string?> Read(string scope, string key, string? folder = null, bool path = false)
        {
            try
            {
                return await run.Git(path
                    ? new[] { "config", scope, "--path", "--get", key }
                    : new[] { "config", scope, "--get", key }, folder);
            }
            catch (CommandException error) when (error.ExitCode == 1) // the key is not set
            {
                return null;
            }
        }

        private async Task Write(string scope, string key, string? value, string? folder = null)
        {
            if (value != null)
            {
                await run.Git(new[] { "config", scope, "--replace-all", key, value }, folder);
                return;
            }
            try
            {
                await run.Git(new[] { "config", scope, "--unset-all", key }, folder);
            }
            catch (CommandException error) when (error.ExitCode == 5) // the key was not set
            {
            }
        }
    }

    internal sealed class RestoreException : Exception
    {
        public RestoreException(Exception inner)
            : base("The previous commit identity could not be restored.", inner) { }
    }
}
