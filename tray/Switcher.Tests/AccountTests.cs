using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

[assembly: DoNotParallelize]

namespace Switcher.Tests
{
    /// <summary>Real Git against a temporary global config, and a fake GitHub CLI.</summary>
    [TestClass]
    public class AccountTests
    {
        private sealed class FakeGh : IRunner
        {
            private readonly ProcessRunner real = new();
            public List<string> Calls { get; } = new();
            public bool FailSwitch { get; set; }
            public bool Offline { get; set; }

            public Task<string> Git(string[] args, string? directory = null) => real.Git(args, directory);

            public Task<string> Gh(string[] args)
            {
                Calls.Add(string.Join(" ", args));
                if (Offline || (FailSwitch && args[1] == "switch"))
                {
                    throw new CommandException(1, "gh failed");
                }
                return Task.FromResult(args[0] == "api" ? "42" : "");
            }
        }

        private string folder = "";
        private string repo = "";
        private string? previousConfig;
        private FakeGh run = new();
        private AccountService service = null!;

        [TestInitialize]
        public async Task Setup()
        {
            folder = Path.Combine(Path.GetTempPath(), "switcher-" + Guid.NewGuid().ToString("N"));
            repo = Path.Combine(folder, "apps", "repo with space");
            Directory.CreateDirectory(repo);
            previousConfig = Environment.GetEnvironmentVariable("GIT_CONFIG_GLOBAL");
            var config = Path.Combine(folder, "gitconfig");
            File.WriteAllText(config, "");
            Environment.SetEnvironmentVariable("GIT_CONFIG_GLOBAL", config);
            run = new FakeGh();
            service = new AccountService(run);
            await run.Git(new[] { "init", "-q", repo });
            await Set("--global", "user.name", "old");
            await Set("--global", "user.email", "old@example.com");
            await Set("--global", "constitution.apps", Path.Combine(folder, "apps").Replace('\\', '/'));
        }

        [TestCleanup]
        public void Cleanup() => Environment.SetEnvironmentVariable("GIT_CONFIG_GLOBAL", previousConfig);

        private Task Set(string scope, string key, string value) =>
            run.Git(new[] { "config", scope, key, value }, scope == "--local" ? repo : null);

        private Task<string> Effective(string key) => run.Git(new[] { "config", "--get", key }, repo);

        [TestMethod]
        public async Task Switch_changes_the_identity_push_login_and_cli()
        {
            var identity = await service.Switch("octo");
            Assert.AreEqual(new Identity("octo", "42+octo@users.noreply.github.com"), identity);
            Assert.AreEqual(identity.Email, await service.GetDefaultEmail());
            Assert.AreEqual(identity.Email, await Effective("user.email"));
            CollectionAssert.Contains(run.Calls, "auth setup-git --hostname github.com");
            CollectionAssert.Contains(run.Calls, "auth switch --hostname github.com --user octo");
        }

        [TestMethod]
        public async Task Saved_identity_needs_no_network()
        {
            var saved = new Identity("Octo \"The Cat\" Ünal\\", "octo@example.com");
            await service.SaveIdentity("octo", saved);
            Assert.AreEqual(saved, await service.GetIdentity("octo"));
            Assert.IsEmpty(run.Calls);
        }

        [TestMethod]
        public async Task Switching_back_and_forth_works()
        {
            await service.SaveIdentity("one", new Identity("one", "one@example.com"));
            await service.Switch("one");
            await service.Switch("two");
            Assert.AreEqual("42+two@users.noreply.github.com", await service.GetDefaultEmail());
            await service.Switch("one");
            Assert.AreEqual("one@example.com", await service.GetDefaultEmail());
        }

        [TestMethod]
        public async Task Failed_switch_restores_the_identity()
        {
            run.FailSwitch = true;
            await Assert.ThrowsExactlyAsync<CommandException>(() => service.Switch("octo"));
            Assert.AreEqual("old@example.com", await service.GetDefaultEmail());
            Assert.AreEqual("old", await Effective("user.name"));
        }

        [TestMethod]
        public async Task Failed_switch_leaves_a_missing_identity_missing()
        {
            await run.Git(new[] { "config", "--global", "--unset", "user.email" });
            run.FailSwitch = true;
            await Assert.ThrowsExactlyAsync<CommandException>(() => service.Switch("octo"));
            Assert.IsNull(await service.GetDefaultEmail());
        }

        [TestMethod]
        public async Task Ownership_is_checked_without_the_network()
        {
            run.Offline = true;
            Assert.IsTrue(await service.Owns("octo", "42+Octo@users.noreply.github.com"));
            Assert.IsTrue(await service.Owns("octo", "octo@users.noreply.github.com"));
            Assert.IsFalse(await service.Owns("octo", "42+not-octo@users.noreply.github.com"));
            Assert.IsFalse(await service.Owns("octo", "octo@example.com"));
            Assert.IsFalse(await service.Owns("octo", null));
            await service.SaveIdentity("octo", new Identity("octo", "octo@example.com"));
            Assert.IsTrue(await service.Owns("octo", "OCTO@example.com"));
            Assert.IsFalse(await service.Owns("octo", "42+octo@users.noreply.github.com"));
        }

        [TestMethod]
        public async Task Project_without_its_own_identity_is_not_reported()
        {
            Assert.IsEmpty(await service.FindMismatches("octo"));
        }

        [TestMethod]
        public async Task Project_identity_is_reported_and_left_alone_by_a_switch()
        {
            await Set("--local", "user.email", "other@example.com");
            await service.Switch("octo");
            Assert.AreEqual("other@example.com", await Effective("user.email"));
            var found = await service.FindMismatches("octo");
            Assert.HasCount(1, found);
            Assert.AreEqual("repo with space", found[0].Name);
            Assert.AreEqual("other@example.com", found[0].Email);
        }

        [TestMethod]
        public async Task Project_can_follow_the_active_account()
        {
            await Set("--local", "user.email", "other@example.com");
            await service.Switch("octo");
            await service.FollowActive((await service.FindMismatches("octo"))[0].Folder);
            Assert.IsEmpty(await service.FindMismatches("octo"));
            Assert.AreEqual("42+octo@users.noreply.github.com", await Effective("user.email"));
        }

        [TestMethod]
        public async Task Kept_identity_is_reported_again_only_after_it_changes()
        {
            await Set("--local", "user.email", "other@example.com");
            await service.KeepIdentity((await service.FindMismatches("octo"))[0]);
            Assert.IsEmpty(await service.FindMismatches("octo"));
            await Set("--local", "user.email", "third@example.com");
            Assert.HasCount(1, await service.FindMismatches("octo"));
        }

        [TestMethod]
        public async Task Missing_projects_folder_is_fine()
        {
            await Set("--global", "constitution.apps", "C:/does/not/exist");
            Assert.IsEmpty(await service.FindMismatches("octo"));
            await run.Git(new[] { "config", "--global", "--unset", "constitution.apps" });
            Assert.IsEmpty(await service.FindMismatches("octo"));
        }

        [TestMethod]
        public void Status_separates_signed_out_from_offline()
        {
            var accounts = AccountService.ParseAccounts(@"{""hosts"":{""github.com"":[
                {""state"":""success"",""active"":true,""login"":""one""},
                {""state"":""error"",""error"":""HTTP 401: Bad credentials"",""active"":false,""login"":""two""},
                {""state"":""error"",""error"":""dial tcp: no connection"",""active"":false,""login"":""three""},
                {""state"":""success"",""active"":false,""login"":""--bad name""}]}}");
            CollectionAssert.AreEqual(
                new[] { new Account("one", true, false), new Account("two", false, true), new Account("three", false, false) },
                accounts);
            Assert.IsEmpty(AccountService.ParseAccounts(@"{""hosts"":{}}"));
        }

        [TestMethod]
        [DataRow("me@example.com", true)]
        [DataRow("42+me@users.noreply.github.com", true)]
        [DataRow("mara@", false)]
        [DataRow("mara@home", false)]
        [DataRow("a b@example.com", false)]
        [DataRow("<me@example.com>", false)]
        [DataRow("", false)]
        public void Email_is_validated(string value, bool valid) => Assert.AreEqual(valid, AccountService.IsEmail(value));

        [TestMethod]
        public void Badges_tell_accounts_with_the_same_initial_apart()
        {
            var badges = Badges.Assign(new[] { "jane-dev", "jan3", "studio" });
            CollectionAssert.AreEqual(new[] { "J", "3", "S" }, badges.Values.Select(b => b.Letter).ToArray());
            Assert.AreEqual(3, badges.Values.Select(b => b.Color).Distinct().Count());
        }

        [TestMethod]
        public void Accounts_keep_their_place_when_one_is_added()
        {
            CollectionAssert.AreEqual(new[] { "zed", "amy" }, Badges.Order(new[] { "zed", "gone" }, new[] { "amy", "zed" }));
        }

        [TestMethod]
        public void Sign_in_code_is_found()
        {
            Assert.AreEqual("7KQF-20MD", ProcessRunner.FindCode("! One-time code (7KQF-20MD) copied to clipboard"));
            Assert.AreEqual("7KQF-20MD", ProcessRunner.FindCode("! First copy your one-time code: 7KQF-20MD"));
            Assert.IsNull(ProcessRunner.FindCode("Open this URL to continue: https://github.com/login/device"));
        }

        [TestMethod]
        [DataRow("plain", "plain")]
        [DataRow("", "\"\"")]
        [DataRow("two words", "\"two words\"")]
        [DataRow("a\"b", "\"a\\\"b\"")]
        [DataRow("end space \\", "\"end space \\\\\"")]
        [DataRow("x\\\"y", "\"x\\\\\\\"y\"")]
        public void Arguments_are_quoted(string value, string expected) => Assert.AreEqual(expected, ProcessRunner.Quote(value));
    }
}
