using System.Security.Cryptography;
using System.Text.RegularExpressions;
namespace NexOrderDesk.Core;

/// <summary>
/// 1.0.3 login names and passwords.
/// A login name is the first name and a serial code: "Kamal Perera" -> "kamal-7K2Q" (the database makes them; the Admin can
/// change them). Everyone signs in the first time with the login name and their access code and then makes their own
/// password (1.0.4: any password of 4 to 50 characters); after that the login name and the password.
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

    /// <summary>1.0.4 any password people like: any letters, digits, symbols or spaces, 4 to 50 characters.</summary>
    public const int MinPassword = 4, MaxPassword = 50;

    /// <summary>Null when the password can be used, else why not. 1.0.4: only the length is checked (the same rule as the server).</summary>
    public static string? PasswordProblem(string? pw)
    {
        pw ??= "";
        if (pw.Length < MinPassword) return $"The password needs at least {MinPassword} characters.";
        if (pw.Length > MaxPassword) return $"The password can have at most {MaxPassword} characters.";
        if (pw.Trim().Length == 0) return "The password cannot be only spaces.";
        return null;
    }

    private static int Kinds(string pw) =>
        (pw.Any(char.IsUpper) ? 1 : 0) + (pw.Any(char.IsLower) ? 1 : 0) + (pw.Any(char.IsDigit) ? 1 : 0) + (pw.Any(c => !char.IsLetterOrDigit(c)) ? 1 : 0);

    /// <summary>0 too short · 1 easy to guess · 2 good · 3 strong - only a hint under the box, it never blocks a password.</summary>
    public static (int Level, string Text) Strength(string? pw)
    {
        pw ??= "";
        if (pw.Length == 0) return (0, "");
        if (PasswordProblem(pw) != null) return (0, "Too short");
        int score = pw.Length >= 10 && Kinds(pw) >= 3 ? 3 : pw.Length >= 7 && Kinds(pw) >= 2 ? 2 : 1;
        return (score, new[] { "Too short", "Easy to guess", "Good", "Strong" }[score]);
    }

    private const string Upper = "ABCDEFGHJKLMNPQRSTUVWXYZ", Lower = "abcdefghijkmnopqrstuvwxyz", Digits = "23456789", Symbols = "!@#$%&*?";

    /// <summary>A random suggestion (8 characters of every kind, nothing easy to mix up).</summary>
    public static string GeneratePassword(int length = 8)
    {
        length = Math.Clamp(length, 6, 20);
        var chars = new List<char> { Pick(Upper), Pick(Lower), Pick(Digits), Pick(Symbols) };
        while (chars.Count < length) chars.Add(Pick(Upper + Lower + Digits));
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
