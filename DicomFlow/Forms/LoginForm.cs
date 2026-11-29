using DicomFlow.Controls;
using DicomFlow.Services;

namespace DicomFlow.Forms;

/// <summary>Administrator sign-in dialog.</summary>
public class LoginForm : Form
{
    private readonly TextBox _txtUser = new() { Width = 260, Text = AdminSession.UserName, AccessibleName = "User name" };
    private readonly TextBox _txtPassword = new() { Width = 260, UseSystemPasswordChar = true, AccessibleName = "Password" };
    private readonly Label _lblError = new() { AutoSize = true, MaximumSize = new Size(300, 0), ForeColor = UiKit.Bad, Padding = new Padding(0, 4, 0, 0) };

    public LoginForm(string reason)
    {
        Text = "Administrator sign-in";
        Font = new Font("Segoe UI", 9.5F);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = MaximizeBox = false;
        ShowInTaskbar = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(22, 18, 22, 16);

        var lockIcon = new PictureBox { Image = UiKit.Glyph(UiKit.IcoLock, Tone.Accent, 36), Size = new Size(40, 40), Margin = new Padding(0, 0, 12, 0) };
        var title = new Label { Text = "Sign in as administrator", AutoSize = true, Font = new Font("Segoe UI Semibold", 13F), Margin = new Padding(0, 2, 0, 0) };
        var info = new Label { Text = reason, AutoSize = true, MaximumSize = new Size(300, 0), ForeColor = Color.DimGray, Margin = new Padding(0, 4, 0, 10) };
        var head = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        var headText = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0) };
        headText.Controls.AddRange(new Control[] { title, info });
        head.Controls.AddRange(new Control[] { lockIcon, headText });

        Label L(string s) => new() { Text = s, AutoSize = true, Margin = new Padding(52, 6, 0, 2) };
        _txtUser.Margin = _txtPassword.Margin = new Padding(52, 0, 0, 0);
        _lblError.Margin = new Padding(52, 2, 0, 0);

        var btnSignIn = new Button { Text = "Sign in", Width = 110, Height = 32 };
        var btnCancel = new Button { Text = "Cancel", Width = 90, Height = 32, DialogResult = DialogResult.Cancel };
        UiKit.MakePrimary(btnSignIn);
        btnSignIn.Click += (_, _) => TrySignIn();
        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, Margin = new Padding(52, 14, 0, 0) };
        buttons.Controls.AddRange(new Control[] { btnCancel, btnSignIn });

        var stack = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Dock = DockStyle.Fill };
        stack.Controls.AddRange(new Control[] { head, L("User name"), _txtUser, L("Password"), _txtPassword, _lblError, buttons });
        Controls.Add(stack);

        AcceptButton = btnSignIn;
        CancelButton = btnCancel;
        UiKit.Apply(this);
        Shown += (_, _) => { _txtPassword.Focus(); };
        _txtPassword.TextChanged += (_, _) => _lblError.Text = "";
    }

    private void TrySignIn()
    {
        UseWaitCursor = true;
        var error = AdminSession.SignIn(_txtUser.Text, _txtPassword.Text);
        UseWaitCursor = false;
        if (error == null)
        {
            DialogResult = DialogResult.OK;
            Close();
            return;
        }
        _lblError.Text = error;
        _txtPassword.SelectAll();
        _txtPassword.Focus();
    }

    /// <summary>Returns true when an administrator is (now) signed in; asks for the password when needed.</summary>
    public static bool EnsureAdmin(IWin32Window? owner, string reason)
    {
        if (AdminSession.IsAdmin) return true;
        using var form = new LoginForm(reason);
        return form.ShowDialog(owner) == DialogResult.OK && AdminSession.IsAdmin;
    }
}
