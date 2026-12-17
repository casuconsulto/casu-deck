using System;
using System.Diagnostics;
using System.Threading.Tasks;

namespace LaplayaWpf.Services
{
    // vim :!cmd (oz dec 17): local user-typed command
    // only -- no approval card, he typed it in his own
    // composer. default shell wsl; [ui] vim_shell =
    // wsl|powershell|cmd|<exe path>. output capped,
    // timeout 30s, stdout+stderr returned for status
    // line or :r !cmd insert.
    public static class VimShell
    {
        public static async Task<string> RunAsync(
            string shell, string command)
        {
            if (string.IsNullOrWhiteSpace(command))
                return "no command";
            var psi = new ProcessStartInfo
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            switch ((shell ?? "wsl").Trim()
                        .ToLowerInvariant())
            {
                case "powershell":
                case "pwsh":
                    psi.FileName = "powershell.exe";
                    psi.ArgumentList.Add("-NoProfile");
                    psi.ArgumentList.Add("-Command");
                    psi.ArgumentList.Add(command);
                    break;
                case "cmd":
                    psi.FileName = "cmd.exe";
                    psi.ArgumentList.Add("/c");
                    psi.ArgumentList.Add(command);
                    break;
                case "wsl":
                case "":
                    psi.FileName = "wsl.exe";
                    psi.ArgumentList.Add("bash");
                    psi.ArgumentList.Add("-lc");
                    psi.ArgumentList.Add(command);
                    break;
                default:
                    psi.FileName = shell.Trim();
                    psi.ArgumentList.Add("-lc");
                    psi.ArgumentList.Add(command);
                    break;
            }
            try
            {
                using var proc = Process.Start(psi);
                if (proc == null) return "shell failed to start";
                var outTask = proc.StandardOutput
                    .ReadToEndAsync();
                var errTask = proc.StandardError
                    .ReadToEndAsync();
                var done = await Task.WhenAny(
                    proc.WaitForExitAsync(),
                    Task.Delay(30000));
                if (done is Task delay &&
                    !proc.HasExited)
                {
                    try { proc.Kill(true); } catch { }
                    return "shell timed out after 30s";
                }
                string output = (await outTask).TrimEnd();
                string err = (await errTask).TrimEnd();
                if (output.Length > 8000)
                    output = output.Substring(0, 8000) +
                        "\n[truncated]";
                if (err != "")
                    output = output == "" ? err
                        : output + "\n" + err;
                return output == ""
                    ? $"exit {proc.ExitCode}" : output;
            }
            catch (Exception ex)
            {
                return "shell error: " + ex.Message;
            }
        }
    }
}
