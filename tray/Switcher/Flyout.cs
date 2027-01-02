using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace Switcher
{
    /// <summary>The menu window: placement above the taskbar, theme, and dismissal.</summary>
    internal sealed class Flyout : Window
    {
        private const double Gap = 12;
        private readonly ScrollViewer scroller = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        private readonly IFlyoutActions actions;
        private DateTime hiddenAt;

        public Flyout(IFlyoutActions actions)
        {
            this.actions = actions;
            Title = "GitHub Account Switcher";
            Width = 320;
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = Top = -10_000;
            Content = scroller;
            KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
            KeyboardNavigation.SetDirectionalNavigation(this, KeyboardNavigationMode.Cycle);
            SetResourceReference(BackgroundProperty, "Surface");
            ApplyTheme();

            SizeChanged += (_, _) => Place();
            Deactivated += (_, _) =>
            {
                if (!StaysOpen)
                {
                    Close(byUser: false);
                }
            };
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key != Key.Escape)
                {
                    return;
                }
                e.Handled = true;
                if (Page == Page.Identity)
                {
                    actions.Back();
                }
                else
                {
                    Close(byUser: true);
                }
            };
        }

        /// <summary>Keeps the sign-in code in view while the browser has the focus.</summary>
        public bool StaysOpen { get; set; }

        private Page Page { get; set; }

        /// <summary>True when the click that opens the menu is the one that just closed it.</summary>
        public bool JustClosed => DateTime.UtcNow - hiddenAt < TimeSpan.FromMilliseconds(300);

        public void ApplyTheme()
        {
            Resources.MergedDictionaries.Clear();
            Resources.MergedDictionaries.Add(Theme.Create(Theme.IsLight, SystemParameters.HighContrast));
            ApplyFrame();
        }

        public void Update(FlyoutModel model)
        {
            var hadFocus = IsKeyboardFocusWithin;
            var changedPage = Page != model.Page;
            Page = model.Page;
            scroller.Content = FlyoutView.Build(model, actions);
            if (IsVisible && (hadFocus || changedPage))
            {
                FocusFirst();
            }
        }

        public void Open()
        {
            Show();
            Place();
            Activate();
            SetForegroundWindow(new WindowInteropHelper(this).Handle);
            FocusFirst();
        }

        private void Close(bool byUser)
        {
            hiddenAt = byUser ? DateTime.MinValue : DateTime.UtcNow;
            Hide();
        }

        public void Dismiss() => Close(byUser: true);

        private void FocusFirst() => Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (Page == Page.Identity)
            {
                scroller.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            }
            else
            {
                Focusable = true;
                Focus(); // Tab and the arrow keys start from the top, without a ring on a row nobody chose.
            }
        }));

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            var handle = new WindowInteropHelper(this).Handle;
            SetWindowLong(handle, -20, GetWindowLong(handle, -20) | 0x80); // Leaves the menu out of Alt+Tab.
            ApplyFrame();
        }

        private void ApplyFrame()
        {
            var handle = new WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero)
            {
                return;
            }
            // Windows 11 draws the rounded corners, edge, and shadow. Earlier versions ignore this.
            var round = 2;
            DwmSetWindowAttribute(handle, 33, ref round, sizeof(int));
            var color = ((System.Windows.Media.SolidColorBrush)FindResource("Line")).Color;
            var edge = color.R | color.G << 8 | color.B << 16;
            DwmSetWindowAttribute(handle, 34, ref edge, sizeof(int));
        }

        private void Place()
        {
            var handle = new WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero || ActualHeight <= 0)
            {
                return;
            }
            var area = Forms.Screen.PrimaryScreen.WorkingArea;
            var bounds = Forms.Screen.PrimaryScreen.Bounds;
            SetWindowPos(handle, IntPtr.Zero, area.Left, area.Top, 0, 0, 0x0001 | 0x0004 | 0x0010); // On the right screen before reading its scale.
            var scale = System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX;
            MaxHeight = Math.Max(200, area.Height / scale - Gap * 2);
            var gap = (int)Math.Round(Gap * scale);
            var x = area.Left > bounds.Left ? area.Left + gap : area.Right - gap - (int)Math.Round(ActualWidth * scale);
            var y = area.Top > bounds.Top ? area.Top + gap : area.Bottom - gap - (int)Math.Round(ActualHeight * scale);
            SetWindowPos(handle, IntPtr.Zero, x, y, 0, 0, 0x0001 | 0x0004 | 0x0010);
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr window);

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr window, int index);

        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr window, int index, int value);
    }
}
