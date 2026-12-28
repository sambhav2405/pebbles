using System.Text.RegularExpressions;
using Pebbles.Models;

namespace Pebbles.Services;

public static class Scrubber
{
    private const RegexOptions O = RegexOptions.Compiled | RegexOptions.CultureInvariant;
    private const RegexOptions I = O | RegexOptions.IgnoreCase;
    private record Rule(string Name, Regex Rx, string To, int Vault = -1); // Vault: capture group to keep, -1 = only hide

    private static readonly Rule[] Rules =
    {
        new("", new(@"data:[\w/+.-]+;base64,[A-Za-z0-9+/=]+", O), "[image]"),
        new("Private key", new(@"-----BEGIN [A-Z ]*PRIVATE KEY-----.*?(?:-----END [A-Z ]*PRIVATE KEY-----|\z)", O | RegexOptions.Singleline), "[hidden private key]", 0),
        new("Azure key", new(@"(?<=(?:AccountKey|SharedAccessKey)=)[A-Za-z0-9+/=]{30,}", O), "[hidden key]", 0),
        new("", new(@"(?<![\w/])[A-Za-z0-9+/]{120,}={0,2}", O), "[data]"),
        new("Login token", new(@"\beyJ[\w-]{10,}\.[\w-]{10,}(?:\.[\w-]+)?", O), "[hidden token]", 0),
        new("Anthropic key", new(@"\bsk-ant-[\w-]{16,}", O), "[hidden key]", 0),
        new("OpenAI key", new(@"\bsk-[\w-]{16,}", O), "[hidden key]", 0),
        new("API key", new(@"\b(?:pk|rk|sk|gsk|xai|re|hf|npm|glpat|shpat|dop_v1|nvapi|tvly|r8|whsec|rzp_live|rzp_test|sbp|vcp|vca|sb_secret|figd|pplx|csk|cfut|cfat|cfk|ntn|lin_api|pypi)[-_][A-Za-z0-9_-]{14,}", O), "[hidden key]", 0),
        new("GitHub token", new(@"\b(?:gh[pousr]_|github_pat_)[A-Za-z0-9_]{20,}", O), "[hidden key]", 0),
        new("Google key", new(@"\bAIza[\w-]{30,}|\bAQ\.[\w-]{20,}|\bya29\.[\w-]{20,}|\bGOCSPX-[\w-]{15,}", O), "[hidden key]", 0),
        new("AWS key", new(@"\b(?:AKIA|ASIA)[A-Z0-9]{16}\b", O), "[hidden key]", 0),
        new("Slack token", new(@"\bxox[abeprs]-[\w-]{10,}", O), "[hidden key]", 0),
        new("Telegram bot token", new(@"(?<!\d)\d{8,11}:AA[\w-]{30,}", O), "[hidden key]", 0),
        new("Database or site password", new(@"(?<=\w://[^\s:/@]{1,80}:)[^\s@/]{3,}(?=@)", O), "[hidden]", 0),
        new("Bearer token", new(@"(?<=\bbearer\s{1,3})[\w.~+/=-]{16,}", I), "[hidden token]", 0),
        new("Password or key", new(@"((?<![\w-])[\w-]{0,30}?(?:api[_ -]?key|secret|token|passw(?:or)?d|passcode|pwd|private[_ -]?key|access[_ -]?key|otp|cvv|upi pin)[\w-]{0,30}[""'`*]*\s*(?:is\b|hai\b|:|=>|=|->)\s*[""'`*]*)((?=[^\s""'`]*[\d@#$!%&*])(?!\[hidden)[^\s""'`,;<>()\[\]{}]{6,})", I), "$1[hidden]", 2),
        new("Password", new(@"(\b(?:password|passwd|pwd|pass|passcode|पासवर्ड)\b[^\w\n\[]{0,6}(?:(?:is|hai|h|ye|yeh|to|rkhna|rakhna|है|ये)\b[^\w\n\[]{0,4}){0,2})((?=[^\s""'`]*\d)[^\s""'`,;<>\[\]()]{6,})", I), "$1[hidden]", 2),
        new("", new(@"(?<![A-Za-z0-9])(?=[A-Za-z0-9]*[a-z])(?=[A-Za-z0-9]*[A-Z])(?=(?:[A-Za-z]*\d){2})[A-Za-z0-9]{24,}(?![A-Za-z0-9])", O), "[hidden id]"),
        new("", new(@"\b[0-9a-f]{40,128}\b", O), "[hidden id]"),
        new("", new(@"[A-Za-z]:[\\/][^\s""'`<>|*?]{0,160}(?:[\\/]\.?(?:keys?|secrets?|ssh)[\\/][^\s""'`<>|*?]+|\.(?:pem|ppk|pfx|p12|key|jks|keystore)\b)", I), "[key file]"),
        new("", new(@"(?<![\w.])[\w\\/.-]*(?:[\w-]\.(?:pem|ppk|pfx|p12|jks)\b|ssh-key[\w.-]*\.key\b)", I), "[key file]"),
        new("", new(@"(?<![\w.+-])[\w.+-]{2,64}@[\w-]{2,}(?:\.[\w-]{2,})+", O), "[email]"),
        new("", new(@"(?<!\d)(?:\d{4}[ -]){3}\d{4}(?!\d)|(?<!\d)[2-9]\d{3}[ -]\d{4}[ -]\d{4}(?!\d)|\b[A-Z]{5}\d{4}[A-Z]\b", O), "[hidden number]"),
        new("", new(@"(?<![\w.])(?:\+91[ -]?)?[6-9]\d{4}[ -]?\d{5}(?![\w.])", O), "[phone]"),
    };
    private static readonly Regex Private = new(@"<private>.*?(?:</private>|\z)", I | RegexOptions.Singleline);
    private static readonly Regex Ip = new(@"(?<![\w.])(?:(?:25[0-5]|2[0-4]\d|1?\d?\d)\.){3}(?:25[0-5]|2[0-4]\d|1?\d?\d)(?![\w.])", O);
    private static readonly Regex UserDir = new(@"([A-Za-z]:[\\/]+Users[\\/]+|/Users/|/home/|C--Users-)[^\\/\s""'`<>|:-]+", I);

    public static string Clean(string s, List<VaultSecret>? found = null, string source = "", DateTime when = default, bool keepContacts = false)
    {
        if (string.IsNullOrEmpty(s)) return "";
        s = Private.Replace(s, "[private]");
        foreach (var r in Rules)
        {
            if (keepContacts && (r.To == "[email]" || r.To == "[phone]")) continue;
            if (r.Vault < 0 || found == null) { s = r.Rx.Replace(s, r.To); continue; }
            s = r.Rx.Replace(s, m =>
            {
                var v = m.Groups[r.Vault].Value.TrimEnd('.', ')', '*', '\\'); v = Regex.Split(v, @"\\+[nrt](?![a-z])")[0];
                if (Worth(v)) found.Add(new VaultSecret { Label = r.Name, Category = r.Name, Value = v, Source = source, AddedAt = when == default ? DateTime.Now : when });
                return r.To.Replace("$1", r.Vault == 2 ? m.Groups[1].Value : "");
            });
        }
        s = Columns(s, found, source, when);
        return Ip.Replace(s, m => m.Value.StartsWith("127.") || m.Value.StartsWith("0.") || m.Value.StartsWith("192.168.") || m.Value.StartsWith("10.") ? m.Value : "[ip]");
    }

    private static readonly Regex Secret = new(@"^\W*(?:[\w-]+ )?(?:passwords?|passwd|pwd|passcode|secret|api[ _-]?key|पासवर्ड)\W*$", I);
    /// <summary>AIs like to list logins in a table, where the word password stands only in the heading.</summary>
    private static string Columns(string s, List<VaultSecret>? found, string source, DateTime when)
    {
        if (!s.Contains('|')) return s; var l = s.Split('\n'); var hide = new HashSet<int>(); bool any = false;
        for (int i = 0; i < l.Length; i++)
        {
            if (!l[i].Contains('|')) { hide.Clear(); continue; } var c = l[i].Split('|');
            if (i + 1 < l.Length && Regex.IsMatch(l[i + 1], @"^\s*\|?[\s:|-]*-{2,}[\s:|-]*$")) { hide = Enumerable.Range(0, c.Length).Where(k => Secret.IsMatch(c[k])).ToHashSet(); i++; continue; }
            foreach (var k in hide.Where(k => k < c.Length)) { var v = c[k].Trim().Trim('`', '*', '"', '\''); if (v.Length < 4 || v.Contains(' ') || v.StartsWith("[hidden") || !v.Any(char.IsLetterOrDigit)) continue; if (found != null && Worth(v)) found.Add(new VaultSecret { Label = "Password", Category = "Password", Value = v, Source = source, AddedAt = when == default ? DateTime.Now : when }); c[k] = " [hidden] "; any = true; }
            if (hide.Count > 0) l[i] = string.Join("|", c);
        }
        return any ? string.Join("\n", l) : s;
    }

    /// <summary>Extra pass for anything that leaves this PC: also hides the Windows user name in paths.</summary>
    public static string ForShare(string s) => ForShare(s, false);
    public static string ForShare(string s, bool keepContacts) => UserDir.Replace(Clean(s, keepContacts: keepContacts), "$1me");

    private static readonly Regex Dummy = new(@"^(?:x+|\*+|\.+|your|my[-_]|example|test[-_]?key|dummy|fake|process\.|os\.|env\.|self\.|config\.|\$|%|<|http|\d{1,5}$|[A-Za-z]:\\|\w+\()|xxxx|\*\*\*|\.\.\.|example|placeholder", I);
    private static bool Worth(string v) => v.Length >= 6 && !Dummy.IsMatch(v) && v.Distinct().Count() > 4 && !NotKey.IsMatch(v);
    // prices, dates, web addresses, file paths, setting names and plain words
    private static readonly Regex NotKey = new(@"^[^\p{L}]*\d+\.\d+$|^\d{1,4}[-/.]\d{1,2}[-/.]\d{1,4}$|://|^(?:[\w.-]+/){2,}|^[A-Z][A-Z0-9]*(?:_[A-Z0-9]+){2,}$|^[a-z][a-z0-9]*(?:_[a-z0-9]{1,8}){2,}$|^\p{L}+[.!]?\p{L}*$|[^\x00-\x7F]", O);
}
