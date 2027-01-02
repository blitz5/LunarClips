using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Automation;
using System.Windows.Media;

namespace Sovereign
{
    partial class LoaderWindow
    {
        public const double AdminH = 380;
        static readonly Brush AdminBg = Ink.B(Ink.Hex("#19191C"));
        static readonly Brush AdminBorder = Ink.B(Ink.Hex("#2C2C31"));
        static readonly Brush AdminHover = Ink.B(Ink.Hex("#232328"));
        static readonly Brush GreenDot = Ink.B(Ink.Hex("#4ADE80"));
        static readonly Brush RedDot = Ink.B(Ink.Hex("#F0686C"));
        static readonly Brush YellowDot = Ink.B(Ink.Hex("#FACC15"));

        Grid admin = new Grid();
        bool InAdmin;
        StackPanel userList;
        SharpText adminStatus, adminCount;
        TextBox adminUser, adminPass;

        static string adminKeyFile { get { return Path.Combine(Paths.Local, "admin.key"); } }

        void ShowAdmin(bool on)
        {
            if (on == InAdmin) return;
            if (on && LoadAdminKey() == null) { PromptAdminKey(); return; }
            InAdmin = on;
            loading.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
            login.Visibility = Visibility.Collapsed;
            admin.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            name.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
            if (on)
            {
                BuildAdmin();
                Grow(AdminH);
                RefreshUsers();
            }
            else
            {
                Grow(picks.IsVisible ? PickH : signingIn ? LoginH : LoadH);
                if (signingIn) login.Visibility = Visibility.Visible;
                else loading.Visibility = Visibility.Visible;
            }
        }

        void PromptAdminKey()
        {
            admin.Children.Clear();
            InAdmin = true;
            loading.Visibility = Visibility.Collapsed;
            login.Visibility = Visibility.Collapsed;
            admin.Visibility = Visibility.Visible;
            Grow(220);

            var shield = UI.Glyph("\uE72E", 28); shield.Foreground = Faint;
            admin.Children.Add(Middle(shield, 24));
            admin.Children.Add(Middle(new SharpText("admin access", 11, true, Bright), 62));
            admin.Children.Add(Middle(new SharpText("enter your admin key to continue", 10, false, Faint), 80));

            var field = Sunken(BarW, 28);
            field.Background = AdminBg;
            var keyField = new PasswordBox
            {
                FontSize = 11, FontFamily = SharpText.Font, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                Foreground = Bright, CaretBrush = Bright, VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(8, 0, 8, 0), MaxLength = 128, FocusVisualStyle = null
            };
            TextOptions.SetTextFormattingMode(keyField, TextFormattingMode.Display);
            field.Child = keyField;
            admin.Children.Add(At(field, Pad, 108));
            Brush calm = field.BorderBrush, lit2 = Ink.B(Ink.Hex("#9A9AA1"));
            keyField.GotKeyboardFocus += (s, e) => field.BorderBrush = lit2;
            keyField.LostKeyboardFocus += (s, e) => field.BorderBrush = calm;

            var msg = new SharpText("", 10, false, Wrong);
            admin.Children.Add(Middle(msg, 140));

            var unlock = MakeKey("unlock", BarW, () =>
            {
                if (keyField.Password.Length == 0) { msg.Text = "key is required"; return; }
                SaveAdminKey(keyField.Password);
                InAdmin = false;
                ShowAdmin(true);
            });
            admin.Children.Add(At(unlock, Pad, 158));

            var cancel = new SharpText("cancel", 10, false, Faint) { Cursor = Cursors.Hand };
            cancel.MouseLeftButtonUp += (s, e) => { InAdmin = false; ShowAdmin(false); };
            cancel.MouseEnter += (s, e) => cancel.Colour = Bright;
            cancel.MouseLeave += (s, e) => cancel.Colour = Faint;
            admin.Children.Add(Middle(cancel, 194));

            Dispatcher.BeginInvoke(new Action(() => keyField.Focus()), System.Windows.Threading.DispatcherPriority.Input);
            keyField.KeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; unlock.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); } };
        }

        void BuildAdmin()
        {
            admin.Children.Clear();

            // header
            var headerIcon = UI.Glyph("\uE7EF", 12); headerIcon.Foreground = Faint;
            admin.Children.Add(At(headerIcon, Pad, 22));
            admin.Children.Add(At(new SharpText("admin", 11, true, Bright), Pad + 20, 20));
            admin.Children.Add(At(adminCount = new SharpText("", 10, false, Faint), Pad + 62, 22));

            var refresh = UI.Glyph("\uE72C", 10); refresh.Foreground = Faint; refresh.Cursor = Cursors.Hand;
            refresh.MouseLeftButtonUp += (s, e) => RefreshUsers();
            refresh.MouseEnter += (s, e) => refresh.Foreground = Bright;
            refresh.MouseLeave += (s, e) => refresh.Foreground = Faint;
            admin.Children.Add(Right(refresh, Pad + 26, 22));

            var close = UI.Glyph("\uE711", 10); close.Foreground = Faint; close.Cursor = Cursors.Hand;
            close.MouseLeftButtonUp += (s, e) => ShowAdmin(false);
            close.MouseEnter += (s, e) => close.Foreground = Bright;
            close.MouseLeave += (s, e) => close.Foreground = Faint;
            admin.Children.Add(Right(close, Pad, 22));

            // divider
            admin.Children.Add(At(new Border { Width = BarW, Height = 1, Background = AdminBorder }, Pad, 42));

            // status
            admin.Children.Add(At(adminStatus = new SharpText("loading\u2026", 10, false, Faint), Pad, 48));

            // user list
            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Width = BarW, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                Margin = new Thickness(Pad, 64, 0, 0), MaxHeight = 150
            };
            userList = new StackPanel();
            scroll.Content = userList;
            admin.Children.Add(scroll);

            // divider
            admin.Children.Add(At(new Border { Width = BarW, Height = 1, Background = AdminBorder }, Pad, 228));

            // create section
            var addIcon = UI.Glyph("\uE710", 10); addIcon.Foreground = Faint;
            admin.Children.Add(At(addIcon, Pad, 240));
            admin.Children.Add(At(new SharpText("new user", 10, false, Plain), Pad + 18, 238));

            // username input
            var userField = Sunken(Half, 26);
            userField.Background = AdminBg;
            var ug = new Grid();
            var userIcon = UI.Glyph("\uE77B", 9); userIcon.Foreground = Faint;
            userIcon.HorizontalAlignment = HorizontalAlignment.Left; userIcon.VerticalAlignment = VerticalAlignment.Center; userIcon.Margin = new Thickness(5, 0, 0, 0);
            ug.Children.Add(userIcon);
            adminUser = new TextBox
            {
                FontSize = 10, FontFamily = SharpText.Font, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                Foreground = Bright, CaretBrush = Bright, VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(0), Margin = new Thickness(22, 0, 4, 0), MaxLength = 32, FocusVisualStyle = null
            };
            TextOptions.SetTextFormattingMode(adminUser, TextFormattingMode.Display);
            AutomationProperties.SetName(adminUser, "New username");
            ug.Children.Add(adminUser);
            userField.Child = ug;
            admin.Children.Add(At(userField, Pad, 256));

            // password input
            var passField = Sunken(Half, 26);
            passField.Background = AdminBg;
            var pg = new Grid();
            var passIcon = UI.Glyph("\uE72E", 9); passIcon.Foreground = Faint;
            passIcon.HorizontalAlignment = HorizontalAlignment.Left; passIcon.VerticalAlignment = VerticalAlignment.Center; passIcon.Margin = new Thickness(5, 0, 0, 0);
            pg.Children.Add(passIcon);
            adminPass = new TextBox
            {
                FontSize = 10, FontFamily = SharpText.Font, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                Foreground = Bright, CaretBrush = Bright, VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(0), Margin = new Thickness(22, 0, 4, 0), MaxLength = 64, FocusVisualStyle = null
            };
            TextOptions.SetTextFormattingMode(adminPass, TextFormattingMode.Display);
            AutomationProperties.SetName(adminPass, "New password");
            pg.Children.Add(adminPass);
            passField.Child = pg;
            admin.Children.Add(At(passField, Pad + Half + 8, 256));

            // focus highlights
            Brush calm = userField.BorderBrush, lit2 = Ink.B(Ink.Hex("#9A9AA1"));
            adminUser.GotKeyboardFocus += (s, e) => userField.BorderBrush = lit2;
            adminUser.LostKeyboardFocus += (s, e) => userField.BorderBrush = calm;
            adminPass.GotKeyboardFocus += (s, e) => passField.BorderBrush = lit2;
            adminPass.LostKeyboardFocus += (s, e) => passField.BorderBrush = calm;
            adminUser.KeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; adminPass.Focus(); } };
            adminPass.KeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; CreateUser(); } };

            // create button
            var create = MakeKey("+ create", BarW, () => CreateUser());
            admin.Children.Add(At(create, Pad, 290));

            // footer
            admin.Children.Add(Middle(new SharpText("esc to close", 9, false, Ink.B(Ink.Hex("#555559"))), 330));
        }

        void RefreshUsers()
        {
            string key = LoadAdminKey();
            if (key == null) return;
            Task.Run(() =>
            {
                try
                {
                    var json = AdminGet("/admin/users", key);
                    var users = ParseUserList(json);
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        adminCount.Text = "\u00B7 " + users.Count;
                        adminStatus.Text = "";
                        userList.Children.Clear();
                        foreach (var u in users) userList.Children.Add(UserRow(u, key));
                    }));
                }
                catch (Exception ex)
                {
                    Dispatcher.BeginInvoke(new Action(() => { adminStatus.Text = ex.Message; adminStatus.Colour = Wrong; }));
                }
            });
        }

        FrameworkElement UserRow(UserInfo u, string key)
        {
            var row = new Border
            {
                Width = BarW, Height = 38, Background = Brushes.Transparent,
                BorderBrush = Ink.B(Ink.Hex("#222226")), BorderThickness = new Thickness(0, 0, 0, 1), Cursor = Cursors.Hand,
                CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 0, 2), Padding = new Thickness(8, 0, 8, 0)
            };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // status dot
            var dot = new Border
            {
                Width = 6, Height = 6, CornerRadius = new CornerRadius(3),
                Background = u.Banned ? RedDot : u.Hwid != null && u.Hwid.Length > 0 ? GreenDot : YellowDot,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0),
                ToolTip = u.Banned ? "banned" : u.Hwid != null && u.Hwid.Length > 0 ? "active \u00B7 hwid bound" : "unbound \u00B7 awaiting first login"
            };
            Grid.SetColumn(dot, 0);
            grid.Children.Add(dot);

            // name + details
            var nameStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            nameStack.Children.Add(new SharpText(u.Username, 11, u.Username == "tomb", Bright));
            string detail = u.Banned ? "banned" : u.Hwid != null && u.Hwid.Length > 0 ? "bound" : "awaiting login";
            if (u.LastLogin != null && u.LastLogin.Length > 0)
            {
                try
                {
                    var dt = DateTime.Parse(u.LastLogin);
                    var ago = DateTime.UtcNow - dt;
                    string when = ago.TotalMinutes < 2 ? "just now" : ago.TotalHours < 1 ? (int)ago.TotalMinutes + "m ago" : ago.TotalDays < 1 ? (int)ago.TotalHours + "h ago" : (int)ago.TotalDays + "d ago";
                    detail += " \u00B7 " + when;
                }
                catch { }
            }
            nameStack.Children.Add(new SharpText(detail, 9, false, Faint));
            Grid.SetColumn(nameStack, 1);
            grid.Children.Add(nameStack);

            // action dots (three dots menu)
            var dots = UI.Glyph("\uE712", 11); dots.Foreground = Faint; dots.VerticalAlignment = VerticalAlignment.Center; dots.Cursor = Cursors.Hand;
            dots.MouseEnter += (s, e) => dots.Foreground = Bright;
            dots.MouseLeave += (s, e) => dots.Foreground = Faint;
            Grid.SetColumn(dots, 2);
            grid.Children.Add(dots);

            row.Child = grid;

            var menu = new ContextMenu { Background = Ink.B(Ink.Hex("#1E1E22")), BorderBrush = AdminBorder, BorderThickness = new Thickness(1), Padding = new Thickness(2) };
            menu.Items.Add(MenuItem("Reset HWID", () => AdminAction("/admin/reset-hwid", "{\"username\":" + Auth.JsonString(u.Username) + "}", key)));
            menu.Items.Add(MenuItem(u.Banned ? "Unban" : "Ban", () => AdminAction("/admin/ban", "{\"username\":" + Auth.JsonString(u.Username) + ",\"banned\":" + (u.Banned ? "false" : "true") + "}", key)));
            menu.Items.Add(new Separator { Background = AdminBorder, Margin = new Thickness(4, 2, 4, 2) });
            menu.Items.Add(MenuItem("Change Password", () => ChangePassword(u.Username, key)));
            menu.Items.Add(MenuItem("Delete", () => DeleteUser(u.Username, key)));

            dots.MouseLeftButtonUp += (s, e) => { menu.PlacementTarget = dots; menu.IsOpen = true; e.Handled = true; };
            row.MouseRightButtonUp += (s, e) => { menu.IsOpen = true; e.Handled = true; };

            // hover effect
            row.MouseEnter += (s, e) => row.Background = AdminHover;
            row.MouseLeave += (s, e) => row.Background = Brushes.Transparent;

            return row;
        }

        MenuItem MenuItem(string text, Action click)
        {
            var bg = new Border { Background = Brushes.Transparent, CornerRadius = new CornerRadius(3), Padding = new Thickness(8, 4, 16, 4) };
            var label = new SharpText(text, 11, false, Plain);
            bg.Child = label;
            bg.MouseEnter += (s, e) => { bg.Background = AdminHover; label.Colour = Bright; };
            bg.MouseLeave += (s, e) => { bg.Background = Brushes.Transparent; label.Colour = Plain; };
            var m = new MenuItem { Padding = new Thickness(0), Margin = new Thickness(0), Header = bg, Background = Brushes.Transparent, BorderThickness = new Thickness(0), FocusVisualStyle = null };
            m.SetValue(System.Windows.Controls.Control.TemplateProperty, MenuItemTemplate());
            m.Click += (s, e) => click();
            return m;
        }

        static ControlTemplate MenuItemTemplate()
        {
            var t = new ControlTemplate(typeof(MenuItem));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.ContentSourceProperty, "Header");
            t.VisualTree = cp;
            return t;
        }

        void AdminAction(string path, string body, string key)
        {
            Task.Run(() =>
            {
                try
                {
                    AdminPost(path, body, key);
                    Dispatcher.BeginInvoke(new Action(() => RefreshUsers()));
                }
                catch (Exception ex)
                {
                    Dispatcher.BeginInvoke(new Action(() => { adminStatus.Text = ex.Message; adminStatus.Colour = Wrong; }));
                }
            });
        }

        void CreateUser()
        {
            string name = (adminUser.Text ?? "").Trim();
            string pass = (adminPass.Text ?? "").Trim();
            if (name.Length < 3) { adminStatus.Text = "username must be 3+ chars"; adminStatus.Colour = Wrong; return; }
            if (pass.Length < 6) { adminStatus.Text = "password must be 6+ chars"; adminStatus.Colour = Wrong; return; }
            string key = LoadAdminKey();
            if (key == null) return;
            adminStatus.Text = "creating\u2026"; adminStatus.Colour = Faint;
            Task.Run(() =>
            {
                try
                {
                    AdminPost("/admin/create-user", "{\"username\":" + Auth.JsonString(name) + ",\"password\":" + Auth.JsonString(pass) + "}", key);
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        adminUser.Text = ""; adminPass.Text = "";
                        adminStatus.Text = "created " + name; adminStatus.Colour = GreenDot;
                        RefreshUsers();
                    }));
                }
                catch (Exception ex)
                {
                    Dispatcher.BeginInvoke(new Action(() => { adminStatus.Text = ex.Message; adminStatus.Colour = Wrong; }));
                }
            });
        }

        void ChangePassword(string username, string key)
        {
            var w = new Window
            {
                Title = "Change Password", Width = 300, Height = 140, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this, ResizeMode = ResizeMode.NoResize, Background = new SolidColorBrush(Color.FromRgb(0x13, 0x13, 0x15)),
                WindowStyle = WindowStyle.None, AllowsTransparency = true
            };
            var border = new Border { Background = new SolidColorBrush(Color.FromRgb(0x13, 0x13, 0x15)), BorderBrush = AdminBorder, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6) };
            var sp = new StackPanel { Margin = new Thickness(16) };
            sp.Children.Add(new SharpText("new password for " + username, 11, true, Bright));
            var field = Sunken(260, 28);
            field.Background = AdminBg; field.Margin = new Thickness(0, 10, 0, 0);
            var tb = new PasswordBox
            {
                FontSize = 11, FontFamily = SharpText.Font, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Bright, CaretBrush = Bright,
                VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(6, 0, 6, 0), MaxLength = 64, FocusVisualStyle = null
            };
            field.Child = tb;
            sp.Children.Add(field);
            var btns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
            var cancelBtn = MakeKey("cancel", 70, () => w.Close());
            var saveBtn = MakeKey("save", 70, () =>
            {
                if (tb.Password.Length < 6) return;
                w.Close();
                AdminAction("/admin/change-password", "{\"username\":" + Auth.JsonString(username) + ",\"password\":" + Auth.JsonString(tb.Password) + "}", key);
            });
            btns.Children.Add(cancelBtn);
            btns.Children.Add(new Border { Width = 8 });
            btns.Children.Add(saveBtn);
            sp.Children.Add(btns);
            border.Child = sp;
            w.Content = border;
            w.MouseLeftButtonDown += (s, e) => { try { w.DragMove(); } catch { } };
            tb.KeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; saveBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); } };
            w.Loaded += (s, e) => tb.Focus();
            w.ShowDialog();
        }

        void DeleteUser(string username, string key)
        {
            if (MessageBox.Show("Delete " + username + "?\nThis cannot be undone.", "Confirm Delete", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            Task.Run(() =>
            {
                try
                {
                    AdminDelete("/admin/user/" + Uri.EscapeDataString(username), key);
                    Dispatcher.BeginInvoke(new Action(() => RefreshUsers()));
                }
                catch (Exception ex)
                {
                    Dispatcher.BeginInvoke(new Action(() => { adminStatus.Text = ex.Message; adminStatus.Colour = Wrong; }));
                }
            });
        }

        static string AdminGet(string path, string key)
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            var req = (HttpWebRequest)WebRequest.Create(Auth.Server + path);
            req.Method = "GET";
            req.Headers["X-Admin-Key"] = key;
            req.Timeout = 10000;
            using (var r = req.GetResponse())
            using (var sr = new StreamReader(r.GetResponseStream())) return sr.ReadToEnd();
        }

        static string AdminPost(string path, string body, string key)
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            var req = (HttpWebRequest)WebRequest.Create(Auth.Server + path);
            req.Method = "POST";
            req.ContentType = "application/json";
            req.Headers["X-Admin-Key"] = key;
            req.Timeout = 10000;
            var data = Encoding.UTF8.GetBytes(body);
            req.ContentLength = data.Length;
            using (var s = req.GetRequestStream()) s.Write(data, 0, data.Length);
            using (var r = req.GetResponse())
            using (var sr = new StreamReader(r.GetResponseStream())) return sr.ReadToEnd();
        }

        static string AdminDelete(string path, string key)
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            var req = (HttpWebRequest)WebRequest.Create(Auth.Server + path);
            req.Method = "DELETE";
            req.Headers["X-Admin-Key"] = key;
            req.Timeout = 10000;
            using (var r = req.GetResponse())
            using (var sr = new StreamReader(r.GetResponseStream())) return sr.ReadToEnd();
        }

        static void SaveAdminKey(string key)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(adminKeyFile));
                var plain = Encoding.UTF8.GetBytes(key);
                var enc = ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser);
                File.WriteAllBytes(adminKeyFile, enc);
            }
            catch { }
        }

        static string LoadAdminKey()
        {
            try
            {
                if (!File.Exists(adminKeyFile)) return null;
                var enc = File.ReadAllBytes(adminKeyFile);
                var plain = ProtectedData.Unprotect(enc, null, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(plain);
            }
            catch { return null; }
        }

        static List<UserInfo> ParseUserList(string json)
        {
            var list = new List<UserInfo>();
            var s = new System.Web.Script.Serialization.JavaScriptSerializer();
            var arr = s.Deserialize<object[]>(json);
            if (arr == null) return list;
            foreach (Dictionary<string, object> d in arr)
            {
                list.Add(new UserInfo
                {
                    Username = d.ContainsKey("username") ? d["username"] as string ?? "" : "",
                    Hwid = d.ContainsKey("hwid") ? d["hwid"] as string : null,
                    Banned = d.ContainsKey("banned") && (d["banned"] is int ? (int)d["banned"] != 0 : d["banned"] is bool && (bool)d["banned"]),
                    LastLogin = d.ContainsKey("last_login") ? d["last_login"] as string : null,
                });
            }
            return list;
        }
    }

    class UserInfo
    {
        public string Username;
        public string Hwid;
        public bool Banned;
        public string LastLogin;
    }
}
