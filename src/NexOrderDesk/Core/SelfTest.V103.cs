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
    /// 1.0.3 sign-in with a login name and the access code, then everyone makes an own password (5-8 characters); the eye
    /// shows the password; "Forgot password?" (ask the Admin / recovery key); the Admin's Login card (login name, no passwords shown).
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
        bool allGood = made.All(p => p.Length == 8 && LoginRules.PasswordProblem(p) == null && p.Any(char.IsDigit) && !p.Any(c => "0O1lI".Contains(c)));
        Check("1.0.3 suggested passwords: 8 characters (nothing easy to mix up)", allGood && made.Distinct().Count() >= 55, made[0] + " " + LoginRules.Strength(made[0]).Text);
        // 1.0.4 any password people like: only the length counts (4 to 50); the strength is a hint, never a block
        Check("1.0.4 password rule: any letters, digits, symbols or spaces, 4 to 50 characters",
              LoginRules.PasswordProblem("abc") != null && LoginRules.PasswordProblem(new string('x', 51)) != null && LoginRules.PasswordProblem("    ") != null
              && LoginRules.PasswordProblem("abcd") == null && LoginRules.PasswordProblem("1234") == null && LoginRules.PasswordProblem("my cat 2") == null
              && LoginRules.PasswordProblem("සිංහල12") == null && LoginRules.PasswordProblem("Kamal7") == null && LoginRules.PasswordProblem("Pr0m!27x-very-long") == null
              && LoginRules.Strength("abcd").Level == 1 && LoginRules.Strength("Pr0m!27x-long").Level == 3 && LoginRules.Strength("abc").Level == 0
              && LoginRules.LooksLikeCode("k7qm-4xrt-9pwd") && !LoginRules.LooksLikeCode("Kam@l7") && !LoginRules.LooksLikeCode("abc"), "");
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
        var own = TrySignIn("neilee-X9P4", "Pr0m!27x", CloudClient.AuthPassword("Pr0m!27x"));
        Check("1.0.3 sign-in (own password): sent the way the account keeps it, tried once", own.Ok && own.Calls.Count == 2, string.Join(" | ", own.Calls));
        var anyPw = TrySignIn("kamal-7K2Q", "my cat 2", CloudClient.AuthPassword("my cat 2"));
        Check("1.0.4 sign-in: any password works (spaces, any length)", anyPw.Ok && anyPw.Calls.Count == 2, string.Join(" | ", anyPw.Calls));
        var shortPw = TrySignIn("kamal-7K2Q", "Kamal7", CloudClient.AuthPassword("Kamal7"));
        Check("1.0.3 sign-in: a short own password works too (the access code is no longer tried for it)", shortPw.Ok && shortPw.Calls.Count == 2, string.Join(" | ", shortPw.Calls));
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
            name!.Text = "neilee-X9P4"; pass!.Password = "Pr0m!27x"; Pump();
            bool hidden = !IsShown(shown!) && IsShown(pass) && w.Secret == "Pr0m!27x";
            w.OnEye(null, null); Pump();
            bool showing = w.PasswordShown && IsShown(shown) && shown.Text == "Pr0m!27x" && w.Secret == "Pr0m!27x" && !IsShown(pass);
            UiShot(root, "v103_login_shown");
            w.OnEye(null, null); Pump();
            bool back = !w.PasswordShown && pass.Password == "Pr0m!27x" && shown.Text == "";
            Check("1.0.3 sign-in window: login name and password boxes; the eye shows the password and hides it again",
                  hidden && showing && back && IsShown(Find<Button>(root, "ForgotButton")!), $"{hidden} {showing} {back}");
            var bad = ContrastIssues(root);
            Check("1.0.3 sign-in window readable", bad.Count == 0, string.Join(" | ", bad.Take(5)));
            pass.Password = "";
            UiShot(root, "v103_login");
            w.OnForgot(null, null); Pump();
            // 1.0.4 one simple step for everyone: the login name, "Send to the Admin" (no recovery key, no choice of who you are)
            bool simple = w.ForgotIsSimple && !IsShown(Find<StackPanel>(root, "SignInPanel")!) && Find<TextBox>(root, "AskName")!.Text == "neilee-X9P4"
                          && Texts(root).Any(t => t.Contains("Send to the Admin")) && !Texts(root).Any(t => t.Contains("recovery key"));
            Check("1.0.4 Forgot password?: one simple screen - send the login name to the Admin for a new code", simple, string.Join(" | ", Texts(Find<StackPanel>(root, "ForgotPanel")!).Take(6)));
            var fbad = ContrastIssues(root);
            Check("1.0.4 Forgot password screen readable", fbad.Count == 0, string.Join(" | ", fbad.Take(5)));
            UiShot(root, "v104_forgot");

            // after the update: signed in with the login name and the access code -> make an own password (5-8 characters)
            var kamal = new Profile { Id = "v103-k", DisplayName = "Kamal Perera", Department = "design", Active = true, LoginName = "kamal-7K2Q" };
            bool needs = Views.LoginWindow.NeedsPassword(kamal) && !Views.LoginWindow.NeedsPassword(new Profile { LoginName = "x-AB12", HasPassword = true })
                         && !Views.LoginWindow.NeedsPassword(new Profile { LoginName = "" });
            w.ShowCreatePassword(kamal); Pump();
            w.TypeNewPassword("abc", ""); Pump();
            bool weak = w.CreateMessage.Contains("at least 4");
            w.TypeNewPassword("Kamal7", "Kamal8"); Pump();
            bool differ = w.CreateMessage.Contains("not the same");
            w.TypeNewPassword("my cat 2", "my cat 2"); Pump();
            bool good = w.CreateMessage.StartsWith("Strength");
            Check("1.0.3 first sign-in: login name + code, then everyone makes their own password (1.0.4: any password of 4+ characters); too short or different ones are named",
                  needs && w.CreateShowing && weak && differ && good && Texts(root).Any(t => t.Contains("kamal-7K2Q")), $"{needs} {weak} {differ} {good} '{w.CreateMessage}'");
            var cbad = ContrastIssues(root);
            Check("1.0.3 make-a-password screen readable", cbad.Count == 0, string.Join(" | ", cbad.Take(5)));
            UiShot(root, "v103_create_password");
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
                bool userCard = card != null && IsShown(card) && vm.EditLoginName == "kamal-7K2Q"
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
                // 1.0.3 passwords are never shown (not even to the Admin): only whether one was made, and Reset code
                bool privateNote = vm.PasswordStatusText.Contains("nobody can see them") && vm.PasswordStatusText.StartsWith("Password made")
                                   && !FindAll<PasswordBox>(root).Any(IsShown) && !Texts(root).Any(t => t.Contains("PS1:"));
                Check($"1.0.3 Admin → Users ({tag}): no password can be read; the user's status and Reset code instead",
                      privateNote && kamal.PasswordShort.Contains("code") && admin.PasswordShort.Contains("password"), vm.PasswordStatusText);
                var bad = ContrastIssues(root);
                Check($"1.0.3 Admin Login card readable ({tag})", bad.Count == 0, string.Join(" | ", bad.Take(5)));
                UiShot(root, "v103_admin_password_" + tag);
            }
            finally { w.Close(); }
        }
        AppSession.SignOut();
    }
}
