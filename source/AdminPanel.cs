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
        public const double AdminH = 400;
        Canvas admin = new Canvas();
        bool InAdmin;
        StackPanel userList;
        SharpText adminStatus;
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
            var w = new Window
            {
                Title = "Admin Key", Width = 320, Height = 130, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this, ResizeMode = ResizeMode.NoResize, Background = new SolidColorBrush(Color.FromRgb(0x13, 0x13, 0x15)),
                WindowStyle = WindowStyle.ToolWindow
            };
            var sp = new StackPanel { Margin = new Thickness(12) };
            var label = new SharpText("enter admin key", 11, false, Plain);
            sp.Children.Add(label);
            var tb = new PasswordBox
            {
                FontSize = 11, FontFamily = SharpText.Font, Background = Ink.B(Ink.Hex("#19191C")), Foreground = Bright, CaretBrush = Bright,
                BorderBrush = Ink.B(Ink.Hex("#2C2C31")), BorderThickness = new Thickness(1), Padding = new Thickness(4), Margin = new Thickness(0, 6, 0, 6), MaxLength = 128
            };
            sp.Children.Add(tb);
            var btn = MakeKey("unlock", 80, () =>
            {
                if (tb.Password.Length == 0) return;
                SaveAdminKey(tb.Password);
                w.Close();
                ShowAdmin(true);
            });
            sp.Children.Add(btn);
            tb.KeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); } };
            w.Content = sp;
            w.ShowDialog();
        }

        void BuildAdmin()
        {
            admin.Children.Clear();
            admin.Children.Add(At(new SharpText("admin", 11, true, Bright), Pad, 20));
            var close = MakeKey("x", 30, () => ShowAdmin(false));
            admin.Children.Add(Right(close, Pad, 18));

            admin.Children.Add(At(adminStatus = new SharpText("loading users\u2026", 11, false, Faint), Pad, 40));

            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Width = BarW, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                Margin = new Thickness(Pad, 56, 0, 0), MaxHeight = 200
            };
            userList = new StackPanel();
            scroll.Content = userList;
            admin.Children.Add(scroll);

            admin.Children.Add(At(new SharpText("create user", 11, false, Plain), Pad, 280));

            var userField = Sunken(Half, 26);
            userField.Background = Ink.B(Ink.Hex("#19191C"));
            adminUser = new TextBox
            {
                FontSize = 11, FontFamily = SharpText.Font, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                Foreground = Bright, CaretBrush = Bright, VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(4, 0, 4, 0), MaxLength = 32, FocusVisualStyle = null
            };
            TextOptions.SetTextFormattingMode(adminUser, TextFormattingMode.Display);
            AutomationProperties.SetName(adminUser, "New username");
            userField.Child = adminUser;
            admin.Children.Add(At(userField, Pad, 298));

            var passField = Sunken(Half, 26);
            passField.Background = Ink.B(Ink.Hex("#19191C"));
            adminPass = new TextBox
            {
                FontSize = 11, FontFamily = SharpText.Font, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                Foreground = Bright, CaretBrush = Bright, VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(4, 0, 4, 0), MaxLength = 64, FocusVisualStyle = null
            };
            TextOptions.SetTextFormattingMode(adminPass, TextFormattingMode.Display);
            AutomationProperties.SetName(adminPass, "New password");
            passField.Child = adminPass;
            admin.Children.Add(At(passField, Pad + Half + 8, 298));

            admin.Children.Add(At(new SharpText("username", 9, false, Faint), Pad + 2, 325));
            admin.Children.Add(At(new SharpText("password", 9, false, Faint), Pad + Half + 10, 325));

            var create = MakeKey("+ create", BarW, () => CreateUser());
            admin.Children.Add(At(create, Pad, 340));

            admin.Children.Add(Middle(new SharpText("ctrl+shift+a to toggle", 9, false, Faint), 375));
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
                        adminStatus.Text = users.Count + " user" + (users.Count == 1 ? "" : "s");
                        adminStatus.Colour = Faint;
                        userList.Children.Clear();
                        foreach (var u in users) userList.Children.Add(UserRow(u, key));
                    }));
                }
                catch (Exception ex)
                {
                    Dispatcher.BeginInvoke(new Action(() => { adminStatus.Text = "error: " + ex.Message; adminStatus.Colour = Wrong; }));
                }
            });
        }

        FrameworkElement UserRow(UserInfo u, string key)
        {
            var row = new Border
            {
                Width = BarW, Height = 32, Background = Brushes.Transparent, BorderBrush = Ink.B(Ink.Hex("#2C2C31")),
                BorderThickness = new Thickness(0, 0, 0, 1), Cursor = Cursors.Hand
            };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var name = new SharpText(u.Username, 11, false, Bright) { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
            Grid.SetColumn(name, 0);
            grid.Children.Add(name);

            var info = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
            if (u.Banned) info.Children.Add(new SharpText("banned", 9, false, Wrong) { Margin = new Thickness(4, 0, 0, 0) });
            if (u.Hwid != null && u.Hwid.Length > 0) info.Children.Add(new SharpText("bound", 9, false, Faint) { Margin = new Thickness(4, 0, 0, 0) });
            else info.Children.Add(new SharpText("unbound", 9, false, Faint) { Margin = new Thickness(4, 0, 0, 0) });
            Grid.SetColumn(info, 1);
            grid.Children.Add(info);

            row.Child = grid;

            var menu = new ContextMenu();
            menu.Items.Add(MenuItem("Reset HWID", () => AdminAction("/admin/reset-hwid", "{\"username\":" + Auth.JsonString(u.Username) + "}", key)));
            menu.Items.Add(MenuItem(u.Banned ? "Unban" : "Ban", () => AdminAction("/admin/ban", "{\"username\":" + Auth.JsonString(u.Username) + ",\"banned\":" + (u.Banned ? "false" : "true") + "}", key)));
            menu.Items.Add(MenuItem("Change Password", () => ChangePassword(u.Username, key)));
            menu.Items.Add(MenuItem("Delete", () => DeleteUser(u.Username, key)));
            row.ContextMenu = menu;
            row.MouseRightButtonUp += (s, e) => { menu.IsOpen = true; e.Handled = true; };

            return row;
        }

        MenuItem MenuItem(string text, Action click)
        {
            var m = new MenuItem { Header = text, FontSize = 11, Foreground = Brushes.White };
            m.Click += (s, e) => click();
            return m;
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
                    Dispatcher.BeginInvoke(new Action(() => { adminStatus.Text = "error: " + ex.Message; adminStatus.Colour = Wrong; }));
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
                        adminStatus.Text = "created " + name; adminStatus.Colour = Bright;
                        RefreshUsers();
                    }));
                }
                catch (Exception ex)
                {
                    Dispatcher.BeginInvoke(new Action(() => { adminStatus.Text = "error: " + ex.Message; adminStatus.Colour = Wrong; }));
                }
            });
        }

        void ChangePassword(string username, string key)
        {
            var w = new Window
            {
                Title = "Change Password - " + username, Width = 300, Height = 120, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this, ResizeMode = ResizeMode.NoResize, Background = new SolidColorBrush(Color.FromRgb(0x13, 0x13, 0x15)),
                WindowStyle = WindowStyle.ToolWindow
            };
            var sp = new StackPanel { Margin = new Thickness(12) };
            sp.Children.Add(new SharpText("new password for " + username, 11, false, Plain));
            var tb = new PasswordBox
            {
                FontSize = 11, FontFamily = SharpText.Font, Background = Ink.B(Ink.Hex("#19191C")), Foreground = Bright, CaretBrush = Bright,
                BorderBrush = Ink.B(Ink.Hex("#2C2C31")), BorderThickness = new Thickness(1), Padding = new Thickness(4), Margin = new Thickness(0, 6, 0, 6), MaxLength = 64
            };
            sp.Children.Add(tb);
            var btn = MakeKey("save", 80, () =>
            {
                if (tb.Password.Length < 6) return;
                w.Close();
                AdminAction("/admin/change-password", "{\"username\":" + Auth.JsonString(username) + ",\"password\":" + Auth.JsonString(tb.Password) + "}", key);
            });
            sp.Children.Add(btn);
            tb.KeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); } };
            w.Content = sp;
            w.ShowDialog();
        }

        void DeleteUser(string username, string key)
        {
            if (MessageBox.Show("Delete " + username + "?", "Confirm", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            Task.Run(() =>
            {
                try
                {
                    AdminDelete("/admin/user/" + Uri.EscapeDataString(username), key);
                    Dispatcher.BeginInvoke(new Action(() => RefreshUsers()));
                }
                catch (Exception ex)
                {
                    Dispatcher.BeginInvoke(new Action(() => { adminStatus.Text = "error: " + ex.Message; adminStatus.Colour = Wrong; }));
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
