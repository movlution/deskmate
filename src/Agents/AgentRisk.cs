using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Deskmate
{
    // Requests that always need a fresh yes
    static class AgentRisk
    {
        const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        const string Argument = """(?>"[^"\r\n]*"|'[^'\r\n]*'|[^\s"'|;&<>]+)""";
        const string Arguments = "(?:[ \t]+" + Argument + ")*";
        const string PowerShellExe = @"(?:pwsh|powershell)(?:\.exe)?";
        const string PowerShellCommand = """(?:"(?:[^"\r\n]*[\\/])?""" + PowerShellExe + "\"" + """|'(?:[^'\r\n]*[\\/])?""" +
            PowerShellExe + """'|(?:[^\s"'|;&<>]*[\\/])?""" + PowerShellExe + ")";
        const string PriorCommand = """(?:(?>"[^"\r\n]*"|'[^'\r\n]*'|[^"']))*?[|;&\r\n]""";
        const string CommandStart = "^(?:" + PriorCommand + """)?\s*(?:(?:sudo|command|exec|call|cmd(?:\.exe)?\s+/c|""" + PowerShellCommand +
            Arguments + """\s+-(?:c|command)|(?:sh|bash|zsh)\s+-c)\s+["']?)*""";
        const string EndArgument = @"(?=\s|[|;&<>'""]|$)";
        const string Downloader = @"(?:curl|wget|iwr|invoke-webrequest)(?:\.exe)?";
        const string OutputFile = """(?:"(?:\.[\\/])?(?<file>[^"\r\n]+)"|'(?:\.[\\/])?(?<file>[^'\r\n]+)'|(?:\.[\\/])?(?<file>[^\s"'|;&<>]+))""";
        const string RunFile = """(?:"(?:\.[\\/])?\k<file>"|'(?:\.[\\/])?\k<file>'|(?:\.[\\/])?\k<file>)""";

        static readonly Regex Wipe = new Regex(CommandStart + "(?:" +
            @"(?:rd|rmdir|del|erase)" + Arguments + @"\s+/s" + EndArgument + "|" +
            @"(?:remove-item|ri|del|erase|rm)(?:\.exe)?" + Arguments + @"\s+-(?:r|re|rec|recurse|fo|force)" + EndArgument + "|" +
            @"rm(?:\.exe)?" + Arguments + @"\s+-(?:[dfirvw]*r[dfirvw]*|-recursive)" + EndArgument + "|" +
            @"git\s+clean\s+-\w*f|git\s+reset\s+--hard\b|format(?:-volume)?\s+[a-z]:|diskpart\b|mkfs\b|dd\s+if=)", I);

        static readonly Regex FetchRun = new Regex(CommandStart + "(?:" +
            @"(?:curl|wget|iwr|irm|invoke-webrequest|invoke-restmethod)(?:\.exe)?" + Arguments +
                @"\s*\|\s*(?:sudo\s+)?(?:(?:sh|bash|zsh|iex|invoke-expression|pwsh|powershell)\b|(?:python3?|node)(?:\s+-)?\s*(?:$|[;&|]))|" +
            @"(?:iex|invoke-expression)\s*\(\s*(?:new-object|iwr|irm|invoke-)|" +
            PowerShellCommand + Arguments + @"\s+-(?:e|ec|en|enc|enco|encod|encode|encoded|encodedcommand)\s+" + Argument + "|" +
            Downloader + Arguments + @"\s+(?:-o|-outfile)\s+" + OutputFile + Arguments +
                @"\s*(?:;|&&|\|)\s*(?:&\s*|(?:sh|bash|zsh|python3?|node)(?:\.exe)?(?:[ \t]+-[\w-]*)*\s+|" +
                PowerShellCommand + "(?:" + Arguments + @"\s+-(?:file|f))?\s+|cmd(?:\.exe)?\s+/c\s+|(?:start-process|call)\s+(?:-filepath\s+)?)?" +
                RunFile + EndArgument + ")", I);

        static readonly Regex SecretPath = new Regex("""(^|[\\/\s"'=])(\.env(?!\.(example|sample|template|dist)\b)(\.[\w-]+)?|id_rsa|id_ed25519|id_ecdsa|[\w-]+\.pem|[\w-]+\.key|\.npmrc|\.pypirc|\.netrc|\.git-credentials|\.?credentials\.json|kulia\.session|groq\.key|[\w.*-]+\.vault|ingat\.db|api\.json)($|[\s"';|&<>])|[\\/]\.ssh[\\/]|[\\/]\.aws[\\/]""", I);
        static readonly Regex SettingsPath = new Regex("""(?:^|[\s"'=])""" +
            Regex.Escape(Settings.Dir.Replace('\\', '/').TrimEnd('/')) + """(?=$|[/\s"';|&<>])""", I);
        static readonly Regex EnvDump = new Regex(CommandStart + "(?:" +
            @"printenv(?:\.exe)?" + EndArgument + "|" +
            @"(?:get-childitem|gci|dir|ls)" + Arguments + """\s+["']?env:(?=$|[\\/\s|;&<>'"])|""" +
            @"env(?:\.exe)?\s*(?:\|(?!\|)|(?:\d?>)))", I);
        static readonly Regex ForcePush = new Regex(CommandStart + @"git\s+push" + Arguments +
            @"\s+(?:--force|-f|--force-with-lease)" + EndArgument, I);

        static readonly HashSet<string> ShellTools = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "bash", "powershell", "shell", "run_command", "execute_command", "terminal" };

        static bool IsSecretPath(string path)
        {
            return SecretPath.IsMatch(path) || SettingsPath.IsMatch(path.Replace('\\', '/'));
        }

        // Short reason, or null when ordinary
        public static string Of(string tool, Dictionary<string, object> input)
        {
            if (input == null) return null;
            if (ShellTools.Contains(tool))
            {
                string cmd = Json.Str(input, "command");
                if (cmd.Length == 0) cmd = Json.Str(input, "cmd");
                if (cmd.Length > 0)
                {
                    if (Wipe.IsMatch(cmd)) return Lang.T("hapus massal");
                    if (FetchRun.IsMatch(cmd)) return Lang.T("unduh lalu jalankan");
                    if (IsSecretPath(cmd) || EnvDump.IsMatch(cmd)) return Lang.T("menyentuh rahasia");
                    if (ForcePush.IsMatch(cmd)) return Lang.T("push paksa");
                    return null;
                }
            }
            if (tool == "apply_patch")
            {
                foreach (var pf in DiffBuilder.PatchFiles(input))
                    if (IsSecretPath(pf)) return Lang.T("menyentuh rahasia");
                return null;
            }
            string path = Json.Str(input, "file_path");
            if (path.Length == 0) path = Json.Str(input, "notebook_path");
            if (path.Length > 0 && IsSecretPath(path)) return tool == "Read" ? Lang.T("membaca rahasia") : Lang.T("menyentuh rahasia");
            return null;
        }
    }
}
