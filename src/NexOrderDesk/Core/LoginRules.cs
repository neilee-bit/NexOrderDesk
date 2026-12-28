using System.Security.Cryptography;
using System.Text.RegularExpressions;
namespace NexOrderDesk.Core;

/// <summary>
/// 1.0.3 login names and passwords.
/// A login name is the first name and a serial code: "Kamal Perera" -> "kamal-7K2Q" (the database makes them; the Admin can
/// change them). Users sign in with the login name and their access code; Admins with the login name and a password:
/// at least 12 characters with 3 of upper case / lower case / digit / symbol (or 16+), the same rule as the server.
/// </summary>
public static class LoginRules
{
    public const string SerialAlphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";   // no 0/O, 1/I
    private static readonly Regex Valid = new(@"^[A-Za-z0-9][A-Za-z0-9._-]{2,40}$", RegexOptions.Compiled);

    public static bool IsValidLoginName(string? name) => Valid.IsMatch((name ?? "").Trim());

    /// <summary>The name part: the first name, small letters and digits only (at most 16).</summary>
    public static string NamePart(string? displayName)
    {
        var first = (displayName ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        var s = new string(first.ToLowerInvariant().Where(c => c is >= 'a' and <= 'z' or >= '0' and <= '9').ToArray());
        if (s.Length > 16) s = s[..16];
        return s.Length < 2 ? "user" : s;
    }

    /// <summary>A new 4-character serial code.</summary>
    public static string NewSerial() => new(Enumerable.Range(0, 4).Select(_ => SerialAlphabet[RandomNumberGenerator.GetInt32(SerialAlphabet.Length)]).ToArray());

    public static string Compose(string namePart, string serial) => $"{namePart.Trim()}-{serial.Trim().ToUpperInvariant()}";

    /// <summary>"kamal-7K2Q" -> ("kamal", "7K2Q"); a name without a serial code gives an empty serial.</summary>
    public static (string Name, string Serial) Split(string? login)
    {
        var l = (login ?? "").Trim();
        var m = Regex.Match(l, @"^(.+)-([A-Za-z0-9]{4})$");
        return m.Success ? (m.Groups[1].Value, m.Groups[2].Value.ToUpperInvariant()) : (l, "");
    }

    /// <summary>Null when the password is good enough, else what is missing.</summary>
    public static string? PasswordProblem(string? pw)
    {
        pw ??= "";
        if (pw.Length < 12) return "The password needs at least 12 characters.";
        if (pw.Length > 72) return "The password can have at most 72 characters.";
        if (Kinds(pw) < 3 && pw.Length < 16) return "Use upper and lower case letters, digits and a symbol (or 16 characters or more).";
        return null;
    }

    private static int Kinds(string pw) =>
        (pw.Any(char.IsUpper) ? 1 : 0) + (pw.Any(char.IsLower) ? 1 : 0) + (pw.Any(char.IsDigit) ? 1 : 0) + (pw.Any(c => !char.IsLetterOrDigit(c)) ? 1 : 0);

    /// <summary>0 weak · 1 fair · 2 good · 3 strong · 4 very strong, with a word for the meter.</summary>
    public static (int Level, string Text) Strength(string? pw)
    {
        pw ??= "";
        if (pw.Length == 0) return (0, "");
        int score = (pw.Length >= 12 ? 1 : 0) + (pw.Length >= 16 ? 1 : 0) + (pw.Length >= 20 ? 1 : 0) + Math.Max(0, Kinds(pw) - 2);
        if (PasswordProblem(pw) != null) score = Math.Min(score, 1);
        if (pw.Distinct().Count() < pw.Length / 2) score = Math.Min(score, 1);       // "aaaaaaaa…", "abababab…"
        score = Math.Clamp(score, 0, 4);
        return (score, new[] { "Weak", "Fair", "Good", "Strong", "Very strong" }[score]);
    }

    private const string Upper = "ABCDEFGHJKLMNPQRSTUVWXYZ", Lower = "abcdefghijkmnopqrstuvwxyz", Digits = "23456789", Symbols = "!@#$%&*?-_=+";

    /// <summary>A long random password (about 120 bits for 20 characters) with every kind of character, nothing easy to mix up.</summary>
    public static string GeneratePassword(int length = 20)
    {
        length = Math.Clamp(length, 12, 64);
        var all = Upper + Lower + Digits + Symbols;
        var chars = new List<char> { Pick(Upper), Pick(Lower), Pick(Digits), Pick(Symbols) };
        while (chars.Count < length) chars.Add(Pick(all));
        for (int i = chars.Count - 1; i > 0; i--) { int j = RandomNumberGenerator.GetInt32(i + 1); (chars[i], chars[j]) = (chars[j], chars[i]); }
        return new string(chars.ToArray());
        static char Pick(string from) => from[RandomNumberGenerator.GetInt32(from.Length)];
    }

    /// <summary>Only letters, digits, dashes and spaces, 8+ letters/digits: typed like an access code (case does not matter).</summary>
    public static bool LooksLikeCode(string? secret)
    {
        var s = (secret ?? "").Trim();
        return s.Length > 0 && s.All(c => char.IsLetterOrDigit(c) || c is '-' or ' ') && Cloud.AccessCode.Normalize(s).Length >= 8;
    }
}
