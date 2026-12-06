using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;

namespace PassSec
{
    public enum VaultUiMode
    {
        FirstTimeSetup,
        Locked,
        ActiveUnlocked,
        LeftOpenRecovery
    }

    internal static class UiPalette
    {
        // High-Contrast Distinct Cyber Palette (Zero muddy gray-on-gray!)
        public static readonly SolidColorBrush BgWindow = Freeze(Color.FromRgb(9, 13, 22));       // #090D16 Deep Midnight
        public static readonly SolidColorBrush BgHeader = Freeze(Color.FromRgb(13, 19, 33));      // #0D1321
        public static readonly SolidColorBrush BgCard = Freeze(Color.FromRgb(20, 29, 47));        // #141D2F Distinct Elevated Navy
        public static readonly SolidColorBrush BgInput = Freeze(Color.FromRgb(7, 10, 18));        // #070A12 Pitch Dark Input
        public static readonly SolidColorBrush BgSecondary = Freeze(Color.FromRgb(30, 42, 66));   // #1E2A42 Crisp Button Surface
        public static readonly SolidColorBrush BgSecondaryHover = Freeze(Color.FromRgb(42, 58, 90));

        public static readonly SolidColorBrush BorderCard = Freeze(Color.FromRgb(46, 65, 100));   // #2E4164 Crisp Visible Border
        public static readonly SolidColorBrush BorderInput = Freeze(Color.FromRgb(59, 82, 124));  // #3B527C
        public static readonly SolidColorBrush BorderFocus = Freeze(Color.FromRgb(56, 189, 248)); // #38BDF8 Bright Sky Cyan

        public static readonly SolidColorBrush PrimaryBlue = Freeze(Color.FromRgb(37, 99, 235));  // #2563EB Vivid Sapphire
        public static readonly SolidColorBrush PrimaryBlueHover = Freeze(Color.FromRgb(59, 130, 246));

        public static readonly SolidColorBrush PrimaryEmerald = Freeze(Color.FromRgb(5, 150, 105)); // #059669 Vivid Emerald
        public static readonly SolidColorBrush PrimaryEmeraldHover = Freeze(Color.FromRgb(16, 185, 129));

        public static readonly SolidColorBrush PrimaryAmber = Freeze(Color.FromRgb(217, 119, 6)); // #D97706 Vivid Amber
        public static readonly SolidColorBrush PrimaryAmberHover = Freeze(Color.FromRgb(245, 158, 11));

        public static readonly SolidColorBrush AccentCyan = Freeze(Color.FromRgb(56, 189, 248));
        public static readonly SolidColorBrush AccentEmerald = Freeze(Color.FromRgb(52, 211, 153));
        public static readonly SolidColorBrush AccentAmber = Freeze(Color.FromRgb(251, 191, 36));
        public static readonly SolidColorBrush AccentRed = Freeze(Color.FromRgb(248, 113, 113));

        public static readonly SolidColorBrush TextPrimary = Freeze(Color.FromRgb(248, 250, 252)); // Pure Crisp White
        public static readonly SolidColorBrush TextSecondary = Freeze(Color.FromRgb(163, 180, 204));
        public static readonly SolidColorBrush TextMuted = Freeze(Color.FromRgb(110, 128, 156));

        private static SolidColorBrush Freeze(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }
    }

    internal static class VectorIcons
    {
        // Crisp 24x24 Lucide vector geometries (zero emojis!)
        public const string Shield = "M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10z";
        public const string Lock = "M7 11V7a5 5 0 0 1 10 0v4 M5 11h14a2 2 0 0 1 2 2v7a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-7a2 2 0 0 1 2-2z";
        public const string Unlock = "M7 11V7a5 5 0 0 1 9.9-1 M5 11h14a2 2 0 0 1 2 2v7a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-7a2 2 0 0 1 2-2z";
        public const string Folder = "M22 19a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h5l2 3h9a2 2 0 0 1 2 2z";
        public const string FileDoc = "M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z M14 2v6h6 M16 13H8 M16 17H8 M10 9H8";
        public const string Eye = "M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8z M12 9a3 3 0 1 0 0 6 3 3 0 0 0 0-6z";
        public const string EyeOff = "M17.94 17.94A10.07 10.07 0 0 1 12 20c-7 0-11-8-11-8a18.45 18.45 0 0 1 5.06-5.94 M9.9 4.24A9.12 9.12 0 0 1 12 4c7 0 11 8 11 8a18.5 18.5 0 0 1-2.16 3.19 M1 1l22 22";
        public const string Keypad = "M4 6h16a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2z M6 10h.01 M10 10h.01 M14 10h.01 M18 10h.01 M8 14h8";
        public const string Key = "M21 2l-2 2m-7.61 7.61a5.5 5.5 0 1 1-7.778 7.778 5.5 5.5 0 0 1 7.777-7.777zm0 0L15.5 7.5m0 0l3 3L22 7l-3-3m-3.5 3.5L19 4";
        public const string Copy = "M9 9h11a2 2 0 0 1 2 2v9a2 2 0 0 1-2 2H9a2 2 0 0 1-2-2v-9a2 2 0 0 1 2-2z M5 15H4a2 2 0 0 1-2-2V4a2 2 0 0 1 2-2h9a2 2 0 0 1 2 2v1";
        public const string Search = "M11 19a8 8 0 1 0 0-16 8 8 0 0 0 0 16z M21 21l-4.35-4.35";
        public const string Refresh = "M23 4v6h-6 M1 20v-6h6 M3.51 9a9 9 0 0 1 14.85-3.36L23 10 M1 14l4.64 4.36A9 9 0 0 0 20.49 15";

        public static UIElement Make(string pathData, double size, Brush stroke)
        {
            var geom = Geometry.Parse(pathData);
            if (geom.CanFreeze) geom.Freeze();
            return new Viewbox
            {
                Width = size,
                Height = size,
                Child = new Canvas
                {
                    Width = 24,
                    Height = 24,
                    Children =
                    {
                        new System.Windows.Shapes.Path
                        {
                            Data = geom,
                            Stroke = stroke,
                            StrokeThickness = 2.0,
                            StrokeStartLineCap = PenLineCap.Round,
                            StrokeEndLineCap = PenLineCap.Round,
                            StrokeLineJoin = PenLineJoin.Round
                        }
                    }
                }
            };
        }
    }

    internal static class UiFactory
    {
        public static Button MakeButton(
            string text,
            string iconPath,
            Brush normalBg,
            Brush hoverBg,
            Brush fg,
            Brush borderBrush,
            double height = 42,
            double fontSize = 13.5,
            bool bold = true)
        {
            var btn = new Button
            {
                Height = height,
                Cursor = Cursors.Hand,
                Foreground = fg,
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = fontSize,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                SnapsToDevicePixels = true,
                UseLayoutRounding = true
            };

            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            if (!string.IsNullOrEmpty(iconPath))
            {
                var icon = VectorIcons.Make(iconPath, 15, fg);
                if (!string.IsNullOrEmpty(text))
                    ((FrameworkElement)icon).Margin = new Thickness(0, 0, 8, 0);
                row.Children.Add(icon);
            }

            if (!string.IsNullOrEmpty(text))
            {
                row.Children.Add(new TextBlock
                {
                    Text = text,
                    VerticalAlignment = VerticalAlignment.Center
                });
            }

            // Custom zero-lag ControlTemplate with crisp hover/press states
            var template = new ControlTemplate(typeof(Button));
            var borderFactory = new FrameworkElementFactory(typeof(Border));
            borderFactory.Name = "Bd";
            borderFactory.SetValue(Border.BackgroundProperty, normalBg);
            borderFactory.SetValue(Border.BorderBrushProperty, borderBrush ?? normalBg);
            borderFactory.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            borderFactory.SetValue(Border.PaddingProperty, new Thickness(12, 0, 12, 0));

            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            borderFactory.AppendChild(presenter);

            template.VisualTree = borderFactory;

            var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, hoverBg, "Bd"));
            template.Triggers.Add(hoverTrigger);

            var disabledTrigger = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabledTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45, "Bd"));
            template.Triggers.Add(disabledTrigger);

            btn.Template = template;
            btn.Content = row;
            return btn;
        }
    }

    internal sealed class SecretInputControl : Border
    {
        private readonly PasswordBox _passBox;
        private readonly TextBox _plainBox;
        private bool _revealed;

        public event EventHandler ValueChanged;
        public event EventHandler EnterPressed;

        public string Value
        {
            get { return _revealed ? _plainBox.Text : _passBox.Password; }
            set
            {
                string v = value ?? "";
                _passBox.Password = v;
                _plainBox.Text = v;
                if (_revealed) _plainBox.CaretIndex = v.Length;
            }
        }

        public SecretInputControl(string placeholder, bool showKeypadButton, Window ownerWindow)
        {
            Height = 42;
            Background = UiPalette.BgInput;
            BorderBrush = UiPalette.BorderInput;
            BorderThickness = new Thickness(1.2);
            CornerRadius = new CornerRadius(6);
            SnapsToDevicePixels = true;

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var phBlock = new TextBlock
            {
                Text = placeholder ?? "",
                Foreground = UiPalette.TextMuted,
                FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 0, 0),
                IsHitTestVisible = false
            };

            _passBox = new PasswordBox
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = UiPalette.TextPrimary,
                CaretBrush = UiPalette.AccentCyan,
                FontFamily = new FontFamily("Consolas, Segoe UI"),
                FontSize = 14.5,
                VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(10, 0, 6, 0)
            };
            InputMethod.SetIsInputMethodEnabled(_passBox, false);

            _plainBox = new TextBox
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = UiPalette.TextPrimary,
                CaretBrush = UiPalette.AccentCyan,
                FontFamily = new FontFamily("Consolas, Segoe UI"),
                FontSize = 14.5,
                VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(10, 0, 6, 0),
                Visibility = Visibility.Collapsed
            };
            InputMethod.SetIsInputMethodEnabled(_plainBox, false);

            _passBox.PasswordChanged += delegate
            {
                if (!_revealed)
                {
                    phBlock.Visibility = string.IsNullOrEmpty(_passBox.Password) ? Visibility.Visible : Visibility.Collapsed;
                    if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
                }
            };

            _plainBox.TextChanged += delegate
            {
                if (_revealed)
                {
                    phBlock.Visibility = string.IsNullOrEmpty(_plainBox.Text) ? Visibility.Visible : Visibility.Collapsed;
                    if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
                }
            };

            KeyEventHandler onKey = delegate (object s, KeyEventArgs e)
            {
                if (e.Key == Key.Return && EnterPressed != null)
                {
                    e.Handled = true;
                    EnterPressed(this, EventArgs.Empty);
                }
            };
            _passBox.PreviewKeyDown += onKey;
            _plainBox.PreviewKeyDown += onKey;

            KeyboardFocusChangedEventHandler updateBorder = delegate
            {
                bool focused = _passBox.IsKeyboardFocused || _plainBox.IsKeyboardFocused;
                BorderBrush = focused ? UiPalette.BorderFocus : UiPalette.BorderInput;
            };
            _passBox.GotKeyboardFocus += updateBorder;
            _passBox.LostKeyboardFocus += updateBorder;
            _plainBox.GotKeyboardFocus += updateBorder;
            _plainBox.LostKeyboardFocus += updateBorder;

            grid.Children.Add(phBlock);
            grid.Children.Add(_passBox);
            grid.Children.Add(_plainBox);

            if (showKeypadButton)
            {
                var btnPad = UiFactory.MakeButton("", VectorIcons.Keypad, Brushes.Transparent, UiPalette.BgSecondary, UiPalette.TextSecondary, Brushes.Transparent, 32, 12, false);
                btnPad.Width = 34;
                btnPad.Margin = new Thickness(0, 0, 2, 0);
                btnPad.ToolTip = "Bàn phím ảo xáo trộn chống Keylogger";
                btnPad.Focusable = false;
                btnPad.Click += delegate
                {
                    Window host = ownerWindow ?? Window.GetWindow(this);
                    var mainOwner = host as MainWindow;
                    bool shield = mainOwner != null ? mainOwner.ScreenShieldEnabled : true;
                    var dlg = new ScrambledKeypadWindow(host, this, shield);
                    dlg.ShowDialog();
                    FocusInput();
                };
                Grid.SetColumn(btnPad, 1);
                grid.Children.Add(btnPad);
            }

            var btnEye = UiFactory.MakeButton("", VectorIcons.Eye, Brushes.Transparent, UiPalette.BgSecondary, UiPalette.TextSecondary, Brushes.Transparent, 32, 12, false);
            btnEye.Width = 36;
            btnEye.Margin = new Thickness(0, 0, 4, 0);
            btnEye.ToolTip = "Hiện / Ẩn mật khẩu";
            btnEye.Focusable = false;
            btnEye.Click += delegate
            {
                _revealed = !_revealed;
                var eyeRow = btnEye.Content as StackPanel;
                if (eyeRow != null)
                {
                    eyeRow.Children.Clear();
                    eyeRow.Children.Add(VectorIcons.Make(_revealed ? VectorIcons.EyeOff : VectorIcons.Eye, 15, _revealed ? UiPalette.AccentCyan : UiPalette.TextSecondary));
                }
                if (_revealed)
                {
                    _plainBox.Text = _passBox.Password;
                    _passBox.Visibility = Visibility.Collapsed;
                    _plainBox.Visibility = Visibility.Visible;
                    _plainBox.Focus();
                    _plainBox.CaretIndex = _plainBox.Text.Length;
                }
                else
                {
                    _passBox.Password = _plainBox.Text;
                    _plainBox.Visibility = Visibility.Collapsed;
                    _passBox.Visibility = Visibility.Visible;
                    _passBox.Focus();
                }
            };
            Grid.SetColumn(btnEye, 2);
            grid.Children.Add(btnEye);

            Child = grid;
        }

        public void AppendChar(char c)
        {
            Value = Value + c;
        }

        public void Backspace()
        {
            string v = Value;
            if (v.Length > 0)
                Value = v.Substring(0, v.Length - 1);
        }

        public void FocusInput()
        {
            if (_revealed) _plainBox.Focus();
            else _passBox.Focus();
        }
    }

    public sealed class MainWindow : Window
    {
        public const string FolderName = "KhoMatKhau";
        public const string VaultFileName = "KhoDuLieu.lock";
        private const uint AutoLockIdleMs = 15 * 60 * 1000;

        private readonly string _baseDir;
        private readonly string _folderPath;
        private readonly string _vaultFilePath;

        private bool _screenShield = true;
        internal bool ScreenShieldEnabled { get { return _screenShield; } }
        private bool _autoLock = true;
        private bool _isBusy;
        private DateTime _busyLastHeartbeatUtc;
        private bool _closingIntentionally;

        private byte[] _encryptedSessionPass;
        private byte[] _encryptedSessionRecovery;
        private string _sessionHint = "";
        private readonly byte[] _sessionEntropy;

        private VaultUiMode _mode;
        private VaultMetadata _cachedMeta;

        // UI Elements
        private Border _badgePill;
        private TextBlock _badgeText;
        private TextBlock _subtitleText;
        private Button _btnShieldToggle;
        private Border _cardContainer;
        private ProgressBar _busyBar;
        private TextBlock _lblStatus;
        private TextBlock _lblLiveFolderStats;
        private DispatcherTimer _timer;

        public MainWindow(string baseDir)
        {
            _baseDir = baseDir;
            _folderPath = System.IO.Path.Combine(_baseDir, FolderName);
            _vaultFilePath = System.IO.Path.Combine(_baseDir, VaultFileName);

            CryptoVault.RecoverInterruptedBackupIfNeeded(_vaultFilePath);

            _sessionEntropy = new byte[32];
            using (var rng = new RNGCryptoServiceProvider())
            {
                rng.GetBytes(_sessionEntropy);
            }

            Title = "PassSec";
            Width = 460;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.CanMinimize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = UiPalette.BgWindow;
            Foreground = UiPalette.TextPrimary;
            FontFamily = new FontFamily("Segoe UI");
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;

            BuildChrome();
            DetermineModeAndRender();

            SystemEvents.SessionSwitch += OnSessionSwitch;
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _timer.Tick += OnTimerTick;
            _timer.Start();

            SourceInitialized += delegate
            {
                NativeWin32.ApplyDarkTitleBar(this, _screenShield);
            };
        }

        private void SafeUi(Action action)
        {
            if (Dispatcher.CheckAccess())
                action();
            else
                Dispatcher.BeginInvoke(action);
        }

        private void BuildChrome()
        {
            var root = new StackPanel();

            // Clean Compact Header
            var header = new Border
            {
                Background = UiPalette.BgHeader,
                BorderBrush = UiPalette.BorderCard,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(20, 14, 20, 14)
            };

            var hGrid = new Grid();
            hGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            hGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var emblem = new Border
            {
                Width = 38,
                Height = 38,
                CornerRadius = new CornerRadius(8),
                Background = UiPalette.BgCard,
                BorderBrush = UiPalette.BorderCard,
                BorderThickness = new Thickness(1),
                Child = VectorIcons.Make(VectorIcons.Shield, 18, UiPalette.AccentCyan),
                Margin = new Thickness(0, 0, 12, 0)
            };
            Grid.SetColumn(emblem, 0);
            hGrid.Children.Add(emblem);

            var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            titleRow.Children.Add(new TextBlock
            {
                Text = "PassSec",
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Foreground = UiPalette.TextPrimary,
                Margin = new Thickness(0, 0, 8, 0)
            });

            _badgeText = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold };
            _badgePill = new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(7, 2, 7, 2),
                VerticalAlignment = VerticalAlignment.Center,
                Child = _badgeText
            };
            titleRow.Children.Add(_badgePill);
            titleStack.Children.Add(titleRow);

            _subtitleText = new TextBlock
            {
                FontSize = 11.5,
                Foreground = UiPalette.TextSecondary,
                Margin = new Thickness(0, 2, 0, 0)
            };
            titleStack.Children.Add(_subtitleText);
            Grid.SetColumn(titleStack, 1);
            hGrid.Children.Add(titleStack);

            _btnShieldToggle = UiFactory.MakeButton("Chống chụp: BẬT", null, UiPalette.BgCard, UiPalette.BgSecondaryHover, UiPalette.AccentEmerald, UiPalette.BorderCard, 28, 11, true);
            _btnShieldToggle.ToolTip = "Chặn phần mềm gián điệp chụp trộm màn hình";
            _btnShieldToggle.Click += delegate
            {
                _screenShield = !_screenShield;
                NativeWin32.SetScreenCaptureShield(NativeWin32.GetHwnd(this), _screenShield);
                UpdateShieldButtonVisual();
            };
            Grid.SetColumn(_btnShieldToggle, 2);
            hGrid.Children.Add(_btnShieldToggle);

            header.Child = hGrid;
            root.Children.Add(header);

            // Indeterminate thin busy bar
            _busyBar = new ProgressBar
            {
                Height = 3,
                IsIndeterminate = true,
                BorderThickness = new Thickness(0),
                Background = UiPalette.BgHeader,
                Foreground = UiPalette.AccentCyan,
                Visibility = Visibility.Collapsed
            };
            root.Children.Add(_busyBar);

            // Elevated High-Contrast Main Card
            _cardContainer = new Border
            {
                Margin = new Thickness(18, 16, 18, 18),
                Padding = new Thickness(20),
                Background = UiPalette.BgCard,
                BorderBrush = UiPalette.BorderCard,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10)
            };
            root.Children.Add(_cardContainer);

            Content = root;
        }

        private void UpdateShieldButtonVisual()
        {
            var tb = ((StackPanel)_btnShieldToggle.Content).Children[0] as TextBlock;
            if (tb != null)
                tb.Text = _screenShield ? "Chống chụp: BẬT" : "Chống chụp: TẮT";
            _btnShieldToggle.Foreground = _screenShield ? UiPalette.AccentEmerald : UiPalette.AccentAmber;
        }

        private void DetermineModeAndRender(string statusMsg = null, Brush statusColor = null)
        {
            bool hasVault = File.Exists(_vaultFilePath);
            bool hasFolder = Directory.Exists(_folderPath);

            if (_encryptedSessionPass != null && hasFolder)
            {
                RenderMode(VaultUiMode.ActiveUnlocked, statusMsg, statusColor);
                return;
            }

            if (hasVault && !hasFolder)
            {
                LoadMetaSafe();
                RenderMode(VaultUiMode.Locked, statusMsg, statusColor);
                return;
            }

            if (hasVault && hasFolder)
            {
                int fCount, dCount;
                CryptoVault.CountFolderItems(_folderPath, out fCount, out dCount);
                if (fCount == 0 && dCount == 0)
                {
                    try { Directory.Delete(_folderPath, false); } catch { }
                    LoadMetaSafe();
                    RenderMode(VaultUiMode.Locked, statusMsg, statusColor);
                }
                else
                {
                    LoadMetaSafe();
                    RenderMode(VaultUiMode.LeftOpenRecovery, statusMsg, statusColor);
                }
                return;
            }

            if (!hasFolder)
            {
                try { Directory.CreateDirectory(_folderPath); } catch { }
            }
            RenderMode(VaultUiMode.FirstTimeSetup, statusMsg, statusColor);
        }

        private void SetBadge(string text, Brush fg, Color bgBase)
        {
            _badgeText.Text = text;
            _badgeText.Foreground = fg;
            _badgePill.Background = new SolidColorBrush(Color.FromArgb(38, bgBase.R, bgBase.G, bgBase.B));
            _badgePill.BorderBrush = new SolidColorBrush(Color.FromArgb(110, bgBase.R, bgBase.G, bgBase.B));
            _badgePill.BorderThickness = new Thickness(1);
        }

        private void RenderMode(VaultUiMode mode, string initialStatus = null, Brush statusBrush = null)
        {
            _mode = mode;
            _lblLiveFolderStats = null;
            var stack = new StackPanel();

            if (mode == VaultUiMode.Locked)
            {
                SetBadge("Đã khóa", UiPalette.AccentCyan, Color.FromRgb(56, 189, 248));
                _subtitleText.Text = BuildVaultSubtitle();

                var passInput = new SecretInputControl("Nhập mật khẩu mở kho...", true, this);
                stack.Children.Add(passInput);

                _lblStatus = MakeStatusBlock(initialStatus, statusBrush);
                stack.Children.Add(_lblStatus);

                // 2 BOLD, DISTINCT HIGH-CONTRAST ACTION BUTTONS
                var btnGrid = new Grid { Margin = new Thickness(0, 4, 0, 0) };
                btnGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                btnGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
                btnGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var btnOpenDir = UiFactory.MakeButton(
                    "Mở Thư Mục",
                    VectorIcons.Folder,
                    UiPalette.PrimaryBlue,
                    UiPalette.PrimaryBlueHover,
                    Brushes.White,
                    UiPalette.PrimaryBlueHover,
                    44, 13.5, true);

                var btnRamView = UiFactory.MakeButton(
                    "Xem Nhanh (RAM)",
                    VectorIcons.FileDoc,
                    UiPalette.PrimaryEmerald,
                    UiPalette.PrimaryEmeraldHover,
                    Brushes.White,
                    UiPalette.PrimaryEmeraldHover,
                    44, 13.5, true);

                Grid.SetColumn(btnOpenDir, 0);
                Grid.SetColumn(btnRamView, 2);
                btnGrid.Children.Add(btnOpenDir);
                btnGrid.Children.Add(btnRamView);
                stack.Children.Add(btnGrid);

                passInput.EnterPressed += delegate { DoUnlockToDisk(passInput.Value); };
                btnOpenDir.Click += delegate { DoUnlockToDisk(passInput.Value); };
                btnRamView.Click += delegate { DoOpenRamViewer(passInput.Value); };

                // Minimal Auxiliary Links
                bool hasHint = !string.IsNullOrEmpty(_cachedMeta.PasswordHint);
                bool hasRec = _cachedMeta.HasRecoveryKey;
                if (hasHint || hasRec)
                {
                    var auxRow = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Margin = new Thickness(0, 14, 0, 0)
                    };

                    if (hasHint)
                    {
                        var btnHint = UiFactory.MakeButton("Xem gợi ý", null, UiPalette.BgSecondary, UiPalette.BgSecondaryHover, UiPalette.TextSecondary, UiPalette.BorderCard, 30, 12, false);
                        btnHint.Margin = new Thickness(0, 0, hasRec ? 8 : 0, 0);
                        btnHint.Click += delegate
                        {
                            ShowStatus("Gợi ý: " + _cachedMeta.PasswordHint, UiPalette.AccentAmber);
                        };
                        auxRow.Children.Add(btnHint);
                    }

                    if (hasRec)
                    {
                        var btnRec = UiFactory.MakeButton("Quên mật khẩu?", VectorIcons.Key, UiPalette.BgSecondary, UiPalette.BgSecondaryHover, UiPalette.TextSecondary, UiPalette.BorderCard, 30, 12, false);
                        btnRec.Click += delegate { OpenRecoveryResetDialog(false); };
                        auxRow.Children.Add(btnRec);
                    }

                    stack.Children.Add(auxRow);
                }

                _cardContainer.Child = stack;
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate { passInput.FocusInput(); }));
            }
            else if (mode == VaultUiMode.ActiveUnlocked)
            {
                SetBadge("Đang mở", UiPalette.AccentEmerald, Color.FromRgb(16, 185, 129));
                _subtitleText.Text = "Đóng cửa sổ hoặc nhấn Khóa để bảo vệ lại";

                var statBanner = new Border
                {
                    Background = UiPalette.BgInput,
                    BorderBrush = UiPalette.PrimaryEmerald,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(12, 10, 12, 10)
                };
                _lblLiveFolderStats = new TextBlock
                {
                    Text = GetFolderStatsText(),
                    Foreground = UiPalette.AccentEmerald,
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold
                };
                statBanner.Child = _lblLiveFolderStats;
                stack.Children.Add(statBanner);

                _lblStatus = MakeStatusBlock(initialStatus, statusBrush);
                stack.Children.Add(_lblStatus);

                var btnLockNow = UiFactory.MakeButton(
                    "Khóa Kho & Đóng",
                    VectorIcons.Lock,
                    UiPalette.PrimaryEmerald,
                    UiPalette.PrimaryEmeraldHover,
                    Brushes.White,
                    UiPalette.PrimaryEmeraldHover,
                    46, 14, true);
                btnLockNow.Click += delegate { TriggerSessionLockAndClose(false); };
                stack.Children.Add(btnLockNow);

                var utilGrid = new Grid { Margin = new Thickness(0, 10, 0, 0) };
                utilGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                utilGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
                utilGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                utilGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
                utilGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var bDir = UiFactory.MakeButton("Mở thư mục", VectorIcons.Folder, UiPalette.BgSecondary, UiPalette.BgSecondaryHover, UiPalette.TextPrimary, UiPalette.BorderCard, 34, 12, false);
                bDir.Click += delegate { OpenExplorer(); };

                var bPass = UiFactory.MakeButton("Đổi mật khẩu", VectorIcons.Key, UiPalette.BgSecondary, UiPalette.BgSecondaryHover, UiPalette.TextPrimary, UiPalette.BorderCard, 34, 12, false);
                bPass.Click += delegate { OpenChangePasswordDialog(); };

                var bRot = UiFactory.MakeButton("Mã cứu hộ", VectorIcons.Refresh, UiPalette.BgSecondary, UiPalette.BgSecondaryHover, UiPalette.TextPrimary, UiPalette.BorderCard, 34, 12, false);
                bRot.Click += delegate { DoRotateRecoveryKey(); };

                Grid.SetColumn(bDir, 0);
                Grid.SetColumn(bPass, 2);
                Grid.SetColumn(bRot, 4);
                utilGrid.Children.Add(bDir);
                utilGrid.Children.Add(bPass);
                utilGrid.Children.Add(bRot);
                stack.Children.Add(utilGrid);

                var chkAuto = new CheckBox
                {
                    Content = "Tự động khóa khi khóa máy (Win+L) hoặc nghỉ 15 phút",
                    IsChecked = _autoLock,
                    Foreground = UiPalette.TextSecondary,
                    FontSize = 12,
                    Margin = new Thickness(0, 12, 0, 0)
                };
                chkAuto.Checked += delegate { _autoLock = true; };
                chkAuto.Unchecked += delegate { _autoLock = false; };
                stack.Children.Add(chkAuto);

                _cardContainer.Child = stack;
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate { btnLockNow.Focus(); }));
            }
            else if (mode == VaultUiMode.FirstTimeSetup)
            {
                SetBadge("Thiết lập mới", UiPalette.AccentCyan, Color.FromRgb(56, 189, 248));
                _subtitleText.Text = "Khởi tạo kho bảo mật lần đầu";

                var btnOpenFolder = UiFactory.MakeButton("Mở thư mục KhoMatKhau để bỏ tệp vào", VectorIcons.Folder, UiPalette.BgSecondary, UiPalette.BgSecondaryHover, UiPalette.TextPrimary, UiPalette.BorderCard, 38, 12.5, true);
                btnOpenFolder.Click += delegate { OpenExplorer(); };
                stack.Children.Add(btnOpenFolder);

                _lblLiveFolderStats = new TextBlock
                {
                    Text = GetFolderStatsText(),
                    Foreground = UiPalette.AccentEmerald,
                    FontSize = 12,
                    Margin = new Thickness(2, 6, 0, 12)
                };
                stack.Children.Add(_lblLiveFolderStats);

                var pass1 = new SecretInputControl("Đặt mật khẩu mới (tối thiểu 4 ký tự)...", true, this);
                stack.Children.Add(pass1);

                var strengthText = new TextBlock
                {
                    Text = "Độ mạnh: Chưa nhập",
                    FontSize = 11.5,
                    Foreground = UiPalette.TextMuted,
                    Margin = new Thickness(2, 5, 0, 8)
                };
                pass1.ValueChanged += delegate { UpdateStrengthLabel(pass1.Value, strengthText); };
                stack.Children.Add(strengthText);

                var pass2 = new SecretInputControl("Nhập lại mật khẩu xác nhận...", false, this);
                stack.Children.Add(pass2);

                var hintBorder = new Border
                {
                    Height = 38,
                    Margin = new Thickness(0, 10, 0, 0),
                    Background = UiPalette.BgInput,
                    BorderBrush = UiPalette.BorderInput,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6)
                };
                var hintGrid = new Grid();
                var hintPh = new TextBlock
                {
                    Text = "Gợi ý nhớ mật khẩu (tùy chọn)...",
                    Foreground = UiPalette.TextMuted,
                    FontSize = 12.5,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(12, 0, 0, 0),
                    IsHitTestVisible = false
                };
                var txtHint = new TextBox
                {
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Foreground = UiPalette.TextPrimary,
                    CaretBrush = UiPalette.AccentCyan,
                    FontSize = 13,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    Padding = new Thickness(10, 0, 10, 0)
                };
                txtHint.TextChanged += delegate
                {
                    hintPh.Visibility = string.IsNullOrEmpty(txtHint.Text) ? Visibility.Visible : Visibility.Collapsed;
                };
                hintGrid.Children.Add(hintPh);
                hintGrid.Children.Add(txtHint);
                hintBorder.Child = hintGrid;
                stack.Children.Add(hintBorder);

                _lblStatus = MakeStatusBlock(initialStatus, statusBrush);
                stack.Children.Add(_lblStatus);

                var btnCreate = UiFactory.MakeButton(
                    "Tạo Kho & Nhận Mã Cứu Hộ",
                    VectorIcons.Shield,
                    UiPalette.PrimaryBlue,
                    UiPalette.PrimaryBlueHover,
                    Brushes.White,
                    UiPalette.PrimaryBlueHover,
                    44, 13.5, true);
                btnCreate.Click += delegate { DoFirstTimeSetup(pass1.Value, pass2.Value, txtHint.Text); };
                stack.Children.Add(btnCreate);

                _cardContainer.Child = stack;
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate { pass1.FocusInput(); }));
            }
            else if (mode == VaultUiMode.LeftOpenRecovery)
            {
                SetBadge("Chưa khóa", UiPalette.AccentAmber, Color.FromRgb(245, 158, 11));
                _subtitleText.Text = "Thư mục KhoMatKhau đang mở từ phiên trước";

                _lblLiveFolderStats = new TextBlock
                {
                    Text = GetFolderStatsText(),
                    Foreground = UiPalette.AccentAmber,
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(0, 0, 0, 10)
                };
                stack.Children.Add(_lblLiveFolderStats);

                var passInput = new SecretInputControl("Nhập mật khẩu hiện tại để khóa lại...", true, this);
                stack.Children.Add(passInput);

                _lblStatus = MakeStatusBlock(initialStatus, statusBrush);
                stack.Children.Add(_lblStatus);

                var btnRelock = UiFactory.MakeButton(
                    "Khóa Kho & Đóng",
                    VectorIcons.Lock,
                    UiPalette.PrimaryAmber,
                    UiPalette.PrimaryAmberHover,
                    Brushes.White,
                    UiPalette.PrimaryAmberHover,
                    44, 13.5, true);

                passInput.EnterPressed += delegate { DoRelockOpenFolder(passInput.Value); };
                btnRelock.Click += delegate { DoRelockOpenFolder(passInput.Value); };
                stack.Children.Add(btnRelock);

                var subGrid = new Grid { Margin = new Thickness(0, 10, 0, 0) };
                subGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                subGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
                subGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var bView = UiFactory.MakeButton("Xem thư mục", VectorIcons.Folder, UiPalette.BgSecondary, UiPalette.BgSecondaryHover, UiPalette.TextPrimary, UiPalette.BorderCard, 34, 12, false);
                bView.Click += delegate { OpenExplorer(); };

                var bForgot = UiFactory.MakeButton("Dùng Mã Cứu Hộ", VectorIcons.Key, UiPalette.BgSecondary, UiPalette.BgSecondaryHover, UiPalette.TextPrimary, UiPalette.BorderCard, 34, 12, false);
                bForgot.Click += delegate { OpenRecoveryResetDialog(true); };

                Grid.SetColumn(bView, 0);
                Grid.SetColumn(bForgot, 2);
                subGrid.Children.Add(bView);
                subGrid.Children.Add(bForgot);
                stack.Children.Add(subGrid);

                _cardContainer.Child = stack;
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate { passInput.FocusInput(); }));
            }
        }

        private static TextBlock MakeStatusBlock(string msg, Brush brush)
        {
            return new TextBlock
            {
                Text = msg ?? "",
                Foreground = brush ?? UiPalette.AccentRed,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                MinHeight = 18,
                Margin = new Thickness(2, 8, 2, 8)
            };
        }

        private static void UpdateStrengthLabel(string pw, TextBlock lbl)
        {
            double bits = CryptoVault.EstimatePasswordEntropyBits(pw);
            if (bits <= 0)
            {
                lbl.Text = "Độ mạnh: Chưa nhập";
                lbl.Foreground = UiPalette.TextMuted;
            }
            else if (bits < 34)
            {
                lbl.Text = "Độ mạnh: Yếu (nên thêm chữ hoa, số, ký tự)";
                lbl.Foreground = UiPalette.AccentRed;
            }
            else if (bits < 54)
            {
                lbl.Text = "Độ mạnh: Khá ổn";
                lbl.Foreground = UiPalette.AccentAmber;
            }
            else if (bits < 75)
            {
                lbl.Text = "Độ mạnh: Mạnh — An toàn cao";
                lbl.Foreground = UiPalette.AccentCyan;
            }
            else
            {
                lbl.Text = "Độ mạnh: Siêu mạnh — Chuẩn Quân Đội";
                lbl.Foreground = UiPalette.AccentEmerald;
            }
        }

        private void ShowStatus(string text, Brush brush)
        {
            if (_lblStatus != null)
            {
                _lblStatus.Foreground = brush;
                _lblStatus.Text = text;
            }
        }

        private void SetBusy(bool busy, string statusText = null)
        {
            _isBusy = busy;
            if (busy) _busyLastHeartbeatUtc = DateTime.UtcNow;
            _busyBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            _cardContainer.IsEnabled = !busy;
            if (!string.IsNullOrEmpty(statusText))
                ShowStatus(statusText, UiPalette.AccentCyan);
        }

        private void ReportBusyProgress(string msg)
        {
            _busyLastHeartbeatUtc = DateTime.UtcNow;
            if (!string.IsNullOrEmpty(msg))
                SafeUi(delegate { ShowStatus(msg, UiPalette.AccentCyan); });
        }

        private void DoUnlockToDisk(string password)
        {
            if (_isBusy) return;
            if (string.IsNullOrEmpty(password))
            {
                ShowStatus("Vui lòng nhập mật khẩu!", UiPalette.AccentRed);
                return;
            }

            byte[] passBytes = CryptoVault.PasswordToUtf8(password);
            UnlockToDiskFromBytes(passBytes);
        }

        private void UnlockToDiskFromBytes(byte[] passBytes)
        {
            SetBusy(true, "Đang mở khóa kho...");
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    RecoveryMaterial recMat;
                    string hint;
                    CryptoVault.UnlockVaultWithPassword(_vaultFilePath, _folderPath, passBytes, out recMat, out hint, ReportBusyProgress);

                    SafeUi(delegate
                    {
                        try
                        {
                            SetSessionState(passBytes, recMat, hint);
                            SetBusy(false);
                            RenderMode(VaultUiMode.ActiveUnlocked);
                            OpenExplorer();
                        }
                        finally
                        {
                            Array.Clear(passBytes, 0, passBytes.Length);
                            if (recMat != null) recMat.Clear();
                        }
                    });
                }
                catch (VaultAuthException authEx)
                {
                    Array.Clear(passBytes, 0, passBytes.Length);
                    Thread.Sleep(250);
                    SafeUi(delegate
                    {
                        SetBusy(false);
                        ShowStatus(authEx.Message, UiPalette.AccentRed);
                    });
                }
                catch (Exception ex)
                {
                    Array.Clear(passBytes, 0, passBytes.Length);
                    SafeUi(delegate
                    {
                        SetBusy(false);
                        ShowStatus(ex.Message, UiPalette.AccentRed);
                    });
                }
            });
        }

        private void DoOpenRamViewer(string password)
        {
            if (_isBusy) return;
            if (string.IsNullOrEmpty(password))
            {
                ShowStatus("Nhập mật khẩu trước khi mở Xem Nhanh!", UiPalette.AccentRed);
                return;
            }

            byte[] passBytes = CryptoVault.PasswordToUtf8(password);
            SetBusy(true, "Đang mở nhanh trên RAM...");

            ThreadPool.QueueUserWorkItem(delegate
            {
                RamVaultSession session = null;
                try
                {
                    session = CryptoVault.OpenRamSession(_vaultFilePath, passBytes, ReportBusyProgress);

                    SafeUi(delegate
                    {
                        SetBusy(false);
                        ShowStatus("", UiPalette.TextSecondary);

                        bool extractToDisk = false;
                        Hide();
                        try
                        {
                            var viewer = new RamViewerWindow(session, _screenShield);
                            if (viewer.ShowDialog() == true && viewer.RequestExtractToDisk)
                                extractToDisk = true;
                        }
                        finally
                        {
                            session.Dispose();
                            Show();
                            Activate();
                        }

                        if (extractToDisk)
                        {
                            UnlockToDiskFromBytes(passBytes);
                        }
                        else
                        {
                            Array.Clear(passBytes, 0, passBytes.Length);
                            RenderMode(VaultUiMode.Locked, "Đã đóng Xem Nhanh (0 dấu vết trên ổ cứng).", UiPalette.AccentEmerald);
                        }
                    });
                }
                catch (VaultAuthException authEx)
                {
                    if (session != null) session.Dispose();
                    Array.Clear(passBytes, 0, passBytes.Length);
                    Thread.Sleep(250);
                    SafeUi(delegate
                    {
                        SetBusy(false);
                        ShowStatus(authEx.Message, UiPalette.AccentRed);
                    });
                }
                catch (Exception ex)
                {
                    if (session != null) session.Dispose();
                    Array.Clear(passBytes, 0, passBytes.Length);
                    SafeUi(delegate
                    {
                        SetBusy(false);
                        ShowStatus(ex.Message, UiPalette.AccentRed);
                    });
                }
            });
        }

        private void DoFirstTimeSetup(string p1, string p2, string rawHint)
        {
            if (_isBusy) return;
            if (p1.Length < 4)
            {
                ShowStatus("Mật khẩu cần ít nhất 4 ký tự!", UiPalette.AccentRed);
                return;
            }
            if (!string.Equals(p1, p2, StringComparison.Ordinal))
            {
                ShowStatus("Mật khẩu xác nhận không khớp!", UiPalette.AccentRed);
                return;
            }

            string cleanHint;
            try
            {
                cleanHint = CryptoVault.ValidateAndCleanHint(p1, rawHint);
            }
            catch (Exception ex)
            {
                ShowStatus(ex.Message, UiPalette.AccentRed);
                return;
            }

            if (!Directory.Exists(_folderPath))
                Directory.CreateDirectory(_folderPath);

            List<string> preLocked = CryptoVault.GetLockedFilesInFolder(_folderPath);
            if (preLocked.Count > 0)
            {
                ShowLockedFilesWarning(preLocked);
                return;
            }

            int fCount, dCount;
            CryptoVault.CountFolderItems(_folderPath, out fCount, out dCount);
            if (fCount == 0 && dCount == 0)
            {
                if (!TacticalModal.Confirm(this, "Thư mục đang trống", "KhoMatKhau hiện chưa có tệp nào.\nBạn vẫn muốn khóa thử kho trống ngay bây giờ chứ?", _screenShield))
                {
                    OpenExplorer();
                    return;
                }
            }

            string recCode;
            RecoveryMaterial recMat;
            CryptoVault.GenerateNewRecoveryKey(out recCode, out recMat);

            var cardWin = new RecoveryCardWindow(this, _baseDir, recCode, true, _screenShield);
            if (cardWin.ShowDialog() != true)
            {
                recMat.Clear();
                return;
            }

            byte[] passBytes = CryptoVault.PasswordToUtf8(p1);
            ExecuteLockAndClose(passBytes, recMat, cleanHint, false, false);
        }

        private void DoRelockOpenFolder(string password)
        {
            if (_isBusy) return;
            if (string.IsNullOrEmpty(password))
            {
                ShowStatus("Hãy nhập mật khẩu kho hiện tại!", UiPalette.AccentRed);
                return;
            }

            if (!ConfirmIfEmptyBeforeOverwrite()) return;
            byte[] passBytes = CryptoVault.PasswordToUtf8(password);
            ExecuteLockAndClose(passBytes, null, null, File.Exists(_vaultFilePath), false);
        }

        private bool ConfirmIfEmptyBeforeOverwrite()
        {
            if (!Directory.Exists(_folderPath) || !File.Exists(_vaultFilePath)) return true;
            int fCount, dCount;
            CryptoVault.CountFolderItems(_folderPath, out fCount, out dCount);
            if (fCount == 0 && dCount == 0)
            {
                return TacticalModal.Confirm(
                    this,
                    "Cảnh báo kho trống",
                    "Thư mục KhoMatKhau hiện đang trống (0 tệp)!\nBạn có chắc chắn muốn lưu trạng thái trống không?",
                    _screenShield);
            }
            return true;
        }

        private void TriggerSessionLockAndClose(bool silentAutoLock)
        {
            if (_isBusy) return;
            if (!Directory.Exists(_folderPath))
            {
                CloseAppImmediately();
                return;
            }

            if (silentAutoLock)
            {
                int fCount, dCount;
                CryptoVault.CountFolderItems(_folderPath, out fCount, out dCount);
                if (fCount == 0 && dCount == 0 && File.Exists(_vaultFilePath))
                    return;
            }
            else if (!ConfirmIfEmptyBeforeOverwrite())
            {
                return;
            }

            byte[] passBytes = GetSessionPasswordCopy();
            if (passBytes == null || passBytes.Length == 0)
            {
                RenderMode(VaultUiMode.LeftOpenRecovery);
                return;
            }

            RecoveryMaterial recCopy = GetSessionRecoveryCopy();
            ExecuteLockAndClose(passBytes, recCopy, _sessionHint, false, silentAutoLock);
        }

        private void ExecuteLockAndClose(
            byte[] passBytes,
            RecoveryMaterial recMat,
            string hint,
            bool verifyExistingFirst,
            bool silentOnLockedFiles)
        {
            SetBusy(true, "Đang khóa & bảo vệ dữ liệu...");

            ThreadPool.QueueUserWorkItem(delegate
            {
                RecoveryMaterial effectiveRec = recMat;
                string effectiveHint = hint ?? "";
                try
                {
                    if (verifyExistingFirst && File.Exists(_vaultFilePath))
                    {
                        RecoveryMaterial extRec;
                        string extHint;
                        if (!CryptoVault.VerifyAndExtractSlot1(_vaultFilePath, passBytes, out extRec, out extHint))
                            throw new VaultAuthException("Mật khẩu không khớp với kho hiện tại!");
                        effectiveRec = extRec;
                        effectiveHint = extHint;
                    }

                    CryptoVault.LockFolder(_folderPath, _vaultFilePath, passBytes, effectiveRec, effectiveHint, ReportBusyProgress, true);

                    SafeUi(delegate
                    {
                        ClearSessionState();
                        CloseAppImmediately();
                    });
                }
                catch (VaultAuthException authEx)
                {
                    Thread.Sleep(250);
                    SafeUi(delegate
                    {
                        SetBusy(false);
                        ShowStatus(authEx.Message, UiPalette.AccentRed);
                    });
                }
                catch (VaultEmptyDirLockedException)
                {
                    SafeUi(delegate
                    {
                        ClearSessionState();
                        SetBusy(false);
                        LoadMetaSafe();
                        RenderMode(VaultUiMode.Locked, "Đã khóa an toàn & xóa sạch tệp! (Đóng cửa sổ Explorer đang mở KhoMatKhau là xong)", UiPalette.AccentEmerald);
                    });
                }
                catch (VaultLockedFilesException lockedEx)
                {
                    SafeUi(delegate
                    {
                        SetBusy(false);
                        ShowStatus("Hãy đóng tệp đang mở trong Word/Excel trước khi khóa!", UiPalette.AccentAmber);
                        if (!silentOnLockedFiles)
                            ShowLockedFilesWarning(lockedEx.LockedFiles);
                    });
                }
                catch (Exception ex)
                {
                    SafeUi(delegate
                    {
                        SetBusy(false);
                        ShowStatus(ex.Message, UiPalette.AccentRed);
                    });
                }
                finally
                {
                    Array.Clear(passBytes, 0, passBytes.Length);
                    if (effectiveRec != null) effectiveRec.Clear();
                }
            });
        }

        private void OpenRecoveryResetDialog(bool isRelockOpenFolder)
        {
            if (_isBusy) return;
            var dlg = new RecoveryResetWindow(this, isRelockOpenFolder, _screenShield);
            if (dlg.ShowDialog() != true) return;

            string code = dlg.RecoveryCode;
            string newPass = dlg.NewPassword;
            string newHint = dlg.NewHint;
            byte[] newPassBytes = CryptoVault.PasswordToUtf8(newPass);

            SetBusy(true, "Đang khôi phục bằng Mã Cứu Hộ...");
            ThreadPool.QueueUserWorkItem(delegate
            {
                RecoveryMaterial recMat = null;
                bool handedToUi = false;
                try
                {
                    string oldHint;
                    if (isRelockOpenFolder)
                    {
                        if (!CryptoVault.VerifyAndExtractSlot2(_vaultFilePath, code, out recMat, out oldHint))
                            throw new VaultAuthException("Mã Cứu Hộ không đúng!");
                        string fh = string.IsNullOrEmpty(newHint) ? oldHint : newHint;
                        CryptoVault.LockFolder(_folderPath, _vaultFilePath, newPassBytes, recMat, fh, ReportBusyProgress, true);
                        SafeUi(delegate
                        {
                            ClearSessionState();
                            CloseAppImmediately();
                        });
                    }
                    else
                    {
                        CryptoVault.UnlockVaultWithRecoveryKey(_vaultFilePath, _folderPath, code, out recMat, out oldHint, ReportBusyProgress);
                        string fh = string.IsNullOrEmpty(newHint) ? oldHint : newHint;
                        CryptoVault.LockFolder(_folderPath, _vaultFilePath, newPassBytes, recMat, fh, ReportBusyProgress, false);
                        handedToUi = true;
                        SafeUi(delegate
                        {
                            try
                            {
                                SetSessionState(newPassBytes, recMat, fh);
                                SetBusy(false);
                                RenderMode(VaultUiMode.ActiveUnlocked, "Đã khôi phục & đặt mật khẩu mới!", UiPalette.AccentEmerald);
                                OpenExplorer();
                            }
                            finally
                            {
                                Array.Clear(newPassBytes, 0, newPassBytes.Length);
                                if (recMat != null) recMat.Clear();
                            }
                        });
                    }
                }
                catch (VaultEmptyDirLockedException)
                {
                    SafeUi(delegate
                    {
                        ClearSessionState();
                        SetBusy(false);
                        LoadMetaSafe();
                        RenderMode(VaultUiMode.Locked, "Đã đặt lại mật khẩu & khóa an toàn! (Đóng cửa sổ Explorer đang mở KhoMatKhau là xong)", UiPalette.AccentEmerald);
                    });
                }
                catch (VaultLockedFilesException lockedEx)
                {
                    SafeUi(delegate
                    {
                        SetBusy(false);
                        ShowStatus("Hãy đóng tệp đang mở trong Word/Excel trước khi khóa!", UiPalette.AccentAmber);
                        ShowLockedFilesWarning(lockedEx.LockedFiles);
                    });
                }
                catch (Exception ex)
                {
                    Thread.Sleep(250);
                    SafeUi(delegate
                    {
                        SetBusy(false);
                        ShowStatus(ex.Message, UiPalette.AccentRed);
                    });
                }
                finally
                {
                    if (!handedToUi)
                    {
                        Array.Clear(newPassBytes, 0, newPassBytes.Length);
                        if (recMat != null) recMat.Clear();
                    }
                }
            });
        }

        private void OpenChangePasswordDialog()
        {
            if (_isBusy) return;
            List<string> openFiles = CryptoVault.GetLockedFilesInFolder(_folderPath);
            if (openFiles.Count > 0)
            {
                ShowLockedFilesWarning(openFiles);
                return;
            }
            var dlg = new ChangePasswordWindow(this, _sessionHint, _screenShield);
            if (dlg.ShowDialog() != true) return;

            byte[] curInput = CryptoVault.PasswordToUtf8(dlg.CurrentPassword);
            byte[] actual = GetSessionPasswordCopy();
            try
            {
                if (actual == null || !CryptoVault.FixedTimeEquals(curInput, actual))
                {
                    TacticalModal.Alert(this, "Sai mật khẩu", "Mật khẩu hiện tại không đúng!", _screenShield);
                    return;
                }
            }
            finally
            {
                Array.Clear(curInput, 0, curInput.Length);
                if (actual != null) Array.Clear(actual, 0, actual.Length);
            }

            byte[] newPassBytes = CryptoVault.PasswordToUtf8(dlg.NewPassword);
            string newHint = dlg.UpdatedHint;
            RecoveryMaterial recCopy = GetSessionRecoveryCopy();

            SetBusy(true, "Đang lưu mật khẩu mới...");
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    CryptoVault.LockFolder(_folderPath, _vaultFilePath, newPassBytes, recCopy, newHint, ReportBusyProgress, false);
                    SafeUi(delegate
                    {
                        try
                        {
                            SetSessionState(newPassBytes, recCopy, newHint);
                            SetBusy(false);
                            ShowStatus("Đã đổi mật khẩu mới thành công!", UiPalette.AccentEmerald);
                        }
                        finally
                        {
                            Array.Clear(newPassBytes, 0, newPassBytes.Length);
                            recCopy.Clear();
                        }
                    });
                }
                catch (VaultLockedFilesException lockedEx)
                {
                    Array.Clear(newPassBytes, 0, newPassBytes.Length);
                    recCopy.Clear();
                    SafeUi(delegate
                    {
                        SetBusy(false);
                        ShowLockedFilesWarning(lockedEx.LockedFiles);
                    });
                }
                catch (Exception ex)
                {
                    Array.Clear(newPassBytes, 0, newPassBytes.Length);
                    recCopy.Clear();
                    SafeUi(delegate
                    {
                        SetBusy(false);
                        ShowStatus(ex.Message, UiPalette.AccentRed);
                    });
                }
            });
        }

        private void DoRotateRecoveryKey()
        {
            if (_isBusy) return;
            List<string> openFiles = CryptoVault.GetLockedFilesInFolder(_folderPath);
            if (openFiles.Count > 0)
            {
                ShowLockedFilesWarning(openFiles);
                return;
            }
            if (!TacticalModal.Confirm(this, "Cấp lại Mã Cứu Hộ", "Sinh Mã Cứu Hộ 160-bit mới và vô hiệu hóa mã cũ?", _screenShield))
                return;

            string newCode;
            RecoveryMaterial newMat;
            CryptoVault.GenerateNewRecoveryKey(out newCode, out newMat);

            var card = new RecoveryCardWindow(this, _baseDir, newCode, false, _screenShield);
            if (card.ShowDialog() != true)
            {
                newMat.Clear();
                return;
            }

            byte[] passBytes = GetSessionPasswordCopy();
            if (passBytes == null || passBytes.Length == 0)
            {
                newMat.Clear();
                RenderMode(VaultUiMode.LeftOpenRecovery);
                return;
            }
            string hint = _sessionHint;
            SetBusy(true, "Đang kích hoạt Mã Cứu Hộ mới...");

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    CryptoVault.LockFolder(_folderPath, _vaultFilePath, passBytes, newMat, hint, ReportBusyProgress, false);
                    SafeUi(delegate
                    {
                        try
                        {
                            SetSessionState(passBytes, newMat, hint);
                            SetBusy(false);
                            ShowStatus("Đã kích hoạt Mã Cứu Hộ mới!", UiPalette.AccentEmerald);
                        }
                        finally
                        {
                            Array.Clear(passBytes, 0, passBytes.Length);
                            newMat.Clear();
                        }
                    });
                }
                catch (VaultLockedFilesException lockedEx)
                {
                    Array.Clear(passBytes, 0, passBytes.Length);
                    newMat.Clear();
                    SafeUi(delegate
                    {
                        SetBusy(false);
                        ShowLockedFilesWarning(lockedEx.LockedFiles);
                    });
                }
                catch (Exception ex)
                {
                    Array.Clear(passBytes, 0, passBytes.Length);
                    newMat.Clear();
                    SafeUi(delegate
                    {
                        SetBusy(false);
                        ShowStatus(ex.Message, UiPalette.AccentRed);
                    });
                }
            });
        }

        private void ShowLockedFilesWarning(List<string> lockedFiles)
        {
            var sb = new StringBuilder("Hãy lưu (Ctrl+S) và đóng các tệp đang mở sau trước khi tiếp tục:\n\n");
            for (int i = 0; i < Math.Min(lockedFiles.Count, 6); i++)
                sb.AppendLine("• " + lockedFiles[i]);
            TacticalModal.Alert(this, "Đang có tệp mở", sb.ToString(), _screenShield);
        }

        internal void CloseAppImmediately()
        {
            _isBusy = false;
            _closingIntentionally = true;
            Close();
        }

        private void LoadMetaSafe()
        {
            try
            {
                if (File.Exists(_vaultFilePath))
                    _cachedMeta = CryptoVault.ReadMetadata(_vaultFilePath);
            }
            catch
            {
                _cachedMeta = new VaultMetadata();
            }
        }

        private string BuildVaultSubtitle()
        {
            if (_cachedMeta.FileSizeBytes > 0)
                return string.Format("{0} · {1} · {2:dd/MM HH:mm}", VaultFileName, FormatSize(_cachedMeta.FileSizeBytes), _cachedMeta.LastModifiedLocal);
            return VaultFileName;
        }

        private string GetFolderStatsText()
        {
            if (!Directory.Exists(_folderPath)) return "Thư mục không tồn tại";
            int f, d;
            CryptoVault.CountFolderItems(_folderPath, out f, out d);
            if (f == 0 && d == 0) return "KhoMatKhau đang trống (0 tệp)";
            return d > 0
                ? string.Format("KhoMatKhau: {0} tệp · {1} thư mục con", f, d)
                : string.Format("KhoMatKhau: {0} tệp tài liệu", f);
        }

        internal static string FormatSize(long b)
        {
            if (b < 1024L) return b + " B";
            if (b < 1024L * 1024L) return (b / 1024.0).ToString("0.#") + " KB";
            if (b < 1024L * 1024L * 1024L) return (b / (1024.0 * 1024.0)).ToString("0.##") + " MB";
            return (b / (1024.0 * 1024.0 * 1024.0)).ToString("0.##") + " GB";
        }

        private void OpenExplorer()
        {
            try
            {
                if (!Directory.Exists(_folderPath)) Directory.CreateDirectory(_folderPath);
                Process.Start("explorer.exe", "\"" + _folderPath + "\"");
            }
            catch { }
        }

        private void SetSessionState(byte[] passUtf8, RecoveryMaterial rec, string hint)
        {
            ClearSessionState();
            _encryptedSessionPass = ProtectedData.Protect(passUtf8, _sessionEntropy, DataProtectionScope.CurrentUser);
            byte[] rawRec = (rec ?? new RecoveryMaterial()).Serialize();
            try
            {
                _encryptedSessionRecovery = ProtectedData.Protect(rawRec, _sessionEntropy, DataProtectionScope.CurrentUser);
            }
            finally
            {
                Array.Clear(rawRec, 0, rawRec.Length);
            }
            _sessionHint = hint ?? "";
        }

        private byte[] GetSessionPasswordCopy()
        {
            if (_encryptedSessionPass == null) return null;
            return ProtectedData.Unprotect(_encryptedSessionPass, _sessionEntropy, DataProtectionScope.CurrentUser);
        }

        private RecoveryMaterial GetSessionRecoveryCopy()
        {
            if (_encryptedSessionRecovery == null) return new RecoveryMaterial();
            byte[] raw = ProtectedData.Unprotect(_encryptedSessionRecovery, _sessionEntropy, DataProtectionScope.CurrentUser);
            try { return RecoveryMaterial.Deserialize(raw); }
            finally { Array.Clear(raw, 0, raw.Length); }
        }

        private void ClearSessionState()
        {
            if (_encryptedSessionPass != null)
            {
                Array.Clear(_encryptedSessionPass, 0, _encryptedSessionPass.Length);
                _encryptedSessionPass = null;
            }
            if (_encryptedSessionRecovery != null)
            {
                Array.Clear(_encryptedSessionRecovery, 0, _encryptedSessionRecovery.Length);
                _encryptedSessionRecovery = null;
            }
            _sessionHint = "";
        }

        private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionLock && _mode == VaultUiMode.ActiveUnlocked && _autoLock && !_isBusy)
                TriggerSessionLockAndClose(true);
        }

        private void OnTimerTick(object sender, EventArgs e)
        {
            if (_isBusy) return;
            if (_lblLiveFolderStats != null)
                _lblLiveFolderStats.Text = GetFolderStatsText();

            if (_mode == VaultUiMode.ActiveUnlocked && _autoLock && NativeWin32.GetIdleMilliseconds() >= AutoLockIdleMs)
                TriggerSessionLockAndClose(true);
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (_closingIntentionally)
            {
                Cleanup();
                base.OnClosing(e);
                return;
            }

            if (_isBusy && (DateTime.UtcNow - _busyLastHeartbeatUtc).TotalSeconds < 20)
            {
                e.Cancel = true;
                return;
            }

            if (_mode == VaultUiMode.ActiveUnlocked && Directory.Exists(_folderPath))
            {
                e.Cancel = true;
                TriggerSessionLockAndClose(false);
                return;
            }

            Cleanup();
            base.OnClosing(e);
        }

        private void Cleanup()
        {
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            if (_timer != null)
            {
                _timer.Stop();
                _timer = null;
            }
            ClearSessionState();
            Array.Clear(_sessionEntropy, 0, _sessionEntropy.Length);
        }
    }
}
