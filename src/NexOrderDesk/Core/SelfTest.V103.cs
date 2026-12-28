using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using NexOrderDesk.Cloud;
using NexOrderDesk.Services;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Core;

public static partial class SelfTest
{
    /// <summary>
    /// 1.0.3 sign-in with a login name: users with their access code, Admins with a password; the eye shows the password;
    /// "Forgot password?" (ask the Admin / recovery key); the Admin's Login card (login name with serial code, a strong password).
    /// </summary>
    private static void PromoV103()
    {
        try
        {
            V103Rules();
            V103SignIn();
            V103LoginWindow();
            V103AdminLogin();
        }
        catch (Exception ex) { Fail("1.0.3: " + ex.GetType().Name + ": " + ex.Message + " " + ex.StackTrace?.Split('\n').FirstOrDefault()); }
        finally { ShellTheme.Apply(false); AppSession.SignOut(); }
    }

    // ------------------------------------------------------------------ login names and passwords
    private static void V103Rules()
    {
        var (n1, s1) = LoginRules.Split("kamal-7K2Q");
        var serial = LoginRules.NewSerial();
        Check("1.0.3 login names: first name + serial code (\"Kamal Perera\" → kamal-7K2Q), checked like the server",
              LoginRules.NamePart("Kamal Perera") == "kamal" && LoginRules.NamePart("  Ñ") == "user" && LoginRules.NamePart("Wickramasinghearachchi Perera") == "wickramasinghear"
              && LoginRules.Compose("kamal", "7k2q") == "kamal-7K2Q" && n1 == "kamal" && s1 == "7K2Q" && LoginRules.Split("admin").Serial == ""
              && serial.Length == 4 && serial.All(c => LoginRules.SerialAlphabet.Contains(c))
              && LoginRules.IsValidLoginName("kamal-7K2Q") && LoginRules.IsValidLoginName("neilee.admin-X9P4")
              && !LoginRules.IsValidLoginName("ka") && !LoginRules.IsValidLoginName("kamal perera") && !LoginRules.IsValidLoginName("-kamal"), $"{n1}/{s1}/{serial}");

        var made = Enumerable.Range(0, 60).Select(_ => LoginRules.GeneratePassword()).ToList();
        bool allGood = made.All(p => p.Length == 20 && LoginRules.PasswordProblem(p) == null && p.Any(char.IsUpper) && p.Any(char.IsLower) && p.Any(char.IsDigit)
                                     && p.Any(c => !char.IsLetterOrDigit(c)) && !p.Any(c => "0O1lI".Contains(c)) && LoginRules.Strength(p).Level >= 3);
        Check("1.0.3 strong passwords: 20 characters with every kind (no 0/O, 1/l/I), all different, rated strong",
              allGood && made.Distinct().Count() == made.Count, made[0].Length + " " + LoginRules.Strength(made[0]).Text);
        Check("1.0.3 password rules: 12+ characters with 3 kinds (or 16+); weak ones are named",
              LoginRules.PasswordProblem("Short1!") != null && LoginRules.PasswordProblem("alllowercaseletters") == null
              && LoginRules.PasswordProblem("lowercaseonly12") != null && LoginRules.PasswordProblem("Promotees2027!") == null
              && LoginRules.Strength("aaaaaaaaaaaaaaaaaaaa").Level <= 1 && LoginRules.Strength("Promotees2027!").Level >= 2
              && LoginRules.LooksLikeCode("k7qm-4xrt-9pwd") && !LoginRules.LooksLikeCode("Promotees2027!") && !LoginRules.LooksLikeCode("abc"), "");
    }

    // ------------------------------------------------------------------ the sign-in requests (a stand-in server)
    private sealed class FakeAuth : HttpMessageHandler
    {
        public readonly List<string> Calls = new();
        public string Email = "u1234@codes.promosys.app";
        public string RightPassword = "";
        public bool OldServer;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var body = req.Content == null ? "" : await req.Content.ReadAsStringAsync(ct);
            var path = req.RequestUri!.AbsolutePath;
            Calls.Add(path + " " + body);
            if (path.EndsWith("/rpc/login_lookup"))
                return OldServer ? Answer(HttpStatusCode.NotFound, "{\"code\":\"PGRST202\",\"message\":\"Could not find the function\"}") : Answer(HttpStatusCode.OK, JsonSerializer.Serialize(Email));
            if (path.EndsWith("/auth/v1/token"))
            {
                using var d = JsonDocument.Parse(body);
                var pw = d.RootElement.GetProperty("password").GetString();
                var em = d.RootElement.GetProperty("email").GetString();
                bool ok = pw == RightPassword && (OldServer ? em == AccessCode.EmailFor(RightPassword) : em == Email);
                return ok ? Answer(HttpStatusCode.OK, "{\"access_token\":\"t\",\"refresh_token\":\"r\",\"expires_in\":3600,\"user\":{\"id\":\"u1\"}}")
                          : Answer(HttpStatusCode.BadRequest, "{\"error\":\"invalid_grant\",\"error_description\":\"Invalid login credentials\"}");
            }
            return Answer(HttpStatusCode.NotFound, "{}");
        }

        private static HttpResponseMessage Answer(HttpStatusCode code, string json) => new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }

    private static (bool Ok, string Error, List<string> Calls) TrySignIn(string name, string secret, string right, bool oldServer = false)
    {
        var fake = new FakeAuth { RightPassword = right, OldServer = oldServer };
        var client = new CloudClient("https://test.example.supabase.co", "test-publishable-key-123", fake);
        var t = Task.Run(() => client.SignInWithNameAsync(name, secret));
        try { t.Wait(); return (client.Session?.UserId == "u1", "", fake.Calls); }
        catch (AggregateException ex) { return (false, ex.InnerException?.Message ?? "", fake.Calls); }
    }

    private static void V103SignIn()
    {
        var code = TrySignIn("kamal-7K2Q", "k7qm-4xrt-9pwd", "K7QM4XRT9PWD");
        Check("1.0.3 sign-in (user): the login name gives the account, the code is typed in any case with or without dashes",
              code.Ok && code.Calls.Count == 2 && code.Calls[0].Contains("/rpc/login_lookup") && code.Calls[0].Contains("kamal-7K2Q"), string.Join(" | ", code.Calls));
        var admin = TrySignIn("neilee-X9P4", "Tr0ub4dor&3-xyz!", "Tr0ub4dor&3-xyz!");
        Check("1.0.3 sign-in (Admin): the password exactly as typed, tried once", admin.Ok && admin.Calls.Count == 2, string.Join(" | ", admin.Calls));
        var mixed = TrySignIn("neilee-X9P4", "abcdEFGH2345xyz", "abcdEFGH2345xyz");
        Check("1.0.3 sign-in: a password that looks like a code still works (capitals first, then as typed)", mixed.Ok && mixed.Calls.Count == 3, string.Join(" | ", mixed.Calls));
        var wrong = TrySignIn("kamal-7K2Q", "AAAA-BBBB-CCCC", "K7QM4XRT9PWD");
        Check("1.0.3 sign-in: a wrong name or secret gives one plain message (no hint which one was wrong)",
              !wrong.Ok && wrong.Error.Contains("login name or the password") && wrong.Error.Contains("Forgot password"), wrong.Error);
        var old = TrySignIn("kamal-7K2Q", "K7QM-4XRT-9PWD", "K7QM4XRT9PWD", oldServer: true);
        Check("1.0.3 sign-in: while the server is not updated yet, the access code still signs in the old way", old.Ok, string.Join(" | ", old.Calls));
    }

    // ------------------------------------------------------------------ the sign-in window
    private static void V103LoginWindow()
    {
        var w = new Views.LoginWindow { SkipAutoSignIn = true, Left = -4000, Top = -4000, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
        try
        {
            w.Show(); Pump(); Pump();
            var root = (FrameworkElement)w.Content;
            var name = Find<TextBox>(root, "NameBox"); var pass = Find<PasswordBox>(root, "PassBox"); var shown = Find<TextBox>(root, "PassText");
            name!.Text = "neilee-X9P4"; pass!.Password = "Tr0ub4dor&3-xyz!"; Pump();
            bool hidden = !IsShown(shown!) && IsShown(pass) && w.Secret == "Tr0ub4dor&3-xyz!";
            w.OnEye(null, null); Pump();
            bool showing = w.PasswordShown && IsShown(shown) && shown.Text == "Tr0ub4dor&3-xyz!" && w.Secret == "Tr0ub4dor&3-xyz!" && !IsShown(pass);
            UiShot(root, "v103_login_shown");
            w.OnEye(null, null); Pump();
            bool back = !w.PasswordShown && pass.Password == "Tr0ub4dor&3-xyz!" && shown.Text == "";
            Check("1.0.3 sign-in window: login name and password boxes; the eye shows the password and hides it again",
                  hidden && showing && back && IsShown(Find<Button>(root, "ForgotButton")!), $"{hidden} {showing} {back}");
            var bad = ContrastIssues(root);
            Check("1.0.3 sign-in window readable", bad.Count == 0, string.Join(" | ", bad.Take(5)));
            pass.Password = "";
            UiShot(root, "v103_login");
            w.OnForgot(null, null); Pump();
            bool choose = IsShown(Find<StackPanel>(root, "ForgotChoose")!) && !IsShown(Find<StackPanel>(root, "SignInPanel")!)
                          && Texts(root).Any(t => t.Contains("The Admin gives you a new code"));
            UiShot(root, "v103_forgot");
            w.OnRecoverChoice(null, null); Pump();
            var rec = Find<StackPanel>(root, "RecoverPanel")!;
            bool recover = IsShown(rec) && Find<TextBox>(root, "RecName")!.Text == "neilee-X9P4" && Texts(rec).Any(t => t.Contains("Make a strong one"));
            Check("1.0.3 Forgot password?: users ask the Admin for a new code; an Admin sets a new password with the recovery key",
                  choose && recover, $"{choose} {recover}");
            var frame = Find<Border>(root, "Frame")!;
            double bottom = FindAll<FrameworkElement>(rec).Where(IsShown).Select(e => e.TransformToAncestor(frame).Transform(new Point(0, e.ActualHeight)).Y).DefaultIfEmpty(0).Max();
            bool fits = bottom <= 600.5 - 40;            // above the bottom bar
            Check("1.0.3 Forgot password: the recovery form fits in the sign-in window", fits, $"bottom {bottom:0} of 600");
            UiShot(root, "v103_recover");
            w.OnForgot(null, null); w.OnAskAdminChoice(null, null); Pump();
            UiShot(root, "v103_ask_admin");
        }
        finally { w.Close(); }
    }

    // ------------------------------------------------------------------ the Admin's Login card
    private static void V103AdminLogin()
    {
        AppSession.SignedIn(new Profile { Id = "v103-adm", DisplayName = "Neilee", Department = "admin", IsAdmin = true, Active = true, LoginName = "neilee-X9P4", HasPassword = true });
        foreach (var dark in new[] { true, false })
        {
            ShellTheme.Apply(dark); Pump();
            var tag = dark ? "night" : "day";
            var w = new Views.AdminWindow { Left = -4000, Top = -4000, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Width = 1200, Height = 860 };
            try
            {
                w.Show(); Pump(); Pump();
                var vm = (AdminViewModel)w.DataContext;
                var kamal = new Profile { Id = "v103-k", DisplayName = "Kamal Perera", Department = "design", Active = true, LoginName = "kamal-7K2Q", CodeHint = "9PWD" };
                var admin = new Profile { Id = "v103-adm", DisplayName = "Neilee", Department = "admin", IsAdmin = true, Active = true, LoginName = "neilee-X9P4", HasPassword = true };
                vm.Users.Clear(); vm.Users.Add(admin); vm.Users.Add(kamal);
                vm.SetLoginRequests(new[] { new LoginHelpRow { RequestId = "r1", UserId = "v103-k", UserName = "Kamal Perera", UserLogin = "kamal-7K2Q", AskedAt = DateTimeOffset.Now.AddMinutes(-20) } });
                vm.SelectedUser = kamal; Pump();
                var root = (FrameworkElement)w.Content;
                var card = Find<Border>(root, "LoginCard");
                bool userCard = card != null && IsShown(card) && vm.EditLoginName == "kamal-7K2Q" && !IsShown(Find<StackPanel>(root, "PasswordCard")!)
                                && vm.SignInWithText.Contains("access code (…9PWD)");
                vm.NewSerialCommand.Execute(null);
                var (np, ns) = LoginRules.Split(vm.EditLoginName);
                bool serial = np == "kamal" && ns.Length == 4 && vm.LoginChanged && vm.SaveLoginCommand.CanExecute(null);
                vm.EditLoginName = "kamal perera";
                bool invalid = vm.LoginNameProblem.Length > 0 && !vm.SaveLoginCommand.CanExecute(null);
                vm.EditLoginName = "kamal-7K2Q";
                Check($"1.0.3 Admin → Users ({tag}): every user's login name, a new serial code, checked before saving; help requests listed",
                      userCard && serial && invalid && IsShown(Find<Border>(root, "LoginRequestsCard")!) && Texts(root).Any(t => t.Contains("1 person asked for help")),
                      $"card {userCard} serial {serial} invalid {invalid}");
                UiShot(root, "v103_admin_user_" + tag);

                vm.SelectedUser = admin; Pump();
                var pwCard = Find<StackPanel>(root, "PasswordCard")!;
                w.OnMakePassword(null, null); Pump();
                var pw = w.AdminPassword;
                bool strong = IsShown(pwCard) && pw.Length == 20 && LoginRules.PasswordProblem(pw) == null && IsShown(Find<TextBox>(root, "AdminPassText")!)
                              && Texts(pwCard).Any(t => t is "Strong" or "Very strong") && vm.SignInWithText.Contains("password");
                Check($"1.0.3 Admin password ({tag}): \"Make a strong one\" shows a 20-character password, rated strong, with the eye to hide it",
                      strong, $"{pw.Length} {LoginRules.Strength(pw).Text}");
                var bad = ContrastIssues(root);
                Check($"1.0.3 Admin Login card readable ({tag})", bad.Count == 0, string.Join(" | ", bad.Take(5)));
                UiShot(root, "v103_admin_password_" + tag);
            }
            finally { w.Close(); }
        }
        AppSession.SignOut();
    }
}
