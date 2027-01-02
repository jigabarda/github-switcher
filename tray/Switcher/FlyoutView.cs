using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;

namespace Switcher
{
    internal enum Page { Menu, SignIn, Identity }

    internal enum Tone { Plain, Success, Danger }

    internal sealed record NoticeButton(string Label, Action Run, bool Primary = false);

    internal sealed record Notice(Tone Tone, string Title, string? Text = null, params NoticeButton[] Buttons);

    internal sealed record AccountRow(string Login, Badge Badge, string Detail, bool Active = false, bool Busy = false, bool Danger = false);

    /// <summary>Everything the menu shows. The view holds no state of its own.</summary>
    internal sealed record FlyoutModel
    {
        public Page Page { get; init; }
        public Notice? Notice { get; init; }
        public IReadOnlyList<AccountRow> Rows { get; init; } = Array.Empty<AccountRow>();
        public bool Loading { get; init; }
        public bool Busy { get; init; }
        public bool StartsWithWindows { get; init; }
        public string? Code { get; init; }
        public bool CodeCopied { get; init; }
        public Identity? Identity { get; init; }
    }

    internal interface IFlyoutActions
    {
        void Switch(string login);
        void AddAccount();
        void EditIdentity();
        void SaveIdentity(Identity identity);
        void OpenSignInPage();
        void Back();
        void SetStartWithWindows(bool on);
        void Quit();
    }

    internal static class FlyoutView
    {
        public static FrameworkElement Build(FlyoutModel model, IFlyoutActions actions)
        {
            var content = model.Page switch
            {
                Page.SignIn => SignIn(model, actions),
                Page.Identity => IdentityForm(model, actions),
                _ => Menu(model, actions)
            };
            content.Margin = new Thickness(6);
            TextElement(content);
            return content;
        }

        private static void TextElement(FrameworkElement element)
        {
            System.Windows.Documents.TextElement.SetFontFamily(element, new FontFamily("Segoe UI Variable Text, Segoe UI"));
            System.Windows.Documents.TextElement.SetFontSize(element, 14);
            element.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Text");
            element.UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(element, TextFormattingMode.Display);
        }

        private static StackPanel Menu(FlyoutModel model, IFlyoutActions actions)
        {
            var panel = new StackPanel();
            if (model.Notice != null)
            {
                panel.Children.Add(NoticeBlock(model.Notice, model.Busy));
                if (model.Notice.Tone != Tone.Success)
                {
                    panel.Children.Add(Divider());
                }
            }
            if (model.Loading)
            {
                panel.Children.Add(Progress("Reading your accounts", new Thickness(10, 10, 10, 10)));
                panel.Children.Add(Divider());
            }
            foreach (var row in model.Rows)
            {
                panel.Children.Add(AccountButton(row, model.Busy, actions));
            }
            if (model.Rows.Count > 0)
            {
                panel.Children.Add(Divider());
                panel.Children.Add(MenuButton("\uE8FA", "Add an account", actions.AddAccount, !model.Busy));
                if (model.Rows.Any(row => row.Active))
                {
                    panel.Children.Add(MenuButton("\uE70F", "Commit name and email", actions.EditIdentity, !model.Busy));
                }
                panel.Children.Add(Divider());
            }
            var start = new ToggleButton { Content = Labelled("\uE770", "Start with Windows"), IsChecked = model.StartsWithWindows };
            start.SetResourceReference(FrameworkElement.StyleProperty, "SwitchRow");
            AutomationProperties.SetName(start, "Start with Windows");
            // Not Click, which assistive tools do not raise.
            start.Checked += (_, _) => actions.SetStartWithWindows(true);
            start.Unchecked += (_, _) => actions.SetStartWithWindows(false);
            panel.Children.Add(start);
            panel.Children.Add(MenuButton("\uE7E8", "Quit", actions.Quit, true));
            return panel;
        }

        private static StackPanel SignIn(FlyoutModel model, IFlyoutActions actions)
        {
            var panel = new StackPanel { Margin = new Thickness(10) };
            if (model.Code == null)
            {
                panel.Children.Add(Progress("Asking GitHub for a code", new Thickness(0, 0, 0, 10)));
                panel.Children.Add(Buttons(Command("Cancel", actions.Back)));
                return Wrap(panel);
            }
            panel.Children.Add(Text("Enter this code on GitHub", weight: FontWeights.SemiBold));
            var code = Text(model.Code, 28, 36, weight: FontWeights.SemiBold);
            code.FontFamily = new FontFamily("Consolas");
            code.Margin = new Thickness(0, 10, 0, 10);
            panel.Children.Add(code);
            panel.Children.Add(Text(model.CodeCopied
                ? "It is already copied. Paste it on the page that opened in your browser."
                : "Type it on the page that opened in your browser.", 13, 18, "TextMuted"));
            panel.Children.Add(Progress("Waiting for GitHub", new Thickness(0, 10, 0, 10)));
            panel.Children.Add(Buttons(Command("Open the page again", actions.OpenSignInPage), Command("Cancel", actions.Back)));
            Announce(panel, "Enter this code on GitHub: " + model.Code);
            return Wrap(panel);
        }

        private static StackPanel IdentityForm(FlyoutModel model, IFlyoutActions actions)
        {
            var active = model.Rows.First(row => row.Active);
            var panel = new StackPanel { Margin = new Thickness(10) };
            var titles = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            titles.Children.Add(Text("Commit name and email", weight: FontWeights.SemiBold));
            titles.Children.Add(Text($"Used while {active.Login} is active", 12, 16, "TextMuted"));
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            header.Children.Add(BadgeIcon(active.Badge));
            header.Children.Add(titles);
            panel.Children.Add(header);

            if (model.Notice != null)
            {
                var problem = Text(model.Notice.Title, 13, 18, "Danger");
                problem.Margin = new Thickness(0, 0, 0, 12);
                panel.Children.Add(problem);
                Announce(problem, model.Notice.Title);
            }

            var (name, nameError) = Field(panel, "Name", model.Identity?.Name ?? "");
            var (email, emailError) = Field(panel, "Email", model.Identity?.Email ?? "");
            var hint = Text("Commits show this email publicly. The noreply address keeps your real one private.", 12, 16, "TextMuted");
            hint.Margin = new Thickness(0, 0, 0, 12);
            panel.Children.Add(hint);

            void Save()
            {
                var badName = name.Text.Trim().Length == 0;
                var badEmail = !AccountService.IsEmail(email.Text.Trim());
                SetError(name, nameError, badName ? "Enter the name to show on commits." : null);
                SetError(email, emailError, badEmail ? "Enter a full email address, such as name@example.com." : null);
                if (badName || badEmail)
                {
                    (badName ? name : email).Focus();
                    return;
                }
                actions.SaveIdentity(new Identity(name.Text.Trim(), email.Text.Trim()));
            }

            var save = Command(model.Busy ? "Saving" : "Save", Save, true);
            save.IsDefault = true;
            var cancel = Command("Cancel", actions.Back);
            foreach (var control in new Control[] { name, email, save, cancel })
            {
                control.IsEnabled = !model.Busy;
            }
            panel.Children.Add(Buttons(save, cancel));
            return Wrap(panel);
        }

        private static StackPanel Wrap(UIElement child)
        {
            var panel = new StackPanel();
            panel.Children.Add(child);
            return panel;
        }

        private static (TextBox Box, TextBlock Error) Field(Panel panel, string label, string value)
        {
            var caption = new Label { Content = label, FontSize = 13, Padding = new Thickness(0, 0, 0, 4) };
            caption.SetResourceReference(Control.ForegroundProperty, "Text");
            var box = new TextBox { Text = value, MaxLength = 200 };
            box.SetResourceReference(FrameworkElement.StyleProperty, "Input");
            AutomationProperties.SetLabeledBy(box, caption);
            var error = Text("", 12, 16, "Danger");
            error.Visibility = Visibility.Collapsed;
            error.Margin = new Thickness(0, 4, 0, 0);
            var group = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            group.Children.Add(caption);
            group.Children.Add(box);
            group.Children.Add(error);
            panel.Children.Add(group);
            return (box, error);
        }

        private static void SetError(TextBox box, TextBlock error, string? message)
        {
            error.Text = message ?? "";
            error.Visibility = message == null ? Visibility.Collapsed : Visibility.Visible;
            box.SetResourceReference(Control.BorderBrushProperty, message == null ? "ControlLine" : "Danger");
            AutomationProperties.SetHelpText(box, message ?? "");
        }

        private static FrameworkElement NoticeBlock(Notice notice, bool busy)
        {
            var panel = new StackPanel { Margin = new Thickness(10, 10, 10, 12) };
            Announce(panel, notice.Text == null ? notice.Title : notice.Title + ". " + notice.Text);
            if (notice.Tone == Tone.Success)
            {
                panel.Margin = new Thickness(10, 8, 10, 8);
                panel.Children.Add(Text(notice.Title, 13, 18, "Success"));
                return panel;
            }
            panel.Children.Add(Text(notice.Title, brush: notice.Tone == Tone.Danger ? "Danger" : "Text", weight: FontWeights.SemiBold));
            if (notice.Text != null)
            {
                var detail = Text(notice.Text, 13, 18, "TextMuted");
                detail.Margin = new Thickness(0, 4, 0, 0);
                panel.Children.Add(detail);
            }
            if (notice.Buttons.Length > 0)
            {
                var row = Buttons(notice.Buttons.Select(b => Command(b.Label, b.Run, b.Primary)).ToArray());
                row.IsEnabled = !busy;
                row.Margin = new Thickness(0, 12, 0, 0);
                panel.Children.Add(row);
            }
            return panel;
        }

        private static Button AccountButton(AccountRow row, bool busy, IFlyoutActions actions)
        {
            var content = new DockPanel();
            content.Children.Add(BadgeIcon(row.Badge));
            var mark = row.Busy ? Spinner() : row.Active && !busy ? Check() : null;
            if (mark != null)
            {
                DockPanel.SetDock(mark, Dock.Right);
                content.Children.Add(mark);
            }
            var lines = new StackPanel { Margin = new Thickness(12, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            var login = Text(row.Login, weight: FontWeights.SemiBold, brush: null);
            var detail = Text(row.Detail, 12, 16, row.Danger ? "Danger" : "TextMuted");
            login.TextWrapping = detail.TextWrapping = TextWrapping.NoWrap;
            login.TextTrimming = detail.TextTrimming = TextTrimming.CharacterEllipsis;
            lines.Children.Add(login);
            lines.Children.Add(detail);
            content.Children.Add(lines);

            var button = new Button { Content = content, MinHeight = 52, IsEnabled = !busy };
            button.SetResourceReference(FrameworkElement.StyleProperty, "Row");
            button.MouseEnter += (_, _) => detail.SetResourceReference(TextBlock.ForegroundProperty, row.Danger ? "Danger" : "MutedHover");
            button.MouseLeave += (_, _) => detail.SetResourceReference(TextBlock.ForegroundProperty, row.Danger ? "Danger" : "TextMuted");
            button.Click += (_, _) => actions.Switch(row.Login);
            AutomationProperties.SetName(button, $"{row.Login}, {row.Detail}{(row.Active ? ", active account" : "")}");
            return button;
        }

        private static Button MenuButton(string glyph, string label, Action run, bool enabled)
        {
            var button = new Button { Content = Labelled(glyph, label), IsEnabled = enabled };
            AutomationProperties.SetName(button, label);
            button.SetResourceReference(FrameworkElement.StyleProperty, "Row");
            button.Click += (_, _) => run();
            return button;
        }

        // A Windows icon, centered under the account pictures, then the label.
        private static StackPanel Labelled(string glyph, string label)
        {
            var icon = new TextBlock
            {
                Text = glyph,
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 16,
                Width = 32,
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var text = Text(label, brush: null);
            text.Margin = new Thickness(12, 0, 0, 0);
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            panel.Children.Add(icon);
            panel.Children.Add(text);
            return panel;
        }

        private static Button Command(string label, Action run, bool primary = false)
        {
            var button = new Button { Content = label };
            button.SetResourceReference(FrameworkElement.StyleProperty, primary ? "Primary" : "Secondary");
            button.Click += (_, _) => run();
            return button;
        }

        private static WrapPanel Buttons(params Button[] buttons)
        {
            var panel = new WrapPanel();
            foreach (var button in buttons)
            {
                panel.Children.Add(button);
            }
            return panel;
        }

        private static FrameworkElement BadgeIcon(Badge badge)
        {
            var letter = new TextBlock
            {
                Text = badge.Letter,
                FontSize = 18,
                FontWeight = FontWeights.Bold,
                Foreground = Theme.Brush(Badges.Ink),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var icon = new Border
            {
                Width = 32,
                Height = 32,
                CornerRadius = new CornerRadius(8),
                Background = Theme.Brush(badge.Color),
                VerticalAlignment = VerticalAlignment.Center,
                Child = letter
            };
            if (badge.Picture != null)
            {
                icon.Child = new Border { Margin = new Thickness(2), CornerRadius = new CornerRadius(6), Background = Picture(badge.Picture) };
            }
            DockPanel.SetDock(icon, Dock.Left);
            return icon;
        }

        private static ImageBrush Picture(byte[] png)
        {
            using var stream = new MemoryStream(png);
            var image = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            var brush = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
            return brush;
        }

        private static FrameworkElement Progress(string label, Thickness margin)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = margin };
            panel.Children.Add(Spinner());
            var text = Text(label, 13, 18);
            text.Margin = new Thickness(8, 0, 0, 0);
            panel.Children.Add(text);
            return panel;
        }

        private static Path Line(string data, string brush, double width)
        {
            var path = new Path
            {
                Data = Geometry.Parse(data),
                Width = 16,
                Height = 16,
                StrokeThickness = width,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                VerticalAlignment = VerticalAlignment.Center
            };
            path.SetResourceReference(Shape.StrokeProperty, brush);
            return path;
        }

        private static Path Check() => Line("M3,8.5 L6.2,11.7 L13,4.8", "Text", 1.8);

        private static Path Spinner()
        {
            var ring = Line("M8,2 A6,6 0 1 1 2,8", "Accent", 2);
            if (SystemParameters.ClientAreaAnimation)
            {
                var turn = new RotateTransform(0, 8, 8);
                ring.RenderTransform = turn;
                ring.Loaded += (_, _) => turn.BeginAnimation(RotateTransform.AngleProperty,
                    new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1)) { RepeatBehavior = RepeatBehavior.Forever });
            }
            return ring;
        }

        private static Border Divider()
        {
            var line = new Border { Height = 1, Margin = new Thickness(0, 6, 0, 6) };
            line.SetResourceReference(Border.BackgroundProperty, "Line");
            return line;
        }

        private static TextBlock Text(string text, double size = 14, double lineHeight = 20, string? brush = "Text", FontWeight? weight = null)
        {
            var block = new TextBlock
            {
                Text = text,
                FontSize = size,
                LineHeight = lineHeight,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                TextWrapping = TextWrapping.Wrap
            };
            if (weight != null)
            {
                block.FontWeight = weight.Value;
            }
            if (brush != null)
            {
                block.SetResourceReference(TextBlock.ForegroundProperty, brush);
            }
            return block;
        }

        // Has screen readers speak the message when it appears.
        private static void Announce(FrameworkElement element, string message)
        {
            AutomationProperties.SetName(element, message);
            AutomationProperties.SetLiveSetting(element, AutomationLiveSetting.Assertive);
            element.Loaded += (_, _) =>
            {
                var peer = new FrameworkElementAutomationPeer(element);
                peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            };
        }
    }
}
