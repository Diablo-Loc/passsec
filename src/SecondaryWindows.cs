using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace PassSec
{
    internal sealed class RamViewerWindow : Window
    {
        private readonly RamVaultSession _session;
        private readonly bool _protectCapture;
        private readonly List<RamEntryHeader> _filtered = new List<RamEntryHeader>();

        private TextBox _txtSearch;
        private ListBox _lstFiles;
        private TextBlock _lblDocTitle;
        private FlowDocumentScrollViewer _viewer;
        private TextBlock _lblClipInfo;
        private Button _btnPaperMode;
        private Button _btnTabWidth;
        private Button _btnWrapMode;
        private Button _btnZoomReset;

        private bool _darkPaper;
        private int _txtTabSize = 8;
        private bool _txtWrap;
        private double _zoom = 100.0;

        private DispatcherTimer _clipTimer;
        private DispatcherTimer _searchDebounce;
        private int _clipSeconds;
        private string _lastCopied;
        private string _lastRenderKey;

        private static readonly HashSet<string> KnownBinaryExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".pdf", ".doc", ".xls", ".xlsx", ".ppt", ".pptx", ".zip", ".rar", ".7z", ".gz", ".tar",
            ".exe", ".dll", ".msi", ".iso", ".mp3", ".mp4", ".avi", ".mkv", ".mov", ".wav", ".flac",
            ".db", ".sqlite", ".sqlite3", ".kdbx", ".pfx", ".p12", ".bin", ".dat", ".ico"
        };

        public bool RequestExtractToDisk { get; private set; }

        public RamViewerWindow(RamVaultSession session, bool protectCapture)
        {
            _session = session;
            _protectCapture = protectCapture;

            Title = "PassSec — Xem Nhanh Trên RAM";
            Width = 1040;
            Height = 690;
            MinWidth = 760;
            MinHeight = 480;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = UiPalette.BgWindow;
            Foreground = UiPalette.TextPrimary;
            FontFamily = new FontFamily("Segoe UI");
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;

            BuildUi();

            _clipTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _clipTimer.Tick += OnClipTick;

            _searchDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            _searchDebounce.Tick += delegate
            {
                _searchDebounce.Stop();
                ApplyFilter(false);
            };

            SourceInitialized += delegate
            {
                NativeWin32.ApplyDarkTitleBar(this, _protectCapture);
            };

            Loaded += delegate
            {
                ApplyFilter(false);
                _txtSearch.Focus();
            };

            PreviewKeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.Key == Key.F && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
                {
                    e.Handled = true;
                    _txtSearch.Focus();
                    _txtSearch.SelectAll();
                }
                else if ((e.Key == Key.OemPlus || e.Key == Key.Add) && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
                {
                    e.Handled = true;
                    SetZoom(_zoom + 10);
                }
                else if ((e.Key == Key.OemMinus || e.Key == Key.Subtract) && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
                {
                    e.Handled = true;
                    SetZoom(_zoom - 10);
                }
                else if ((e.Key == Key.D0 || e.Key == Key.NumPad0) && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
                {
                    e.Handled = true;
                    SetZoom(100);
                }
                else if (e.Key == Key.Escape && !_txtSearch.IsKeyboardFocused)
                {
                    Close();
                }
            };
        }

        private void BuildUi()
        {
            var root = new DockPanel();

            // Top Toolbar
            var topBar = new Border
            {
                Background = UiPalette.BgHeader,
                BorderBrush = UiPalette.BorderCard,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(14, 10, 14, 10)
            };
            DockPanel.SetDock(topBar, Dock.Top);

            var topGrid = new Grid();
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Search Box
            var searchBorder = new Border
            {
                Height = 34,
                Background = UiPalette.BgInput,
                BorderBrush = UiPalette.BorderInput,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6)
            };
            var searchDock = new DockPanel { Margin = new Thickness(9, 0, 6, 0) };
            var searchIcon = VectorIcons.Make(VectorIcons.Search, 14, UiPalette.AccentCyan);
            ((FrameworkElement)searchIcon).VerticalAlignment = VerticalAlignment.Center;
            ((FrameworkElement)searchIcon).Margin = new Thickness(0, 0, 7, 0);
            DockPanel.SetDock(searchIcon, Dock.Left);
            searchDock.Children.Add(searchIcon);

            var searchGrid = new Grid();
            var searchPh = new TextBlock
            {
                Text = "Tìm tệp (Enter để tìm nội dung)...",
                Foreground = UiPalette.TextMuted,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            _txtSearch = new TextBox
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = UiPalette.TextPrimary,
                CaretBrush = UiPalette.AccentCyan,
                FontSize = 12.5,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            _txtSearch.TextChanged += delegate
            {
                searchPh.Visibility = string.IsNullOrEmpty(_txtSearch.Text) ? Visibility.Visible : Visibility.Collapsed;
                _searchDebounce.Stop();
                _searchDebounce.Start();
            };
            _txtSearch.KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.Key == Key.Return)
                {
                    e.Handled = true;
                    _searchDebounce.Stop();
                    ApplyFilter(true);
                }
                else if (e.Key == Key.Escape)
                {
                    if (!string.IsNullOrEmpty(_txtSearch.Text))
                        _txtSearch.Text = "";
                    else
                        Close();
                }
            };
            searchGrid.Children.Add(searchPh);
            searchGrid.Children.Add(_txtSearch);
            searchDock.Children.Add(searchGrid);
            searchBorder.Child = searchDock;
            Grid.SetColumn(searchBorder, 0);
            topGrid.Children.Add(searchBorder);

            // Document Title
            _lblDocTitle = new TextBlock
            {
                Text = "Chọn tệp bên trái",
                Foreground = UiPalette.TextPrimary,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(_lblDocTitle, 2);
            topGrid.Children.Add(_lblDocTitle);

            // Formatting & Zoom Controls
            var ctrlRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            _btnPaperMode = UiFactory.MakeButton("Trang trắng", null, UiPalette.BgSecondary, UiPalette.BgSecondaryHover, UiPalette.TextPrimary, UiPalette.BorderCard, 30, 11.5, false);
            _btnPaperMode.Margin = new Thickness(0, 0, 6, 0);
            _btnPaperMode.Click += delegate
            {
                _darkPaper = !_darkPaper;
                SetBtnLabel(_btnPaperMode, _darkPaper ? "Nền tối" : "Trang trắng");
                RenderCurrentSelection();
            };
            ctrlRow.Children.Add(_btnPaperMode);

            _btnTabWidth = UiFactory.MakeButton("Tab: 8", null, UiPalette.BgSecondary, UiPalette.BgSecondaryHover, UiPalette.TextPrimary, UiPalette.BorderCard, 30, 11.5, false);
            _btnTabWidth.Margin = new Thickness(0, 0, 6, 0);
            _btnTabWidth.Click += delegate
            {
                _txtTabSize = _txtTabSize == 8 ? 4 : 8;
                SetBtnLabel(_btnTabWidth, "Tab: " + _txtTabSize);
                RenderCurrentSelection();
            };
            ctrlRow.Children.Add(_btnTabWidth);

            _btnWrapMode = UiFactory.MakeButton("Giữ cột", null, UiPalette.BgSecondary, UiPalette.BgSecondaryHover, UiPalette.TextPrimary, UiPalette.BorderCard, 30, 11.5, false);
            _btnWrapMode.Margin = new Thickness(0, 0, 10, 0);
            _btnWrapMode.Click += delegate
            {
                _txtWrap = !_txtWrap;
                SetBtnLabel(_btnWrapMode, _txtWrap ? "Tự xuống dòng" : "Giữ cột");
                RenderCurrentSelection();
            };
            ctrlRow.Children.Add(_btnWrapMode);

            var btnZOut = UiFactory.MakeButton("-", null, UiPalette.BgSecondary, UiPalette.BgSecondaryHover, UiPalette.TextPrimary, UiPalette.BorderCard, 30, 13, true);
            btnZOut.Width = 30;
            btnZOut.Click += delegate { SetZoom(_zoom - 10); };
            ctrlRow.Children.Add(btnZOut);

            _btnZoomReset = UiFactory.MakeButton("100%", null, UiPalette.BgInput, UiPalette.BgSecondary, UiPalette.AccentCyan, UiPalette.BorderCard, 30, 11.5, true);
            _btnZoomReset.Margin = new Thickness(4, 0, 4, 0);
            _btnZoomReset.Click += delegate { SetZoom(100); };
            ctrlRow.Children.Add(_btnZoomReset);

            var btnZIn = UiFactory.MakeButton("+", null, UiPalette.BgSecondary, UiPalette.BgSecondaryHover, UiPalette.TextPrimary, UiPalette.BorderCard, 30, 13, true);
            btnZIn.Width = 30;
            btnZIn.Click += delegate { SetZoom(_zoom + 10); };
            ctrlRow.Children.Add(btnZIn);

            Grid.SetColumn(ctrlRow, 3);
            topGrid.Children.Add(ctrlRow);
            topBar.Child = topGrid;
            root.Children.Add(topBar);

            // Bottom Action Bar
            var bottomBar = new Border
            {
                Background = UiPalette.BgHeader,
                BorderBrush = UiPalette.BorderCard,
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(14, 9, 14, 9)
            };
            DockPanel.SetDock(bottomBar, Dock.Bottom);

            var btmDock = new DockPanel();
            var rightBtns = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(rightBtns, Dock.Right);

            var btnExtract = UiFactory.MakeButton("Bung thư mục ra sửa", VectorIcons.Folder, UiPalette.BgSecondary, UiPalette.BgSecondaryHover, UiPalette.TextPrimary, UiPalette.BorderCard, 36, 12.5, true);
            btnExtract.Margin = new Thickness(0, 0, 8, 0);
            btnExtract.Click += delegate
            {
                RequestExtractToDisk = true;
                DialogResult = true;
            };
            rightBtns.Children.Add(btnExtract);

            var btnClose = UiFactory.MakeButton("Đóng", VectorIcons.Lock, UiPalette.PrimaryEmerald, UiPalette.PrimaryEmeraldHover, Brushes.White, UiPalette.PrimaryEmeraldHover, 36, 13, true);
            btnClose.Width = 96;
            btnClose.Click += delegate { Close(); };
            rightBtns.Children.Add(btnClose);
            btmDock.Children.Add(rightBtns);

            var leftCopy = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var btnCopy = UiFactory.MakeButton("Sao chép vùng chọn", VectorIcons.Copy, UiPalette.PrimaryBlue, UiPalette.PrimaryBlueHover, Brushes.White, UiPalette.PrimaryBlueHover, 36, 12.5, true);
            btnCopy.Click += delegate { CopySelectedText(); };
            leftCopy.Children.Add(btnCopy);

            _lblClipInfo = new TextBlock
            {
                Text = "Tự xóa Clipboard sau 15s (Chặn Win+V)",
                Foreground = UiPalette.TextSecondary,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 0, 0)
            };
            leftCopy.Children.Add(_lblClipInfo);
            btmDock.Children.Add(leftCopy);

            bottomBar.Child = btmDock;
            root.Children.Add(bottomBar);

            // Split Workspace: Left File Rail + Right DirectX FlowDocument Viewer
            var bodyGrid = new Grid();
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(264) });
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var leftRail = new Border
            {
                Background = UiPalette.BgCard,
                BorderBrush = UiPalette.BorderCard,
                BorderThickness = new Thickness(0, 0, 1, 0),
                Padding = new Thickness(6)
            };

            _lstFiles = new ListBox
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = UiPalette.TextPrimary,
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            ScrollViewer.SetHorizontalScrollBarVisibility(_lstFiles, ScrollBarVisibility.Disabled);
            _lstFiles.SelectionChanged += delegate { RenderCurrentSelection(); };
            leftRail.Child = _lstFiles;
            Grid.SetColumn(leftRail, 0);
            bodyGrid.Children.Add(leftRail);

            // DirectX GPU FlowDocumentScrollViewer
            var viewerHost = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(18, 24, 38)),
                Padding = new Thickness(14)
            };

            _viewer = new FlowDocumentScrollViewer
            {
                IsToolBarVisible = false,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = Brushes.Transparent
            };

            // Route Ctrl+C inside FlowDocumentScrollViewer through Protected Win+V-Blocked Clipboard!
            CommandManager.AddPreviewExecutedHandler(_viewer, delegate (object s, ExecutedRoutedEventArgs e)
            {
                if (e.Command == ApplicationCommands.Copy)
                {
                    e.Handled = true;
                    CopySelectedText();
                }
            });

            viewerHost.Child = _viewer;
            Grid.SetColumn(viewerHost, 1);
            bodyGrid.Children.Add(viewerHost);

            root.Children.Add(bodyGrid);
            Content = root;
        }

        private static void SetBtnLabel(Button btn, string label)
        {
            var sp = btn.Content as StackPanel;
            if (sp != null && sp.Children.Count > 0)
            {
                var tb = sp.Children[sp.Children.Count - 1] as TextBlock;
                if (tb != null) tb.Text = label;
            }
        }

        private void SetZoom(double z)
        {
            _zoom = Math.Max(70.0, Math.Min(180.0, z));
            _viewer.Zoom = _zoom;
            SetBtnLabel(_btnZoomReset, ((int)_zoom) + "%");
        }

        private void ApplyFilter(bool searchInsideContent)
        {
            string q = (_txtSearch.Text ?? "").Trim();
            _filtered.Clear();

            for (int i = 0; i < _session.Entries.Count; i++)
            {
                RamEntryHeader item = _session.Entries[i];
                if (string.IsNullOrEmpty(q))
                {
                    _filtered.Add(item);
                    continue;
                }

                if (item.RelativePath.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    _filtered.Add(item);
                    continue;
                }

                if (searchInsideContent || item.CachedSearchText != null)
                {
                    if (item.CachedSearchText == null &&
                        item.SizeBytes <= CryptoVault.MaxRamPreviewFileBytes &&
                        !KnownBinaryExts.Contains(item.Extension))
                    {
                        byte[] raw = _session.ReadEntryBytes(item.ZipFullName, CryptoVault.MaxRamPreviewFileBytes);
                        try
                        {
                            item.CachedSearchText = CryptoVault.ExtractPlainTextForSearch(item.Extension, raw);
                        }
                        finally
                        {
                            Array.Clear(raw, 0, raw.Length);
                        }
                    }

                    if (!string.IsNullOrEmpty(item.CachedSearchText) &&
                        item.CachedSearchText.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        _filtered.Add(item);
                    }
                }
            }

            _lstFiles.Items.Clear();
            for (int i = 0; i < _filtered.Count; i++)
            {
                RamEntryHeader h = _filtered[i];
                _lstFiles.Items.Add(CreateFileRowItem(h));
            }

            if (_filtered.Count > 0)
            {
                _lstFiles.SelectedIndex = 0;
            }
            else
            {
                _lastRenderKey = null;
                _lblDocTitle.Text = "";
                _viewer.Document = DocxFlowRenderer.RenderPlainText(
                    _session.Entries.Count == 0 ? "Kho dữ liệu đang trống." : "Không tìm thấy tệp khớp từ khóa (Nhấn Enter để tìm sâu trong nội dung).",
                    _darkPaper, 8, true, null);
            }
        }

        private ListBoxItem CreateFileRowItem(RamEntryHeader h)
        {
            string extUpper = (h.Extension ?? "").TrimStart('.').ToUpperInvariant();
            if (string.IsNullOrEmpty(extUpper)) extUpper = "FILE";

            Brush badgeFg = h.Extension == ".docx"
                ? UiPalette.AccentCyan
                : (h.Extension == ".txt" ? UiPalette.AccentEmerald : UiPalette.TextSecondary);

            var grid = new Grid { Margin = new Thickness(4, 5, 4, 5) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var meta = new StackPanel();
            meta.Children.Add(new TextBlock
            {
                Text = h.FileName,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = UiPalette.TextPrimary,
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            string folderDir = Path.GetDirectoryName(h.RelativePath);
            meta.Children.Add(new TextBlock
            {
                Text = (string.IsNullOrEmpty(folderDir) ? "Gốc" : folderDir) + " · " + MainWindow.FormatSize(h.SizeBytes),
                FontSize = 11,
                Foreground = UiPalette.TextSecondary,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            Grid.SetColumn(meta, 0);
            grid.Children.Add(meta);

            var badge = new Border
            {
                CornerRadius = new CornerRadius(4),
                Background = UiPalette.BgInput,
                BorderBrush = UiPalette.BorderCard,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(5, 1, 5, 1),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0),
                Child = new TextBlock { Text = extUpper, FontSize = 10, FontWeight = FontWeights.Bold, Foreground = badgeFg }
            };
            Grid.SetColumn(badge, 1);
            grid.Children.Add(badge);

            var lbi = new ListBoxItem
            {
                Content = grid,
                Cursor = Cursors.Hand,
                Padding = new Thickness(4, 2, 4, 2),
                Margin = new Thickness(0, 1, 0, 1)
            };

            // High-contrast Vivid Blue selection highlight!
            var tpl = new ControlTemplate(typeof(ListBoxItem));
            var bd = new FrameworkElementFactory(typeof(Border));
            bd.Name = "ItemBd";
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            bd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            bd.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            bd.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
            bd.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
            tpl.VisualTree = bd;

            var hoverTrig = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hoverTrig.Setters.Add(new Setter(Border.BackgroundProperty, UiPalette.BgSecondary, "ItemBd"));
            tpl.Triggers.Add(hoverTrig);

            var selTrig = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
            selTrig.Setters.Add(new Setter(Border.BackgroundProperty, UiPalette.PrimaryBlue, "ItemBd"));
            selTrig.Setters.Add(new Setter(Border.BorderBrushProperty, UiPalette.AccentCyan, "ItemBd"));
            tpl.Triggers.Add(selTrig);

            lbi.Template = tpl;
            return lbi;
        }

        private void RenderCurrentSelection()
        {
            int idx = _lstFiles.SelectedIndex;
            if (idx < 0 || idx >= _filtered.Count) return;

            RamEntryHeader item = _filtered[idx];
            string query = (_txtSearch.Text ?? "").Trim();
            string renderKey = item.ZipFullName + "|" + _darkPaper + "|" + _txtTabSize + "|" + _txtWrap + "|" + query;
            if (string.Equals(renderKey, _lastRenderKey, StringComparison.Ordinal))
                return;
            _lastRenderKey = renderKey;

            _lblDocTitle.Text = item.RelativePath;

            bool isDocx = item.Extension == ".docx";
            bool isImage = item.Extension == ".png" || item.Extension == ".jpg" || item.Extension == ".jpeg" ||
                           item.Extension == ".gif" || item.Extension == ".webp" || item.Extension == ".bmp";
            bool isKnownBinary = KnownBinaryExts.Contains(item.Extension);

            _btnTabWidth.Visibility = (!isDocx && !isImage && !isKnownBinary) ? Visibility.Visible : Visibility.Collapsed;
            _btnWrapMode.Visibility = (!isDocx && !isImage && !isKnownBinary) ? Visibility.Visible : Visibility.Collapsed;

            if (item.SizeBytes > CryptoVault.MaxRamPreviewFileBytes)
            {
                _viewer.Document = DocxFlowRenderer.RenderPlainText(
                    string.Format("[Tệp có dung lượng lớn ({0}). Hãy bấm 'Bung thư mục ra sửa' để mở trực tiếp.]", MainWindow.FormatSize(item.SizeBytes)),
                    _darkPaper, _txtTabSize, true, null);
                _viewer.Zoom = _zoom;
                return;
            }

            if (isKnownBinary)
            {
                _viewer.Document = DocxFlowRenderer.RenderPlainText(
                    string.Format("[Định dạng tệp nhị phân ({0} · {1}). Hãy bấm 'Bung thư mục ra sửa' để mở bằng ứng dụng chuyên dụng.]",
                        string.IsNullOrEmpty(item.Extension) ? "file" : item.Extension,
                        MainWindow.FormatSize(item.SizeBytes)),
                    _darkPaper, _txtTabSize, true, null);
                _viewer.Zoom = _zoom;
                return;
            }

            byte[] raw = _session.ReadEntryBytes(item.ZipFullName, CryptoVault.MaxRamPreviewFileBytes);
            try
            {
                if (isDocx)
                {
                    _viewer.Document = DocxFlowRenderer.RenderDocxBytes(raw, _darkPaper, query);
                }
                else if (isImage)
                {
                    _viewer.Document = DocxFlowRenderer.RenderImageBytes(raw, _darkPaper);
                }
                else if (CryptoVault.IsLikelyBinary(raw))
                {
                    _btnTabWidth.Visibility = Visibility.Collapsed;
                    _btnWrapMode.Visibility = Visibility.Collapsed;
                    _viewer.Document = DocxFlowRenderer.RenderPlainText(
                        string.Format("[Tệp dữ liệu nhị phân ({0}). Hãy bấm 'Bung thư mục ra sửa' để mở bằng ứng dụng ngoài.]", MainWindow.FormatSize(item.SizeBytes)),
                        _darkPaper, _txtTabSize, true, null);
                }
                else
                {
                    string decoded = CryptoVault.DecodeTextSmart(raw);
                    _viewer.Document = DocxFlowRenderer.RenderPlainText(decoded, _darkPaper, _txtTabSize, _txtWrap, query);
                }
                _viewer.Zoom = _zoom;
            }
            finally
            {
                Array.Clear(raw, 0, raw.Length);
            }
        }

        private void CopySelectedText()
        {
            TextSelection sel = _viewer.Selection;
            string txt = ExtractSelectionTextWithTabs(sel);
            if (string.IsNullOrEmpty(txt))
            {
                TacticalModal.Alert(this, "Chưa bôi đen", "Hãy bôi đen đoạn mật khẩu cần chép trước nhé!", _protectCapture);
                return;
            }

            NativeWin32.CopySecretProtected(txt);
            _lastCopied = txt;
            _clipSeconds = 15;
            _lblClipInfo.Foreground = UiPalette.AccentEmerald;
            _lblClipInfo.Text = "Đã chép! Tự xóa sau 15s";
            _clipTimer.Start();
        }

        internal static string ExtractSelectionTextWithTabs(TextSelection sel)
        {
            if (sel == null || sel.IsEmpty) return "";

            var sb = new StringBuilder();
            TextPointer cur = sel.Start;
            TextPointer end = sel.End;
            bool needBlockBreak = false;

            while (cur != null && cur.CompareTo(end) < 0)
            {
                TextPointerContext ctx = cur.GetPointerContext(LogicalDirection.Forward);
                if (ctx == TextPointerContext.Text)
                {
                    if (needBlockBreak)
                    {
                        sb.Append("\r\n");
                        needBlockBreak = false;
                    }
                    string runText = cur.GetTextInRun(LogicalDirection.Forward);
                    TextPointer next = cur.GetNextContextPosition(LogicalDirection.Forward);
                    if (next != null && next.CompareTo(end) > 0)
                    {
                        int maxChars = cur.GetOffsetToPosition(end);
                        if (maxChars > 0 && maxChars < runText.Length)
                            runText = runText.Substring(0, maxChars);
                        sb.Append(runText);
                        break;
                    }
                    sb.Append(runText);
                    cur = next;
                    continue;
                }
                else if (ctx == TextPointerContext.ElementStart)
                {
                    DependencyObject obj = cur.GetAdjacentElement(LogicalDirection.Forward);
                    var iuc = obj as InlineUIContainer;
                    if (iuc != null)
                    {
                        var fe = iuc.Child as FrameworkElement;
                        if (fe != null && string.Equals(fe.Tag as string, "DOCX_TAB", StringComparison.Ordinal))
                        {
                            if (needBlockBreak)
                            {
                                sb.Append("\r\n");
                                needBlockBreak = false;
                            }
                            sb.Append('\t');
                        }
                    }
                    else if (obj is LineBreak)
                    {
                        sb.Append("\r\n");
                        needBlockBreak = false;
                    }
                    else if (obj is TableCell)
                    {
                        var cell = (TableCell)obj;
                        var parentRow = cell.Parent as TableRow;
                        if (parentRow != null && parentRow.Cells.Count > 0 && !ReferenceEquals(parentRow.Cells[0], cell) && sb.Length > 0 && !needBlockBreak)
                        {
                            sb.Append('\t');
                        }
                    }
                }
                else if (ctx == TextPointerContext.ElementEnd)
                {
                    DependencyObject obj = cur.GetAdjacentElement(LogicalDirection.Forward);
                    if (obj is Paragraph || obj is TableRow)
                    {
                        if (sb.Length > 0)
                            needBlockBreak = true;
                    }
                }

                cur = cur.GetNextContextPosition(LogicalDirection.Forward);
            }

            return sb.ToString();
        }

        private void OnClipTick(object sender, EventArgs e)
        {
            _clipSeconds--;
            if (_clipSeconds <= 0)
            {
                _clipTimer.Stop();
                NativeWin32.ClearClipboardIfMatches(_lastCopied);
                _lastCopied = null;
                _lblClipInfo.Foreground = UiPalette.TextSecondary;
                _lblClipInfo.Text = "Đã xóa sạch khỏi Clipboard";
            }
            else
            {
                _lblClipInfo.Text = "Đã chép! Tự xóa sau " + _clipSeconds + "s";
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            if (_searchDebounce != null) _searchDebounce.Stop();
            if (_clipTimer != null) _clipTimer.Stop();
            if (!string.IsNullOrEmpty(_lastCopied) && _clipSeconds > 0)
            {
                string pendingSecret = _lastCopied;
                int remainSec = _clipSeconds;
                var finishTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(remainSec) };
                finishTimer.Tick += delegate
                {
                    finishTimer.Stop();
                    NativeWin32.ClearClipboardIfMatches(pendingSecret);
                };
                finishTimer.Start();
            }
            _lastCopied = null;
            _viewer.Document = null;
            for (int i = 0; i < _session.Entries.Count; i++)
                _session.Entries[i].CachedSearchText = null;
            base.OnClosed(e);
        }
    }

    internal sealed class RecoveryCardWindow : Window
    {
        private readonly string _vaultBaseDir;
        private readonly string _code;
        private bool _copied;

        public RecoveryCardWindow(Window owner, string vaultBaseDir, string code, bool isFirstSetup, bool protectCapture)
        {
            Owner = owner;
            _vaultBaseDir = Path.GetFullPath(vaultBaseDir).TrimEnd('\\', '/');
            _code = code;

            Title = "Mã Cứu Hộ 160-bit";
            Width = 460;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = UiPalette.BgWindow;
            Foreground = UiPalette.TextPrimary;
            FontFamily = new FontFamily("Segoe UI");

            var stack = new StackPanel { Margin = new Thickness(22) };
            stack.Children.Add(new TextBlock
            {
                Text = "Mã Cứu Hộ Khẩn Cấp (160-bit)",
                FontSize = 15.5,
                FontWeight = FontWeights.Bold,
                Foreground = UiPalette.AccentEmerald
            });

            stack.Children.Add(new TextBlock
            {
                Text = "Chụp ảnh bằng điện thoại hoặc lưu ra USB riêng (không lưu trên ổ đĩa chứa kho):",
                FontSize = 12.5,
                Foreground = UiPalette.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 12)
            });

            var codeBox = new Border
            {
                Background = UiPalette.BgInput,
                BorderBrush = UiPalette.PrimaryEmerald,
                BorderThickness = new Thickness(1.4),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12, 14, 12, 14)
            };
            var txtCode = new TextBox
            {
                Text = _code,
                IsReadOnly = true,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = UiPalette.AccentEmerald,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            };
            codeBox.Child = txtCode;
            stack.Children.Add(codeBox);

            var lblInfo = new TextBlock
            {
                Text = "",
                FontSize = 11.5,
                Foreground = UiPalette.AccentCyan,
                Margin = new Thickness(0, 8, 0, 8),
                MinHeight = 16
            };

            var actGrid = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            actGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            actGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            actGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var btnCopy = UiFactory.MakeButton("Sao chép mã", VectorIcons.Copy, UiPalette.BgSecondary, UiPalette.BgSecondaryHover, UiPalette.TextPrimary, UiPalette.BorderCard, 36, 12.5, false);
            btnCopy.Click += delegate
            {
                NativeWin32.CopySecretProtected(_code);
                _copied = true;
                lblInfo.Text = "Đã sao chép (tự xóa khi đóng bảng này).";
            };

            var btnExport = UiFactory.MakeButton("Lưu ra USB (.txt)", VectorIcons.FileDoc, UiPalette.BgSecondary, UiPalette.BgSecondaryHover, UiPalette.TextPrimary, UiPalette.BorderCard, 36, 12.5, false);
            btnExport.Click += delegate
            {
                var sfd = new SaveFileDialog
                {
                    Title = "Lưu Phiếu Mã Cứu Hộ ra USB riêng",
                    Filter = "Text File (*.txt)|*.txt",
                    FileName = "Phieu_Ma_Cuu_Ho_PassSec.txt"
                };
                if (sfd.ShowDialog(this) != true) return;
                string chosen = Path.GetFullPath(Path.GetDirectoryName(sfd.FileName) ?? "").TrimEnd('\\', '/');
                if (string.Equals(chosen, _vaultBaseDir, StringComparison.OrdinalIgnoreCase) ||
                    chosen.StartsWith(_vaultBaseDir + "\\", StringComparison.OrdinalIgnoreCase))
                {
                    TacticalModal.Alert(this, "Không an toàn", "Không được lưu Phiếu Cứu Hộ chung thư mục hoặc bên trong KhoMatKhau!\nHãy chọn lưu sang USB khác.", protectCapture);
                    return;
                }
                File.WriteAllText(sfd.FileName, "PASSSEC RECOVERY KEY (160-BIT)\r\n" + _code + "\r\n", Encoding.UTF8);
                lblInfo.Text = "Đã lưu ra: " + sfd.FileName;
            };

            Grid.SetColumn(btnCopy, 0);
            Grid.SetColumn(btnExport, 2);
            actGrid.Children.Add(btnCopy);
            actGrid.Children.Add(btnExport);
            stack.Children.Add(actGrid);
            stack.Children.Add(lblInfo);

            var chkSaved = new CheckBox
            {
                Content = "Tôi đã lưu Mã Cứu Hộ ở nơi an toàn",
                Foreground = UiPalette.AccentAmber,
                FontWeight = FontWeights.SemiBold,
                FontSize = 12.5,
                Margin = new Thickness(0, 4, 0, 14)
            };
            stack.Children.Add(chkSaved);

            var btmGrid = new Grid();
            btmGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            btmGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            btmGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var btnCancel = UiFactory.MakeButton("Hủy", null, UiPalette.BgSecondary, UiPalette.BgSecondaryHover, UiPalette.TextPrimary, UiPalette.BorderCard, 40, 13, false);
            btnCancel.IsCancel = true;
            btnCancel.Click += delegate { DialogResult = false; };

            var btnOk = UiFactory.MakeButton(
                isFirstSetup ? "Đã Lưu — Khóa Kho" : "Đã Lưu — Kích Hoạt",
                VectorIcons.Lock,
                UiPalette.PrimaryEmerald,
                UiPalette.PrimaryEmeraldHover,
                Brushes.White,
                UiPalette.PrimaryEmeraldHover,
                40, 13.5, true);
            btnOk.IsEnabled = false;
            chkSaved.Checked += delegate { btnOk.IsEnabled = true; };
            chkSaved.Unchecked += delegate { btnOk.IsEnabled = false; };
            btnOk.Click += delegate { DialogResult = true; };

            Grid.SetColumn(btnCancel, 0);
            Grid.SetColumn(btnOk, 2);
            btmGrid.Children.Add(btnCancel);
            btmGrid.Children.Add(btnOk);
            stack.Children.Add(btmGrid);

            Content = stack;
            SourceInitialized += delegate { NativeWin32.ApplyDarkTitleBar(this, protectCapture); };
        }

        protected override void OnClosed(EventArgs e)
        {
            if (_copied) NativeWin32.ClearClipboardIfMatches(_code);
            base.OnClosed(e);
        }
    }

    internal sealed class RecoveryResetWindow : Window
    {
        public string RecoveryCode { get; private set; }
        public string NewPassword { get; private set; }
        public string NewHint { get; private set; }

        public RecoveryResetWindow(Window owner, bool isRelockMode, bool protectCapture)
        {
            Owner = owner;
            Title = "Khôi phục bằng Mã Cứu Hộ";
            Width = 420;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = UiPalette.BgWindow;
            Foreground = UiPalette.TextPrimary;
            FontFamily = new FontFamily("Segoe UI");

            var stack = new StackPanel { Margin = new Thickness(22) };
            stack.Children.Add(new TextBlock { Text = "Nhập Mã Cứu Hộ 32 ký tự:", FontSize = 12.5, Foreground = UiPalette.TextSecondary, Margin = new Thickness(0, 0, 0, 6) });

            var codeBox = new TextBox
            {
                Height = 40,
                Background = UiPalette.BgInput,
                BorderBrush = UiPalette.BorderInput,
                BorderThickness = new Thickness(1.2),
                Foreground = UiPalette.AccentCyan,
                CaretBrush = UiPalette.AccentCyan,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 13.5,
                CharacterCasing = CharacterCasing.Upper,
                VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(0, 0, 0, 12)
            };
            InputMethod.SetIsInputMethodEnabled(codeBox, false);
            stack.Children.Add(codeBox);

            var p1 = new SecretInputControl("Đặt lại mật khẩu mới...", true, this) { Margin = new Thickness(0, 0, 0, 10) };
            var p2 = new SecretInputControl("Nhập lại mật khẩu mới...", false, this) { Margin = new Thickness(0, 0, 0, 10) };
            stack.Children.Add(p1);
            stack.Children.Add(p2);

            var txtHint = new TextBox
            {
                Height = 38,
                Background = UiPalette.BgInput,
                BorderBrush = UiPalette.BorderInput,
                BorderThickness = new Thickness(1),
                Foreground = UiPalette.TextPrimary,
                CaretBrush = UiPalette.AccentCyan,
                FontSize = 12.5,
                VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(10, 0, 10, 0)
            };
            stack.Children.Add(new TextBlock { Text = "Gợi ý mật khẩu mới (tùy chọn):", FontSize = 12, Foreground = UiPalette.TextMuted, Margin = new Thickness(0, 0, 0, 4) });
            stack.Children.Add(txtHint);

            var lblErr = new TextBlock { Foreground = UiPalette.AccentRed, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 10), MinHeight = 18 };
            stack.Children.Add(lblErr);

            var btm = new Grid();
            btm.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });
            btm.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            btm.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var bCancel = UiFactory.MakeButton("Hủy", null, UiPalette.BgSecondary, UiPalette.BgSecondaryHover, UiPalette.TextPrimary, UiPalette.BorderCard, 40, 13, false);
            bCancel.IsCancel = true;
            bCancel.Click += delegate { DialogResult = false; };

            var bSubmit = UiFactory.MakeButton(isRelockMode ? "Đặt Lại & Khóa" : "Khôi Phục Kho", VectorIcons.Unlock, UiPalette.PrimaryBlue, UiPalette.PrimaryBlueHover, Brushes.White, UiPalette.PrimaryBlueHover, 40, 13.5, true);
            bSubmit.Click += delegate
            {
                try
                {
                    byte[] c = CryptoVault.NormalizeAndValidateRecoveryCode(codeBox.Text);
                    Array.Clear(c, 0, c.Length);
                    if (p1.Value.Length < 4) throw new Exception("Mật khẩu mới cần ít nhất 4 ký tự.");
                    if (!string.Equals(p1.Value, p2.Value, StringComparison.Ordinal)) throw new Exception("Mật khẩu nhập lại không khớp.");
                    NewHint = CryptoVault.ValidateAndCleanHint(p1.Value, txtHint.Text);
                    RecoveryCode = codeBox.Text;
                    NewPassword = p1.Value;
                    DialogResult = true;
                }
                catch (Exception ex)
                {
                    lblErr.Text = ex.Message;
                }
            };

            Grid.SetColumn(bCancel, 0);
            Grid.SetColumn(bSubmit, 2);
            btm.Children.Add(bCancel);
            btm.Children.Add(bSubmit);
            stack.Children.Add(btm);

            Content = stack;
            SourceInitialized += delegate { NativeWin32.ApplyDarkTitleBar(this, protectCapture); };
            Loaded += delegate { codeBox.Focus(); };
        }
    }

    internal sealed class ChangePasswordWindow : Window
    {
        public string CurrentPassword { get; private set; }
        public string NewPassword { get; private set; }
        public string UpdatedHint { get; private set; }

        public ChangePasswordWindow(Window owner, string currentHint, bool protectCapture)
        {
            Owner = owner;
            Title = "Đổi mật khẩu";
            Width = 400;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = UiPalette.BgWindow;
            Foreground = UiPalette.TextPrimary;
            FontFamily = new FontFamily("Segoe UI");

            var stack = new StackPanel { Margin = new Thickness(22) };
            var cur = new SecretInputControl("Mật khẩu hiện tại...", true, this) { Margin = new Thickness(0, 0, 0, 10) };
            var np1 = new SecretInputControl("Mật khẩu mới...", true, this) { Margin = new Thickness(0, 0, 0, 10) };
            var np2 = new SecretInputControl("Nhập lại mật khẩu mới...", false, this) { Margin = new Thickness(0, 0, 0, 10) };
            stack.Children.Add(cur);
            stack.Children.Add(np1);
            stack.Children.Add(np2);

            stack.Children.Add(new TextBlock { Text = "Gợi ý mật khẩu (tùy chọn):", FontSize = 12, Foreground = UiPalette.TextMuted, Margin = new Thickness(0, 0, 0, 4) });
            var txtHint = new TextBox
            {
                Text = currentHint ?? "",
                Height = 38,
                Background = UiPalette.BgInput,
                BorderBrush = UiPalette.BorderInput,
                BorderThickness = new Thickness(1),
                Foreground = UiPalette.TextPrimary,
                CaretBrush = UiPalette.AccentCyan,
                FontSize = 12.5,
                VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(10, 0, 10, 0)
            };
            stack.Children.Add(txtHint);

            var lblErr = new TextBlock { Foreground = UiPalette.AccentRed, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 10), MinHeight = 18 };
            stack.Children.Add(lblErr);

            var btm = new Grid();
            btm.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });
            btm.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            btm.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var bCancel = UiFactory.MakeButton("Hủy", null, UiPalette.BgSecondary, UiPalette.BgSecondaryHover, UiPalette.TextPrimary, UiPalette.BorderCard, 40, 13, false);
            bCancel.IsCancel = true;
            bCancel.Click += delegate { DialogResult = false; };

            var bSave = UiFactory.MakeButton("Lưu Mật Khẩu", VectorIcons.Key, UiPalette.PrimaryBlue, UiPalette.PrimaryBlueHover, Brushes.White, UiPalette.PrimaryBlueHover, 40, 13.5, true);
            bSave.Click += delegate
            {
                try
                {
                    if (string.IsNullOrEmpty(cur.Value)) throw new Exception("Hãy nhập mật khẩu hiện tại.");
                    if (np1.Value.Length < 4) throw new Exception("Mật khẩu mới cần ít nhất 4 ký tự.");
                    if (!string.Equals(np1.Value, np2.Value, StringComparison.Ordinal)) throw new Exception("Mật khẩu nhập lại không khớp.");
                    UpdatedHint = CryptoVault.ValidateAndCleanHint(np1.Value, txtHint.Text);
                    CurrentPassword = cur.Value;
                    NewPassword = np1.Value;
                    DialogResult = true;
                }
                catch (Exception ex)
                {
                    lblErr.Text = ex.Message;
                }
            };

            Grid.SetColumn(bCancel, 0);
            Grid.SetColumn(bSave, 2);
            btm.Children.Add(bCancel);
            btm.Children.Add(bSave);
            stack.Children.Add(btm);

            Content = stack;
            SourceInitialized += delegate { NativeWin32.ApplyDarkTitleBar(this, protectCapture); };
            Loaded += delegate { cur.FocusInput(); };
        }
    }

    internal sealed class ScrambledKeypadWindow : Window
    {
        private readonly SecretInputControl _target;
        private readonly System.Windows.Controls.Primitives.UniformGrid _grid;
        private bool _upper;
        private bool _sym;

        public ScrambledKeypadWindow(Window owner, SecretInputControl target, bool protectCapture = true)
        {
            Owner = owner;
            _target = target;
            Title = "Bàn phím ảo xáo trộn";
            Width = 390;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = UiPalette.BgWindow;
            Foreground = UiPalette.TextPrimary;

            var stack = new StackPanel { Margin = new Thickness(14) };
            _grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 10, Rows = 4, Margin = new Thickness(0, 0, 0, 10) };
            stack.Children.Add(_grid);

            var ctrlRow = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4 };
            var bShift = UiFactory.MakeButton("Hoa/Thường", null, UiPalette.BgSecondary, UiPalette.BgSecondaryHover, UiPalette.TextPrimary, UiPalette.BorderCard, 34, 11.5, false);
            bShift.Margin = new Thickness(0, 0, 4, 0);
            bShift.Click += delegate { _upper = !_upper; PopulateKeys(); };

            var bSym = UiFactory.MakeButton("Ký tự #!@", null, UiPalette.BgSecondary, UiPalette.BgSecondaryHover, UiPalette.TextPrimary, UiPalette.BorderCard, 34, 11.5, false);
            bSym.Margin = new Thickness(2, 0, 2, 0);
            bSym.Click += delegate { _sym = !_sym; PopulateKeys(); };

            var bBack = UiFactory.MakeButton("Xóa 1", null, UiPalette.BgSecondary, UiPalette.BgSecondaryHover, UiPalette.TextPrimary, UiPalette.BorderCard, 34, 11.5, false);
            bBack.Margin = new Thickness(2, 0, 4, 0);
            bBack.Click += delegate { _target.Backspace(); };

            var bDone = UiFactory.MakeButton("Xong", null, UiPalette.PrimaryEmerald, UiPalette.PrimaryEmeraldHover, Brushes.White, UiPalette.PrimaryEmeraldHover, 34, 12, true);
            bDone.IsDefault = true;
            bDone.IsCancel = true;
            bDone.Click += delegate { DialogResult = true; };

            ctrlRow.Children.Add(bShift);
            ctrlRow.Children.Add(bSym);
            ctrlRow.Children.Add(bBack);
            ctrlRow.Children.Add(bDone);
            stack.Children.Add(ctrlRow);

            Content = stack;
            PopulateKeys();
            SourceInitialized += delegate { NativeWin32.ApplyDarkTitleBar(this, protectCapture); };
        }

        private void PopulateKeys()
        {
            _grid.Children.Clear();
            string src = _sym
                ? "0123456789!@#$%^&*()-_=+[]{};:,.<>/?~|"
                : (_upper ? "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ@#" : "0123456789abcdefghijklmnopqrstuvwxyz@#");
            char[] arr = src.ToCharArray();

            byte[] rnd = new byte[4];
            using (var rng = new RNGCryptoServiceProvider())
            {
                for (int i = arr.Length - 1; i > 0; i--)
                {
                    rng.GetBytes(rnd);
                    int j = (int)(BitConverter.ToUInt32(rnd, 0) % (uint)(i + 1));
                    char t = arr[i]; arr[i] = arr[j]; arr[j] = t;
                }
            }

            for (int i = 0; i < Math.Min(arr.Length, 40); i++)
            {
                char ch = arr[i];
                var b = UiFactory.MakeButton(ch.ToString(), null, UiPalette.BgCard, UiPalette.PrimaryBlue, UiPalette.TextPrimary, UiPalette.BorderCard, 32, 13, true);
                b.Margin = new Thickness(2);
                b.Click += delegate { _target.AppendChar(ch); };
                _grid.Children.Add(b);
            }
        }
    }

    internal static class TacticalModal
    {
        public static void Alert(Window owner, string title, string message, bool protectCapture)
        {
            ShowDialogCore(owner, title, message, false, protectCapture);
        }

        public static bool Confirm(Window owner, string title, string message, bool protectCapture)
        {
            return ShowDialogCore(owner, title, message, true, protectCapture);
        }

        private static bool ShowDialogCore(Window owner, string title, string message, bool isConfirm, bool protectCapture)
        {
            var win = new Window
            {
                Owner = owner,
                Title = title,
                Width = 400,
                SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
                Background = UiPalette.BgWindow,
                Foreground = UiPalette.TextPrimary,
                FontFamily = new FontFamily("Segoe UI")
            };

            var stack = new StackPanel { Margin = new Thickness(22) };
            stack.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 14.5,
                FontWeight = FontWeights.Bold,
                Foreground = UiPalette.AccentAmber,
                Margin = new Thickness(0, 0, 0, 8)
            });

            stack.Children.Add(new TextBlock
            {
                Text = message,
                FontSize = 13,
                Foreground = UiPalette.TextPrimary,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 18)
            });

            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            if (isConfirm)
            {
                var bNo = UiFactory.MakeButton("Không", null, UiPalette.BgSecondary, UiPalette.BgSecondaryHover, UiPalette.TextPrimary, UiPalette.BorderCard, 36, 12.5, false);
                bNo.Width = 96;
                bNo.Margin = new Thickness(0, 0, 8, 0);
                bNo.IsCancel = true;
                bNo.Click += delegate { win.DialogResult = false; };
                row.Children.Add(bNo);
            }

            var bYes = UiFactory.MakeButton(isConfirm ? "Đồng ý" : "Đã hiểu", null, UiPalette.PrimaryBlue, UiPalette.PrimaryBlueHover, Brushes.White, UiPalette.PrimaryBlueHover, 36, 13, true);
            bYes.Width = 106;
            bYes.IsDefault = true;
            if (!isConfirm) bYes.IsCancel = true;
            bYes.Click += delegate { win.DialogResult = true; };
            row.Children.Add(bYes);

            stack.Children.Add(row);
            win.Content = stack;
            win.SourceInitialized += delegate { NativeWin32.ApplyDarkTitleBar(win, protectCapture); };
            return win.ShowDialog() == true;
        }
    }
}
