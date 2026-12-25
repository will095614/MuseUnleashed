// TextMask.cs - Best-effort masking of passwords, tokens, and keys before text is logged, shown, or
// copied. Shared by MuseUnleashed-Setup.exe and MuseBridgeTray.exe.
// MuseBridge/JupyterConfig/text_mask.py implements the same rules for the command history, and
// tests/test_command_history.py runs both on the same samples, so change them together.
// Keep all comments and identifiers in English.

using System;
using System.Text.RegularExpressions;

namespace MuseUi
{
    static class TextMask
    {
        const string Names =
            @"(?:hashed_password|pass(?:word|wd|phrase|code)|pwd|api[_-]?key|access[_-]?key|secret[_-]?key|" +
            @"private[_-]?key|auth[_-]?key|client[_-]?secret|secret|token)";
        const string Dq = @"""[^""\\\r\n]*(?:\\.[^""\\\r\n]*)*""?";
        const string Sq = @"'[^'\\\r\n]*(?:\\.[^'\\\r\n]*)*'?";
        // A bare value may not be a function call or an index such as open(...) or os.environ[...].
        const string Bare = @"(?![A-Za-z_][\w.]*[(\[])[^\s""'&;,})]+";
        const string Value = "(?:" + Dq + "|" + Sq + "|" + Bare + ")";

        class Rule
        {
            public Regex Pattern;
            public string Replacement; // null: keep the name and quotes, hide the value
        }

        static Rule Make(string pattern, bool ignoreCase, string replacement)
        {
            RegexOptions opt = RegexOptions.Compiled | RegexOptions.CultureInvariant;
            if (ignoreCase) opt |= RegexOptions.IgnoreCase;
            return new Rule { Pattern = new Regex(pattern, opt, TimeSpan.FromSeconds(3)), Replacement = replacement };
        }

        static readonly Rule[] Rules = new Rule[]
        {
            // Private key blocks, also when the end is missing.
            Make(@"-----BEGIN [A-Z ]*PRIVATE KEY-----[\s\S]*?(?:-----END [A-Z ]*PRIVATE KEY-----|(?![\s\S]))", false, "(private key hidden)"),
            // Password hashes.
            Make(@"(?:argon2:)?\$argon2(?:id|i|d)\$[^\s""'&;}]+", true, "argon2:***"),
            // https://user:password@host and https://long-token@host
            Make(@"(\b[a-z][a-z0-9+.-]{0,20}://[^\s/:@""']{0,200}:)([^\s/@""']+)(?=@)", true, "$1***"),
            Make(@"(\b[a-z][a-z0-9+.-]{0,20}://)([^\s/:@""']{20,})(?=@)", true, "$1***"),
            // Tokens that are recognizable on their own.
            Make(@"\b(?:gh[pousr]_[A-Za-z0-9]{16,}|github_pat_[A-Za-z0-9_]{20,}|glpat-[A-Za-z0-9_-]{16,}|" +
                @"sk-[A-Za-z0-9_-]{16,}|AIza[A-Za-z0-9_-]{30,}|ya29\.[A-Za-z0-9_-]{16,}|xox[abprs]-[A-Za-z0-9-]{10,}|" +
                @"(?:AKIA|ASIA)[A-Z0-9]{16}|tskey-[A-Za-z0-9-]{8,}|npm_[A-Za-z0-9]{30,}|pypi-[A-Za-z0-9_-]{20,}|" +
                @"hf_[A-Za-z0-9]{20,}|eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{4,})", false, "***"),
            // Authorization: <scheme> <value>, and "Bearer <value>" anywhere.
            Make(@"(authorization[""']?\s*[:=]\s*(?:[fFrRbBuU]{0,2}[""'])?\s*(?:[A-Za-z]+\s+)?)([^\s""',;}]+)", true, "$1***"),
            Make(@"(\bBearer\s+)([A-Za-z0-9._~+/=-]{8,})", true, "$1***"),
            // name = value, name: value, "name": "value", name == value, $Name -eq value
            Make("(" + Names + @"[""']?(?:\s*:\s*(?:str|bytes|string|Optional\[\w+\]|(?:str|bytes)\s*\|\s*None)(?=\s*=))?" +
                @"(?:\s*(?:=>|:=|==|!=|=|:)\s*|\s+-(?:eq|ne)\s+)" +
                @"(?:[fFrRbBuU]{1,2}(?=[""']))?)(" + Value + ")", true, null),
            // --password value, -Token value, /password value. An option starts a word, which also keeps
            // the search fast on long runs of hyphens.
            Make(@"((?<![A-Za-z0-9-])(?:--?|/)[A-Za-z0-9-]{0,40}?" + Names + @"\s+)(?!-)(" + Value + ")", true, null),
            // ["--password", "value"]
            Make(@"((?<![A-Za-z0-9-])--?[A-Za-z0-9-]{0,40}?" + Names + @"[""']\s*,\s*[fFrRbBuU]{0,2})(" + Dq + "|" + Sq + ")", true, null),
            // Commands that take a secret without naming it.
            Make(@"(\bConvertTo-SecureString\s+(?:-String\s+)?)(?!-)(" + Value + ")", true, null),
            Make(@"(\bsetx\s+[""']?\w{0,60}?" + Names + @"\w{0,20}[""']?\s+)(" + Value + ")", true, null),
            Make(@"(\bnet(?:\.exe)?\s+user\s+[^\s/]+\s+)(?!/)(" + Value + ")", true, null),
            Make(@"(\s/rp\s+)(" + Value + ")", true, null),
            Make(@"((?:\s|^)(?:-u|--user)\s+[""']?[^\s:""'/\\]{1,100}:)([^\s""']+)", true, "$1***")
        };

        static string Hide(Match m)
        {
            string head = m.Groups[1].Value, value = m.Groups[2].Value;
            char first = value[0];
            string quote = (first == '"' || first == '\'') ? first.ToString() : "";
            if (quote.Length > 0 && (value == quote || value == quote + quote)) return m.Value;
            return head + quote + "***" + quote;
        }

        public static string Mask(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            try
            {
                foreach (Rule r in Rules)
                    text = r.Replacement == null ? r.Pattern.Replace(text, new MatchEvaluator(Hide)) : r.Pattern.Replace(text, r.Replacement);
                return text;
            }
            catch (RegexMatchTimeoutException)
            {
                // Never fall back to showing text that could not be checked.
                return "(hidden: this text took too long to check for secrets)";
            }
        }
    }
}
