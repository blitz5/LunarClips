using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace Sovereign
{
    class LoginWindow : Window
    {
        readonly TextBox user;
        readonly PasswordBox pass;
        readonly TextBlock status;
        readonly Button loginBtn;

        public bool Authenticated { get; private set; }

        public LoginWindow()
        {
            Title = "Sovereign";
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            FontFamily = new FontFamily("Segoe UI");

            var card = new Border
            {
                Width = 360, Background = new SolidColorBrush(Color.FromArgb(0xF8, 0x13, 0x13, 0x15)),
                CornerRadius = new CornerRadius(16), BorderBrush = new SolidColorBrush(Color.FromRgb(0x2E, 0x2E, 0x33)),
                BorderThickness = new Thickness(1), Padding = new Thickness(32, 28, 32, 24),
                Effect = new DropShadowEffect { BlurRadius = 40, ShadowDepth = 8, Opacity = 0.6, Color = Colors.Black }
            };

            var stack = new StackPanel();

            var title = new TextBlock { Text = "Sovereign", FontSize = 22, FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 4) };
            var sub = new TextBlock { Text = "Sign in to continue", FontSize = 13,
                Foreground = new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x90)), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 24) };

            stack.Children.Add(title);
            stack.Children.Add(sub);
            stack.Children.Add(Label("Username"));
            user = Field(false);
            stack.Children.Add(user);
            stack.Children.Add(Label("Password"));
            pass = new PasswordBox
            {
                FontSize = 14, Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 0, 20),
                Background = new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1F)),
                Foreground = Brushes.White, BorderBrush = new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x40)),
                BorderThickness = new Thickness(1)
            };
            stack.Children.Add(pass);

            loginBtn = new Button
            {
                Content = "Sign in", FontSize = 14, FontWeight = FontWeights.SemiBold, Padding = new Thickness(0, 10, 0, 10),
                Margin = new Thickness(0, 0, 0, 12), Cursor = Cursors.Hand,
                Background = new SolidColorBrush(Color.FromRgb(0x5B, 0x5B, 0xFF)),
                Foreground = Brushes.White, BorderThickness = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            loginBtn.Click += OnLogin;
            stack.Children.Add(loginBtn);

            status = new TextBlock { FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x55, 0x55)),
                TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 4) };
            stack.Children.Add(status);

            card.Child = stack;

            var drag = new Border { Background = Brushes.Transparent, Child = card };
            drag.MouseLeftButtonDown += (s, e) => { if (e.ChangedButton == MouseButton.Left) DragMove(); };

            Content = drag;

            pass.KeyDown += (s, e) => { if (e.Key == Key.Enter) OnLogin(null, null); };
            user.KeyDown += (s, e) => { if (e.Key == Key.Enter) pass.Focus(); };

            Loaded += (s, e) => user.Focus();
        }

        static TextBlock Label(string text)
        {
            return new TextBlock { Text = text, FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0xAA, 0xAA, 0xB0)),
                Margin = new Thickness(0, 0, 0, 5) };
        }

        static TextBox Field(bool isPassword)
        {
            return new TextBox
            {
                FontSize = 14, Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 0, 14),
                Background = new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1F)),
                Foreground = Brushes.White, BorderBrush = new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x40)),
                BorderThickness = new Thickness(1), CaretBrush = Brushes.White
            };
        }

        void OnLogin(object sender, RoutedEventArgs e)
        {
            string u = user.Text.Trim(), p = pass.Password;
            if (u.Length == 0 || p.Length == 0) { status.Text = "Enter your username and password."; return; }

            loginBtn.IsEnabled = false;
            loginBtn.Content = "Signing in...";
            status.Text = "";

            ThreadPool.QueueUserWorkItem(_ =>
            {
                var result = Auth.Login(u, p);
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (result.Ok)
                    {
                        Authenticated = true;
                        DialogResult = true;
                        Close();
                    }
                    else
                    {
                        status.Text = result.Error;
                        loginBtn.IsEnabled = true;
                        loginBtn.Content = "Sign in";
                    }
                }));
            });
        }
    }
}
