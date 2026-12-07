namespace NexOrderDesk.Cloud;

/// <summary>Who is signed in on this PC right now (null user = working offline with local order sheets only).</summary>
public static class AppSession
{
    public static Profile? User { get; private set; }
    public static bool IsOnline => User != null && CloudClient.Instance.IsSignedIn;
    public static bool IsOffline => !IsOnline;
    public static event EventHandler? Changed;

    public static void SignedIn(Profile p) { User = p; Changed?.Invoke(null, EventArgs.Empty); }

    /// <summary>Profile re-read from the server (Admin changed permissions): applied at the next sign-in for safety,
    /// except when the account was switched off.</summary>
    public static void Refreshed(Profile p) { if (User != null && p.Id == User.Id) { User = p; Changed?.Invoke(null, EventArgs.Empty); } }

    public static void SignOut()
    {
        CloudClient.Instance.SignOut();
        User = null;
        Changed?.Invoke(null, EventArgs.Empty);
    }

    // permissions used by the interface (offline: only local order sheets, Order Clerk layout, like NexOrderDesk 2.9)
    public static bool CanSeeSheets => User?.SeesSheets ?? true;
    public static bool CanSeeProgress => User?.SeesProgress ?? false;
    public static bool CanUseClerk => User?.CanUseClerk ?? true;
    public static bool CanUseMarketing => User?.CanUseMarketing ?? false;
    public static bool CanSwitchLayout => User?.CanSwitch ?? false;
    public static bool IsAdmin => User?.IsAdmin ?? false;
    /// <summary>v0.6.5 Finance Checking (or the Admin): checks, prices and pays every order.</summary>
    public static bool CanFinance => User is { } u && (u.IsAdmin || u.CanFinanceCheck);
    public static string UserName => User?.DisplayName ?? "Offline";
}
