using System;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Switcher.Tests
{
    /// <summary>
    /// Builds every menu state in both themes. Set SWITCHER_PICTURES to a folder to save what they look like.
    /// </summary>
    [TestClass]
    public class ViewTests
    {
        private sealed class Actions : IFlyoutActions
        {
            public List<string> Calls { get; } = new();
            public void Switch(string login) => Calls.Add("switch " + login);
            public void AddAccount() => Calls.Add("add");
            public void EditIdentity() => Calls.Add("edit");
            public void SaveIdentity(Identity identity) => Calls.Add($"save {identity.Name} {identity.Email}");
            public void OpenSignInPage() => Calls.Add("page");
            public void Back() => Calls.Add("back");
            public void SetStartWithWindows(bool on) => Calls.Add("start " + on);
            public void Quit() => Calls.Add("quit");
        }

        private static readonly Dictionary<string, Badge> Sample = Badges.Assign(new[] { "mara-dev", "studio-lin" });
        private static readonly AccountRow Mara = new("mara-dev", Sample["mara-dev"], "Commits as Mara Lin", Active: true);
        private static readonly AccountRow Studio = new("studio-lin", Sample["studio-lin"], "Commits as Studio Lin");
        private static readonly AccountRow[] Both = { Mara, Studio };
        private static void Nothing() { }

        // A plain generated picture. Set SWITCHER_AVATAR to a file to look at a real one.
        internal static byte[] Picture()
        {
            if (Environment.GetEnvironmentVariable("SWITCHER_AVATAR") is { } file)
            {
                return File.ReadAllBytes(file);
            }
            using var image = new System.Drawing.Bitmap(40, 40);
            using var g = System.Drawing.Graphics.FromImage(image);
            g.Clear(System.Drawing.Color.SeaGreen);
            using var stream = new MemoryStream();
            image.Save(stream, ImageFormat.Png);
            return stream.ToArray();
        }

        private static Dictionary<string, FlyoutModel> States() => new()
        {
            ["pictures"] = new()
            {
                StartsWithWindows = true,
                Rows = new[] { Mara with { Badge = Mara.Badge with { Picture = Picture() } }, Studio }
            },
            ["loading"] = new() { Loading = true },
            ["menu"] = new() { Rows = Both, StartsWithWindows = true },
            ["switched"] = new() { Rows = Both, Notice = new(Tone.Success, "Pushes and commits now use mara-dev.") },
            ["switching"] = new() { Busy = true, Rows = new[] { Mara, Studio with { Detail = "Switching", Busy = true } } },
            ["failed"] = new()
            {
                Rows = new[] { Mara, Studio with { Detail = "Signed out", Danger = true } },
                Notice = new(Tone.Danger, "Could not switch to studio-lin", "Its sign-in has expired. Nothing was changed, and you are still using mara-dev.",
                    new("Sign in again", Nothing, true), new("Dismiss", Nothing))
            },
            ["mismatch"] = new()
            {
                Rows = new[] { Mara with { Detail = "Signed in" }, Studio with { Detail = "Used for commits" } },
                Notice = new(Tone.Plain, "Commits use a different account", "mara-dev is signed in, but new commits would be recorded as studio-lin.",
                    new NoticeButton("Use mara-dev for both", Nothing, true))
            },
            ["project"] = new()
            {
                Rows = Both,
                Notice = new(Tone.Plain, "invoice-app commits as studio-lin", "Every other project uses mara-dev.",
                    new("Use mara-dev", Nothing, true), new("Keep it this way", Nothing))
            },
            ["code"] = new() { Page = Page.SignIn, Code = "7KQF-20MD", CodeCopied = true },
            ["asking"] = new() { Page = Page.SignIn },
            ["empty"] = new() { Notice = new(Tone.Plain, "No GitHub account yet", "Sign in through your browser to add the first one.", new NoticeButton("Add an account", Nothing, true)) },
            ["identity"] = new() { Page = Page.Identity, Rows = Both, Identity = new("Mara Lin", "4821+mara-dev@users.noreply.github.com") },
            ["long"] = new()
            {
                Rows = new[] { new AccountRow("a-login-that-is-exactly-as-long-as-39-ch", Sample["mara-dev"], "Commits as Someone With A Remarkably Long Display Name", Active: true) },
                Notice = new(Tone.Danger, "Could not switch to a-login-that-is-exactly-as-long-as-39-ch", new string('x', 160) + ".", new("Try again", Nothing, true), new("Dismiss", Nothing))
            }
        };

        private static void OnUiThread(Action action)
        {
            ExceptionDispatchInfo? failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    _ = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    action();
                }
                catch (Exception error)
                {
                    failure = ExceptionDispatchInfo.Capture(error);
                }
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            failure?.Throw();
        }

        private static Border Show(FlyoutModel model, IFlyoutActions actions, bool light, bool contrast = false)
        {
            var frame = new Border { Width = 320, Child = FlyoutView.Build(model, actions) };
            frame.Resources.MergedDictionaries.Add(Theme.Create(light, contrast));
            frame.SetResourceReference(Border.BackgroundProperty, "Surface");
            Arrange(frame);
            return frame;
        }

        private static void Arrange(FrameworkElement element)
        {
            element.Measure(new Size(320, double.PositiveInfinity));
            element.Arrange(new Rect(element.DesiredSize));
            element.UpdateLayout();
        }

        private static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T match)
                {
                    yield return match;
                }
                foreach (var inner in All<T>(child))
                {
                    yield return inner;
                }
            }
        }

        private static void Click(DependencyObject root, string label) => All<ButtonBase>(root)
            .First(b => Equals(b.Content, label) || AutomationProperties.GetName(b).StartsWith(label, StringComparison.Ordinal))
            .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

        [TestMethod]
        public void Every_state_fits_and_every_control_has_a_name() => OnUiThread(() =>
        {
            var pictures = Environment.GetEnvironmentVariable("SWITCHER_PICTURES");
            foreach (var light in new[] { false, true })
            {
                foreach (var state in States())
                {
                    var view = Show(state.Value, new Actions(), light);
                    foreach (var text in All<TextBlock>(view).Where(t => t.IsVisible || t.Text.Length > 0))
                    {
                        var right = text.TranslatePoint(new Point(text.ActualWidth, 0), view).X;
                        Assert.IsLessThanOrEqualTo(320.0, right, $"{state.Key}: \"{text.Text}\" is cut off");
                    }
                    foreach (var button in All<ButtonBase>(view))
                    {
                        var name = button.Content as string ?? AutomationProperties.GetName(button);
                        Assert.AreNotEqual("", name, state.Key);
                    }
                    if (pictures != null)
                    {
                        Save(view, Path.Combine(pictures, $"{(light ? "light" : "dark")}-{state.Key}.png"));
                    }
                }
            }
            Show(States()["failed"], new Actions(), false, contrast: true);
        });

        private static void Save(FrameworkElement view, string file)
        {
            var target = new RenderTargetBitmap((int)view.ActualWidth * 2, (int)Math.Ceiling(view.ActualHeight) * 2, 192, 192, PixelFormats.Pbgra32);
            target.Render(view);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(target));
            using var stream = File.Create(file);
            encoder.Save(stream);
        }

        [TestMethod]
        public void Menu_commands_do_what_they_say() => OnUiThread(() =>
        {
            var actions = new Actions();
            var view = Show(States()["menu"], actions, false);
            foreach (var label in new[] { "studio-lin", "Add an account", "Commit name and email", "Quit" })
            {
                Click(view, label);
            }
            CollectionAssert.AreEqual(new[] { "switch studio-lin", "add", "edit", "quit" }, actions.Calls);
        });

        [TestMethod]
        public void Accounts_cannot_be_clicked_while_switching() => OnUiThread(() =>
        {
            var view = Show(States()["switching"], new Actions(), false);
            Assert.IsTrue(All<Button>(view).Where(b => AutomationProperties.GetName(b) != "Quit").All(b => !b.IsEnabled));
        });

        [TestMethod]
        public void Identity_form_rejects_a_bad_email_and_trims_a_good_one() => OnUiThread(() =>
        {
            var actions = new Actions();
            var view = Show(States()["identity"], actions, false);
            var boxes = All<TextBox>(view).ToList();
            boxes[1].Text = "mara@";
            Click(view, "Save");
            Assert.IsEmpty(actions.Calls);
            Assert.IsTrue(All<TextBlock>(view).Any(t => t.Text.StartsWith("Enter a full email", StringComparison.Ordinal)));
            Arrange(view);
            if (Environment.GetEnvironmentVariable("SWITCHER_PICTURES") is { } pictures)
            {
                Save(view, Path.Combine(pictures, "dark-identity-error.png"));
            }
            boxes[0].Text = " Mara Lin ";
            boxes[1].Text = " mara@example.com ";
            Click(view, "Save");
            CollectionAssert.AreEqual(new[] { "save Mara Lin mara@example.com" }, actions.Calls);
        });

        [TestMethod]
        public void Start_switch_works_for_assistive_tools() => OnUiThread(() =>
        {
            var actions = new Actions();
            var view = Show(States()["switched"], actions, false);
            var toggle = (IToggleProvider)new ToggleButtonAutomationPeer(All<ToggleButton>(view).Single());
            toggle.Toggle();
            toggle.Toggle();
            CollectionAssert.AreEqual(new[] { "start True", "start False" }, actions.Calls);
        });

        [TestMethod]
        public void Good_news_never_hides_a_problem()
        {
            var good = new Notice(Tone.Success, "Switched");
            var bad = new Notice(Tone.Danger, "Failed");
            var issue = new Notice(Tone.Plain, "Mismatch");
            Assert.AreSame(issue, TrayApp.Shown(good, issue));
            Assert.AreSame(good, TrayApp.Shown(good, null));
            Assert.AreSame(bad, TrayApp.Shown(bad, issue));
            Assert.AreSame(issue, TrayApp.Shown(null, issue));
        }

        [TestMethod]
        public void Tray_icons_differ_at_every_size()
        {
            foreach (var size in new[] { 16, 20, 24, 32 })
            {
                var icons = new (string Name, System.Drawing.Bitmap Image)[]
                {
                    ("one", TrayIcon.Draw(size, Sample["mara-dev"], false, null, false)),
                    ("two", TrayIcon.Draw(size, Sample["studio-lin"], false, null, false)),
                    ("picture", TrayIcon.Draw(size, Sample["mara-dev"] with { Picture = Picture() }, false, null, false)),
                    ("mismatch", TrayIcon.Draw(size, Sample["mara-dev"], true, Sample["studio-lin"].Color, false)),
                    ("none", TrayIcon.Draw(size, null, false, null, false)),
                    ("none-light", TrayIcon.Draw(size, null, false, null, true))
                };
                var bytes = new HashSet<string>();
                foreach (var icon in icons)
                {
                    using var stream = new MemoryStream();
                    icon.Image.Save(stream, ImageFormat.Png);
                    Assert.IsTrue(bytes.Add(Convert.ToBase64String(stream.ToArray())), $"{icon.Name} at {size}");
                    if (Environment.GetEnvironmentVariable("SWITCHER_PICTURES") is { } pictures)
                    {
                        icon.Image.Save(Path.Combine(pictures, $"icon-{icon.Name}-{size}.png"));
                    }
                    TrayIcon.ToIcon(icon.Image).Dispose();
                }
            }
        }
    }
}
