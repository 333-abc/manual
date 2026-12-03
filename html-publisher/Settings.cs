using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace HtmlPublisher
{
    internal sealed class Settings
    {
        public string Repository = "333-abc/manual";
        public string ProtectedToken = "";
        public bool UseGitLogin = true;
        public string LastCommit = "";
        public string LastCategory = "通信资料";

        private static string FileName
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "HTML文库发布器.settings.json"); }
        }

        public static Settings Load()
        {
            if (!File.Exists(FileName)) return new Settings();
            return new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(FileName, Encoding.UTF8)) ?? new Settings();
        }

        public void Save()
        {
            string temporary = FileName + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, new JavaScriptSerializer().Serialize(this), new UTF8Encoding(false));
                if (File.Exists(FileName)) File.Replace(temporary, FileName, null);
                else File.Move(temporary, FileName);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        public string ReadToken()
        {
            if (string.IsNullOrEmpty(ProtectedToken)) return "";
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(ProtectedToken), null, DataProtectionScope.CurrentUser));
        }

        public void SetToken(string token)
        {
            ProtectedToken = token.Length == 0 ? "" : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(token), null, DataProtectionScope.CurrentUser));
        }
    }

    internal static class GitLogin
    {
        public static async Task<string> ReadTokenAsync(CancellationToken stop)
        {
            string git = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "cmd", "git.exe");
            if (!File.Exists(git)) git = "git.exe";
            var start = new ProcessStartInfo(git, "-c credential.interactive=never credential fill")
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
            };
            start.EnvironmentVariables["GIT_TERMINAL_PROMPT"] = "0";
            start.EnvironmentVariables["GCM_INTERACTIVE"] = "Never";
            start.EnvironmentVariables["GIT_ASKPASS"] = "";
            using (var process = new Process { StartInfo = start })
            {
                try { process.Start(); }
                catch (System.ComponentModel.Win32Exception) { throw new InvalidOperationException("没有找到 Git。请在「授权设置」中填写有仓库写入权限的 GitHub Token。"); }
                try
                {
                    var output = process.StandardOutput.ReadToEndAsync();
                    var error = process.StandardError.ReadToEndAsync();
                    await process.StandardInput.WriteAsync("protocol=https\nhost=github.com\n\n");
                    process.StandardInput.Close();
                    var watch = Stopwatch.StartNew();
                    while (!process.HasExited)
                    {
                        if (watch.Elapsed > TimeSpan.FromSeconds(20)) throw new TimeoutException("读取本机 GitHub 授权超时。可在「授权设置」中改用 Token。");
                        await Task.Delay(100, stop);
                    }
                    string text = await output;
                    await error;
                    if (process.ExitCode == 0)
                    {
                        foreach (string line in text.Split('\n'))
                            if (line.StartsWith("password=", StringComparison.Ordinal) && line.Length > 9)
                                return line.Substring(9).TrimEnd('\r');
                    }
                    throw new InvalidOperationException("没有读取到本机 GitHub 授权。请先用 Git 登录，或在「授权设置」中填写 Token。");
                }
                finally
                {
                    if (!process.HasExited) { try { process.Kill(); } catch (InvalidOperationException) { } }
                }
            }
        }
    }
}
