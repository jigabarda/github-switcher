using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace Switcher
{
    /// <summary>Connects the tray icon, the menu, and the account logic.</summary>
    internal sealed class TrayApp : IFlyoutActions, IDisposable
    {
        private const string SignInPage = "https://github.com/login/device";
        private const string CliPage = "https://cli.github.com/";
        private const string GitPage = "https://git-scm.com/download/win";

        private readonly ProcessRunner runner = new();
        private readonly AccountService service;
        private readonly Avatars avatars = new(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GitHubAccountSwitcher"));
        private readonly Forms.NotifyIcon icon = new();
        private readonly Flyout flyout;
        private readonly DispatcherTimer poll = new() { Interval = TimeSpan.FromMinutes(5) };
        private readonly DispatcherTimer settle = new() { Interval = TimeSpan.FromSeconds(1) };
        private readonly List<FileSystemWatcher> watchers = new();

        private List<Account> accounts = new();
        private Dictionary<string, Badge> badges = new();
        private Dictionary<string, string> names = new();
        private Notice? issue;      // what the last check found
        private Notice? result;     // what the last action did
        private bool mismatch;
        private bool wrongDefault;  // the mismatch is in the default identity, not in one project
        private string? otherLogin; // who commits would be recorded as, when that is a known account
        private bool loaded;
        private bool checking;
        private bool checkAgain;
        private string? switchingTo;
        private bool saving;
        private Page page;
        private string? code;
        private bool codeCopied;
        private Identity? editing;
        private CancellationTokenSource? signIn;

        public TrayApp()
        {
            service = new AccountService(runner);
            flyout = new Flyout(this);
            icon.MouseUp += (_, _) => Toggle();
            icon.BalloonTipClicked += (_, _) => Open();
            poll.Tick += (_, _) => Check();
            settle.Tick += (_, _) => { settle.Stop(); Check(); };
            SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
            SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        }

        private Account? Active => accounts.FirstOrDefault(account => account.Active);
        private bool Busy => switchingTo != null || saving || signIn != null;

        public void Start()
        {
            Render();
            icon.Visible = true;
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            Watch(Environment.GetEnvironmentVariable("GIT_CONFIG_GLOBAL") ?? Path.Combine(home, ".gitconfig"));
            Watch(Path.Combine(Environment.GetEnvironmentVariable("GH_CONFIG_DIR")
                ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GitHub CLI"), "hosts.yml"));
            poll.Start();
            Check();
        }

        // Notices a switch made elsewhere, such as in a terminal or VS Code.
        private void Watch(string file)
        {
            var folder = Path.GetDirectoryName(file);
            if (folder == null || !Directory.Exists(folder))
            {
                return;
            }
            var watcher = new FileSystemWatcher(folder, Path.GetFileName(file));
            void Changed() => flyout.Dispatcher.BeginInvoke(new Action(() => { settle.Stop(); settle.Start(); }));
            watcher.Changed += (_, _) => Changed();
            watcher.Created += (_, _) => Changed();
            watcher.Renamed += (_, _) => Changed();
            watcher.EnableRaisingEvents = true;
            watchers.Add(watcher);
        }

        private void Toggle()
        {
            if (flyout.IsVisible)
            {
                flyout.Dismiss();
            }
            else if (!flyout.JustClosed)
            {
                Open();
            }
        }

        public void Open()
        {
            if (!Busy && page == Page.Menu && result?.Tone == Tone.Success)
            {
                result = null;
            }
            Render();
            flyout.Open();
            Check();
        }

        private async void Check() => await CheckNow();

        private async Task CheckNow()
        {
            if (Busy)
            {
                return;
            }
            if (checking)
            {
                checkAgain = true;
                return;
            }
            checking = true;
            try
            {
                do
                {
                    checkAgain = false;
                    await Read();
                }
                while (checkAgain && !Busy);
            }
            finally
            {
                checking = false;
            }
            Render();
        }

        private async Task Read()
        {
            try
            {
                var found = await service.GetAccounts();
                var order = Badges.Order(Settings.AccountOrder, found.Select(a => a.Login));
                Settings.AccountOrder = order.ToArray();
                var foundNames = new Dictionary<string, string>();
                foreach (var login in order)
                {
                    foundNames[login] = await service.GetName(login);
                }
                var (foundIssue, foundMismatch, other) = await FindIssue(found);
                accounts = found.OrderBy(a => order.FindIndex(login => login.Equals(a.Login, StringComparison.OrdinalIgnoreCase))).ToList();
                badges = Badges.Assign(order);
                AddPictures();
                LoadPictures(order);
                names = foundNames;
                (issue, mismatch, otherLogin) = (foundIssue, foundMismatch, other);
            }
            catch (ProgramMissingException missing)
            {
                accounts = new List<Account>();
                mismatch = false;
                var git = missing.Program == "Git";
                issue = new Notice(Tone.Plain, $"{missing.Program} is not installed",
                    git ? "The switcher needs it to set your commit identity. Install it, then check again."
                        : "The switcher needs it to sign in to GitHub. Install it, then check again.",
                    new NoticeButton(git ? "Get Git" : "Get GitHub CLI", () => Browse(git ? GitPage : CliPage), true),
                    new NoticeButton("Check again", Check));
            }
            catch (Exception error)
            {
                issue = new Notice(Tone.Danger, "Could not read your accounts", Reason(error), new NoticeButton("Check again", Check));
            }
            loaded = true;
        }

        private void AddPictures()
        {
            foreach (var login in badges.Keys.ToList())
            {
                badges[login] = badges[login] with { Picture = avatars.Get(login) };
            }
        }

        // Runs beside everything else, so a slow network never delays the menu.
        private async void LoadPictures(List<string> logins)
        {
            var changed = await Task.WhenAll(logins.Select(avatars.Refresh));
            if (changed.Any(c => c))
            {
                AddPictures();
                Render();
            }
        }

        private async Task<(Notice?, bool, string?)> FindIssue(List<Account> found)
        {
            var active = found.FirstOrDefault(account => account.Active);
            wrongDefault = false;
            if (active == null)
            {
                return found.Count > 0
                    ? (new Notice(Tone.Plain, "No account is active", "Choose the one to use."), false, null)
                    : (new Notice(Tone.Plain, "No GitHub account yet", "Sign in through your browser to add the first one.",
                        new NoticeButton("Add an account", AddAccount, true)), false, null);
            }

            async Task<string?> OwnerOf(string? email)
            {
                foreach (var account in found)
                {
                    if (await service.Owns(account.Login, email))
                    {
                        return account.Login;
                    }
                }
                return null;
            }

            var login = active.Login;
            var email = await service.GetDefaultEmail();
            wrongDefault = !await service.Owns(login, email);
            if (wrongDefault)
            {
                var owner = await OwnerOf(email);
                return (new Notice(Tone.Plain, "Commits use a different account",
                    email == null
                        ? $"{login} is signed in, but Git has no name and email for new commits."
                        : $"{login} is signed in, but new commits would be recorded as {owner ?? email}.",
                    new NoticeButton($"Use {login} for both", () => Switch(login), true)), true, owner);
            }

            var projects = await service.FindMismatches(login);
            if (projects.Count == 0)
            {
                return (null, false, null);
            }
            var project = projects[0];
            var projectOwner = await OwnerOf(project.Email);
            return (new Notice(Tone.Plain, $"{project.Name} commits as {projectOwner ?? project.Email}",
                projects.Count == 1
                    ? $"Every other project uses {login}."
                    : $"{projects.Count - 1} more {(projects.Count == 2 ? "project does" : "projects do")} not use {login} either.",
                new NoticeButton($"Use {login}", () => Fix(() => service.FollowActive(project.Folder)), true),
                new NoticeButton("Keep it this way", () => Fix(() => service.KeepIdentity(project)))), true, projectOwner);
        }

        private async void Fix(Func<Task> change)
        {
            try
            {
                await change();
                result = null;
            }
            catch (Exception error)
            {
                result = new Notice(Tone.Danger, "Could not change that project", Reason(error), new NoticeButton("Dismiss", ClearResult));
            }
            await CheckNow();
        }

        public async void Switch(string login)
        {
            if (Busy)
            {
                return;
            }
            var account = accounts.First(a => a.Login == login);
            if (account.Active && !mismatch && !account.SignedOut)
            {
                flyout.Dismiss();
                return;
            }
            var before = Active?.Login;
            if (account.SignedOut)
            {
                Fail(new Notice(Tone.Danger, account.Active ? $"{login} is signed out" : $"Could not switch to {login}",
                    account.Active ? "Its sign-in has expired." : $"Its sign-in has expired. Nothing was changed{Still(before)}.",
                    new NoticeButton("Sign in again", () => SignIn(login), true), new NoticeButton("Dismiss", ClearResult)));
                return;
            }
            await SwitchTo(login, before);
        }

        private async Task SwitchTo(string login, string? before)
        {
            result = null;
            switchingTo = login;
            Render();
            Notice? failure = null;
            try
            {
                await service.Switch(login);
                result = new Notice(Tone.Success, $"Pushes and commits now use {login}.");
                (issue, mismatch, wrongDefault, otherLogin) = (null, false, false, null);
            }
            catch (RestoreException)
            {
                failure = new Notice(Tone.Danger, $"Could not switch to {login}",
                    "Your previous commit name and email could not be put back. Choose an account to set them again.",
                    new NoticeButton("Dismiss", ClearResult));
            }
            catch (Exception error)
            {
                failure = new Notice(Tone.Danger, $"Could not switch to {login}",
                    $"{Reason(error)} Nothing was changed{Still(before)}.",
                    new NoticeButton("Try again", () => Switch(login), true), new NoticeButton("Dismiss", ClearResult));
            }
            switchingTo = null;
            if (failure != null)
            {
                Fail(failure);
            }
            await CheckNow();
        }

        private static string Still(string? login) => login == null ? "" : $", and you are still using {login}";

        private void Fail(Notice notice)
        {
            result = notice;
            Render();
            if (!flyout.IsVisible)
            {
                icon.ShowBalloonTip(5000, notice.Title, notice.Text ?? "", Forms.ToolTipIcon.None);
            }
        }

        private void ClearResult()
        {
            result = null;
            Render();
        }

        public void AddAccount() => SignIn(null);

        private async void SignIn(string? expected)
        {
            if (Busy)
            {
                return;
            }
            var known = accounts.Select(a => a.Login).ToList();
            var before = Active?.Login;
            using var cancel = new CancellationTokenSource();
            signIn = cancel;
            result = null;
            code = null;
            page = Page.SignIn;
            flyout.StaysOpen = true;
            Render();
            Notice? failure = null;
            string? added = null;
            try
            {
                await runner.SignIn(value => { code = value; ShowCode(); }, cancel.Token);
                added = (await service.GetAccounts()).FirstOrDefault(a => a.Active)?.Login;
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception error)
            {
                failure = new Notice(Tone.Danger, "Could not sign in", Reason(error),
                    new NoticeButton("Try again", () => SignIn(expected), true), new NoticeButton("Dismiss", ClearResult));
            }
            signIn = null;
            code = null;
            page = Page.Menu;
            flyout.StaysOpen = false;
            if (added != null)
            {
                await CheckNow();
                // GitHub CLI has already made the new account active, so the commit identity has to follow.
                await SwitchTo(added, before);
                if (result?.Tone == Tone.Success && expected == null && known.Contains(added, StringComparer.OrdinalIgnoreCase))
                {
                    result = new Notice(Tone.Plain, $"{added} was already here",
                        "Your browser is signed in to that account. To add a different one, switch accounts on GitHub first.",
                        new NoticeButton("Try again", AddAccount, true), new NoticeButton("Dismiss", ClearResult));
                    Render();
                }
            }
            else
            {
                if (failure != null)
                {
                    Fail(failure);
                }
                await CheckNow();
            }
            if (flyout.IsVisible && !flyout.IsActive)
            {
                // The browser has the focus, so nothing else would close the menu.
                await Task.Delay(TimeSpan.FromSeconds(6));
                if (!flyout.IsActive && !flyout.StaysOpen)
                {
                    flyout.Dismiss();
                }
            }
        }

        private void ShowCode()
        {
            try
            {
                Clipboard.SetText(code);
                codeCopied = true;
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                codeCopied = false; // Another program is holding the clipboard.
            }
            Render();
            OpenSignInPage();
        }

        public void OpenSignInPage() => Browse(SignInPage);

        private static void Browse(string address)
        {
            try
            {
                Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })?.Dispose();
            }
            catch (System.ComponentModel.Win32Exception)
            {
                MessageBox.Show($"Open this page in your browser:\n{address}", "GitHub Account Switcher");
            }
        }

        public async void EditIdentity()
        {
            if (Busy || Active is not { } active)
            {
                return;
            }
            try
            {
                editing = await service.GetIdentity(active.Login);
                result = null;
                page = Page.Identity;
                Render();
            }
            catch (Exception error)
            {
                Fail(new Notice(Tone.Danger, "Could not read the commit email", Reason(error),
                    new NoticeButton("Try again", EditIdentity, true), new NoticeButton("Dismiss", ClearResult)));
            }
        }

        public async void SaveIdentity(Identity identity)
        {
            if (Busy || Active is not { } active)
            {
                return;
            }
            editing = identity;
            result = null;
            saving = true;
            Render();
            try
            {
                await service.SaveIdentity(active.Login, identity);
                await service.Switch(active.Login);
                result = new Notice(Tone.Success, $"Commits now use {identity.Name}.");
                page = Page.Menu;
            }
            catch (Exception error)
            {
                result = new Notice(Tone.Danger, "Could not save. " + Reason(error));
            }
            saving = false;
            Render();
            await CheckNow();
        }

        public void Back()
        {
            if (signIn != null)
            {
                signIn.Cancel();
                return;
            }
            result = null;
            page = Page.Menu;
            Render();
        }

        public void SetStartWithWindows(bool on)
        {
            try
            {
                Settings.StartsWithWindows = on;
            }
            catch (Exception error) when (error is UnauthorizedAccessException or System.Security.SecurityException)
            {
                Fail(new Notice(Tone.Danger, "Could not change this", "Windows did not allow it on this computer.", new NoticeButton("Dismiss", ClearResult)));
            }
        }

        public void Quit()
        {
            signIn?.Cancel();
            icon.Visible = false;
            Application.Current.Shutdown();
        }

        // The first line of what Git or GitHub CLI said, as a sentence.
        private static string Reason(Exception error)
        {
            var line = error.Message.Split('\n')[0].Trim();
            if (line.Length == 0)
            {
                return "The command failed without a reason.";
            }
            line = char.ToUpperInvariant(line[0]) + line.Substring(1, Math.Min(line.Length, 160) - 1);
            return line.EndsWith(".", StringComparison.Ordinal) ? line : line + ".";
        }

        /// <summary>A failure comes first, then anything that needs attention, then good news.</summary>
        internal static Notice? Shown(Notice? result, Notice? issue) =>
            result?.Tone == Tone.Success ? issue ?? result : result ?? issue;

        private void Render()
        {
            var rows = accounts.Select(account =>
            {
                var busy = account.Login == switchingTo;
                var detail = busy ? "Switching"
                    : account.SignedOut ? "Signed out"
                    : wrongDefault && account.Active ? "Signed in"
                    : wrongDefault && account.Login == otherLogin ? "Used for commits"
                    : "Commits as " + names[account.Login];
                return new AccountRow(account.Login, badges[account.Login], detail, account.Active, busy, account.SignedOut && !busy);
            }).ToList();

            // Rebuilding the form would throw away what is being typed.
            if (page != Page.Identity || !flyout.IsVisible || rendered != (page, saving, result))
            {
                flyout.Update(new FlyoutModel
                {
                    Page = page,
                    Notice = Shown(result, switchingTo == null ? issue : null),
                    Rows = rows,
                    Loading = !loaded,
                    Busy = Busy,
                    StartsWithWindows = Settings.StartsWithWindows,
                    Code = code,
                    CodeCopied = codeCopied,
                    Identity = editing
                });
                rendered = (page, saving, result);
            }
            DrawIcon();
        }

        private (Page, bool, Notice?) rendered;

        private void DrawIcon()
        {
            var login = Active?.Login;
            var other = otherLogin != null && badges.TryGetValue(otherLogin, out var badge) ? badge.Color : null;
            using var bitmap = TrayIcon.Draw(Forms.SystemInformation.SmallIconSize.Width,
                login == null ? null : badges[login], mismatch, other, Theme.IsLight);
            var previous = icon.Icon;
            icon.Icon = TrayIcon.ToIcon(bitmap);
            previous?.Dispose();
            var text = login == null ? "GitHub: no account"
                : mismatch ? $"GitHub: commits do not match {login}"
                : $"GitHub: {login}";
            icon.Text = text.Length > 63 ? text.Substring(0, 62) + "…" : text; // Windows allows 63 characters.
        }

        private void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs e) =>
            flyout.Dispatcher.BeginInvoke(new Action(() => { flyout.ApplyTheme(); DrawIcon(); }));

        private void OnDisplayChanged(object sender, EventArgs e) => flyout.Dispatcher.BeginInvoke(new Action(DrawIcon));

        public void Dispose()
        {
            SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
            SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            watchers.ForEach(watcher => watcher.Dispose());
            icon.Dispose();
        }
    }
}
