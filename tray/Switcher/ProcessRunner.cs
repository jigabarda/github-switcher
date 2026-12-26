using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Switcher
{
    internal sealed class ProgramMissingException : Exception
    {
        public ProgramMissingException(string program) : base($"{program} is not installed.") => Program = program;
        public string Program { get; }
    }

    internal sealed class ProcessRunner : IRunner
    {
        private const int TimeoutMs = 15_000;

        public Task<string> Git(string[] args, string? directory = null) => Run(Find("git.exe", "Git", @"Git\cmd"), args, directory);

        public Task<string> Gh(string[] args) => Run(Find("gh.exe", "GitHub CLI", "GitHub CLI"), args, null);

        // Full paths only: a bare name would also be looked up in the current folder.
        private static string Find(string file, string program, string installFolder)
        {
            var folders = new List<string>();
            var programFiles = Environment.GetEnvironmentVariable("ProgramW6432")
                ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            folders.Add(Path.Combine(programFiles, installFolder));
            // Read again each time, so a program installed while this runs is found.
            foreach (var target in new[] { EnvironmentVariableTarget.Process, EnvironmentVariableTarget.Machine, EnvironmentVariableTarget.User })
            {
                folders.AddRange((Environment.GetEnvironmentVariable("PATH", target) ?? "").Split(';'));
            }
            foreach (var folder in folders.Select(f => Environment.ExpandEnvironmentVariables(f.Trim().Trim('"'))))
            {
                if (folder.Length > 2 && folder.IndexOfAny(Path.GetInvalidPathChars()) < 0
                    && (folder[1] == ':' || folder.StartsWith(@"\\", StringComparison.Ordinal))
                    && File.Exists(Path.Combine(folder, file)))
                {
                    return Path.Combine(folder, file);
                }
            }
            throw new ProgramMissingException(program);
        }

        private static ProcessStartInfo StartInfo(string file, string[] args, string? directory)
        {
            var info = new ProcessStartInfo(file, string.Join(" ", args.Select(Quote)))
            {
                WorkingDirectory = directory ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            info.EnvironmentVariables["GH_PROMPT_DISABLED"] = "1";
            info.EnvironmentVariables["GH_NO_UPDATE_NOTIFIER"] = "1";
            info.EnvironmentVariables["GIT_TERMINAL_PROMPT"] = "0";
            info.EnvironmentVariables["NO_COLOR"] = "1";
            return info;
        }

        /// <summary>Quotes one argument the way Windows programs split their command line.</summary>
        internal static string Quote(string value)
        {
            if (value.Length > 0 && value.IndexOfAny(new[] { ' ', '\t', '\n', '\v', '"' }) < 0)
            {
                return value;
            }
            var escaped = Regex.Replace(value, @"(\\*)""", @"$1$1\""");
            return "\"" + Regex.Replace(escaped, @"(\\+)\z", "$1$1") + "\"";
        }

        private static async Task<string> Run(string file, string[] args, string? directory)
        {
            using var process = Process.Start(StartInfo(file, args, directory))!;
            process.StandardInput.Close();
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            if (!await Task.Run(() => process.WaitForExit(TimeoutMs)))
            {
                Kill(process);
                throw new CommandException(-1, $"{Path.GetFileNameWithoutExtension(file)} took too long to answer.");
            }
            var text = (await output).Trim();
            return process.ExitCode == 0 ? text : throw new CommandException(process.ExitCode, (await error).Trim());
        }

        /// <summary>Signs in through the browser. Reports the one-time code, then waits for GitHub.</summary>
        public async Task SignIn(Action<string> onCode, CancellationToken cancel)
        {
            var args = new[] { "auth", "login", "--hostname", "github.com", "--git-protocol", "https", "--skip-ssh-key", "--web" };
            using var process = Process.Start(StartInfo(Find("gh.exe", "GitHub CLI", "GitHub CLI"), args, null))!;
            using var stop = cancel.Register(() => Kill(process));
            process.StandardInput.Close();
            var output = process.StandardOutput.ReadToEndAsync();
            var last = "";
            var reported = false;
            while (await process.StandardError.ReadLineAsync() is { } line)
            {
                var code = FindCode(line);
                if (code != null && !reported)
                {
                    reported = true;
                    onCode(code);
                }
                else if (line.Trim().Length > 0)
                {
                    last = line.Trim();
                }
            }
            await output;
            await Task.Run(() => process.WaitForExit());
            cancel.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
            {
                throw new CommandException(process.ExitCode, last);
            }
        }

        internal static string? FindCode(string line)
        {
            var match = Regex.Match(line, @"\b[A-Z0-9]{4}-[A-Z0-9]{4}\b");
            return match.Success && line.IndexOf("code", StringComparison.OrdinalIgnoreCase) >= 0 ? match.Value : null;
        }

        private static void Kill(Process process)
        {
            try
            {
                process.Kill();
            }
            catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // It already ended.
            }
        }
    }
}
