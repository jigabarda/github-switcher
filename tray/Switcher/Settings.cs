using System;
using System.Reflection;
using Microsoft.Win32;

namespace Switcher
{
    /// <summary>The two things the app remembers itself. Identities live in the Git config.</summary>
    internal static class Settings
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AppKey = @"Software\GitHubAccountSwitcher";
        private const string Name = "GitHubAccountSwitcher";

        private static string Command => $"\"{Assembly.GetExecutingAssembly().Location}\"";

        public static bool StartsWithWindows
        {
            get
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return string.Equals(key?.GetValue(Name) as string, Command, StringComparison.OrdinalIgnoreCase);
            }
            set
            {
                using var key = Registry.CurrentUser.CreateSubKey(RunKey);
                if (value)
                {
                    key.SetValue(Name, Command);
                }
                else
                {
                    key.DeleteValue(Name, throwOnMissingValue: false);
                }
            }
        }

        /// <summary>Account names in the order first seen, so each keeps its place and color.</summary>
        public static string[] AccountOrder
        {
            get
            {
                using var key = Registry.CurrentUser.OpenSubKey(AppKey);
                return key?.GetValue("Accounts") as string[] ?? Array.Empty<string>();
            }
            set
            {
                using var key = Registry.CurrentUser.CreateSubKey(AppKey);
                key.SetValue("Accounts", value, RegistryValueKind.MultiString);
            }
        }
    }
}
