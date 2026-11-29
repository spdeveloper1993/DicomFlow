using System.Security.Cryptography;
using System.Text;

namespace DicomFlow.Services;

/// <summary>
/// Administrator sign-in for Dicom Flow. Only a signed-in administrator can change the PACS configuration and
/// settings; everyone else can view them. The administrator account is fixed: user name "admin" with the
/// built-in password (stored only as a PBKDF2-SHA256 hash). The session ends on sign-out, when Dicom Flow
/// closes, or after <see cref="IdleTimeout"/> without keyboard / mouse input.
/// </summary>
public static class AdminSession
{
    public const string UserName = "admin";

    private static readonly byte[] Salt = Encoding.UTF8.GetBytes("DicomFlow.Admin.v2");
    private const int Iterations = 120_000;
    private static readonly byte[] PasswordHash = Convert.FromHexString("CCFCB344335CBB6E0BFD0A44AF7F2D3DC7B246CA637D49B1E23408BA1C77B680");

    public static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(15);
    private const int MaxFailures = 5;
    private static readonly TimeSpan LockoutTime = TimeSpan.FromSeconds(30);

    private static int _failures;
    private static DateTime _lockedUntil = DateTime.MinValue;
    private static DateTime _lastActivity = DateTime.Now;
    private static System.Windows.Forms.Timer? _idleTimer;

    public static bool IsAdmin { get; private set; }

    /// <summary>Raised when the administrator signs in or out (also on idle time-out).</summary>
    public static event EventHandler? Changed;

    /// <summary>Seconds until another attempt is allowed after too many wrong passwords (0 = not locked).</summary>
    public static int LockedSeconds => Math.Max(0, (int)Math.Ceiling((_lockedUntil - DateTime.Now).TotalSeconds));

    public static bool Verify(string user, string password)
    {
        if (!string.Equals(user?.Trim(), UserName, StringComparison.OrdinalIgnoreCase)) return false;
        var hash = Rfc2898DeriveBytes.Pbkdf2(password ?? "", Salt, Iterations, HashAlgorithmName.SHA256, PasswordHash.Length);
        return CryptographicOperations.FixedTimeEquals(hash, PasswordHash);
    }

    /// <summary>Signs in. Returns null on success, otherwise the message to show.</summary>
    public static string? SignIn(string user, string password)
    {
        if (LockedSeconds > 0)
            return $"Too many attempts. Try again in {LockedSeconds} seconds.";
        if (!Verify(user, password))
        {
            _failures++;
            AppLog.Warn($"Administrator sign-in failed for user '{user}' (Windows user {Environment.UserName}).");
            if (_failures >= MaxFailures)
            {
                _failures = 0;
                _lockedUntil = DateTime.Now + LockoutTime;
                return $"Too many attempts. Try again in {(int)LockoutTime.TotalSeconds} seconds.";
            }
            return "The user name or password is incorrect.";
        }
        _failures = 0;
        IsAdmin = true;
        Touch();
        StartIdleWatch();
        AppLog.Info($"Administrator signed in (Windows user {Environment.UserName}).");
        Changed?.Invoke(null, EventArgs.Empty);
        return null;
    }

    public static void SignOut(string reason = "signed out")
    {
        if (!IsAdmin) return;
        IsAdmin = false;
        _idleTimer?.Stop();
        AppLog.Info($"Administrator {reason}.");
        Changed?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>Records user activity (keeps the administrator session alive).</summary>
    public static void Touch() => _lastActivity = DateTime.Now;

    private static void StartIdleWatch()
    {
        if (_idleTimer == null)
        {
            _idleTimer = new System.Windows.Forms.Timer { Interval = 15_000 };
            _idleTimer.Tick += (_, _) =>
            {
                if (IsAdmin && DateTime.Now - _lastActivity > IdleTimeout)
                    SignOut($"signed out automatically after {IdleTimeout.TotalMinutes:0} minutes without activity");
            };
            Application.AddMessageFilter(new ActivityFilter());
        }
        _idleTimer.Start();
    }

    /// <summary>Keyboard and mouse input anywhere in Dicom Flow counts as activity.</summary>
    private sealed class ActivityFilter : IMessageFilter
    {
        public bool PreFilterMessage(ref Message m)
        {
            if (m.Msg is 0x0100 or 0x0201 or 0x0204 or 0x020A) Touch(); // key down, left / right button down, wheel
            return false;
        }
    }
}
