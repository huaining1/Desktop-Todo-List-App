using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;

namespace StickyTodo
{
    public class MainWindow : Window
    {
        private readonly StorageService _storage;
        private readonly ObservableCollection<TodoGroup> _groups;
        private readonly ObservableCollection<TodoGroup> _filteredGroups;
        private TodoGroup _activeGroup;
        private AppData _appData;
        private EdgeDockController _dockController;

        private int _themeIndex;
        private bool _isBatchMode;
        private bool _isHistoryView;
        private bool _isInitializing;
        private bool _userTopMost;
        private bool _isExiting;
        private TodoGroup _renamingTargetGroup;

        private WinForms.NotifyIcon _notifyIcon;
        private WinForms.ContextMenu _trayMenu;
        private WinForms.MenuItem _trayToggleItem;
        private WinForms.MenuItem _trayPinItem;
        private DateTime _lastTrayLeftClickUtc = DateTime.MinValue;

        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOOLWINDOW = 0x00000080;

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hwnd, int index);

        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);

        // Chrome & Header UI
        private Border _outerBorder;
        private Border _headerBorder;
        private Border _footerBorder;
        private TextBlock _titleBadge;
        private Border _dockBadgeBorder;
        private Button _themeBtn;
        private Button _pinBtn;
        private Slider _opacitySlider;
        private TextBlock _opacityText;

        // Group Bar & Inline Group Editor UI
        private ComboBox _groupComboBox;
        private Button _newGroupBtn;
        private Button _historyToggleBtn;
        private Border _groupEditBar;
        private TextBlock _groupEditLabel;
        private TextBox _groupNameBox;

        // Todo Workspace UI
        private Grid _todoWorkspace;
        private Button _singleModeBtn;
        private Button _batchModeBtn;
        private Grid _singleInputPanel;
        private Grid _batchInputPanel;
        private TextBox _singleInputBox;
        private TextBlock _singlePlaceholder;
        private TextBox _batchInputBox;
        private TextBlock _batchPlaceholder;
        private TextBlock _batchPreviewLabel;
        private Button _batchAddBtn;
        private Button _singleAddBtn;
        private ItemsControl _todoListControl;
        private TextBlock _emptyStateText;

        // History & Backup Panel UI
        private Grid _historyPanel;
        private TextBox _historySearchBox;
        private TextBlock _historySearchPlaceholder;
        private ItemsControl _historyListControl;
        private TextBlock _historyEmptyText;
        private TextBlock _backupStatusText;

        // Footer UI
        private TextBlock _footerSummaryText;
        private Button _clearCompletedBtn;

        public MainWindow()
        {
            _isInitializing = true;
            _storage = new StorageService();
            _groups = new ObservableCollection<TodoGroup>();
            _filteredGroups = new ObservableCollection<TodoGroup>();
            _appData = _storage.Load();

            ConfigureWindow();
            BuildUi();
            InitializeTrayIcon();
            LoadState();

            _isInitializing = false;
            ApplyTheme(_themeIndex);
            UpdateStats();
        }

        private void ConfigureWindow()
        {
            Title = "桌面便签";
            Width = _appData.WindowWidth;
            Height = _appData.WindowHeight;
            MinWidth = 300;
            MinHeight = 380;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.CanResizeWithGrip;
            ShowInTaskbar = false;

            SourceInitialized += delegate
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
                    SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TOOLWINDOW);
                }
            };

            if (!double.IsNaN(_appData.WindowLeft) && !double.IsNaN(_appData.WindowTop))
            {
                double maxLeft = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 80;
                double maxTop = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 80;
                if (_appData.WindowLeft >= SystemParameters.VirtualScreenLeft - 40 &&
                    _appData.WindowLeft <= maxLeft &&
                    _appData.WindowTop >= SystemParameters.VirtualScreenTop - 20 &&
                    _appData.WindowTop <= maxTop)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual;
                    Left = _appData.WindowLeft;
                    Top = _appData.WindowTop;
                }
                else
                {
                    PositionTopRight();
                }
            }
            else
            {
                PositionTopRight();
            }

            _dockController = new EdgeDockController(this);
            _dockController.DockStateChanged += OnDockStateChanged;

            LocationChanged += delegate
            {
                if (!_isInitializing && !_dockController.IsAnimating && !_dockController.IsHidden)
                {
                    SaveState();
                }
            };
            SizeChanged += delegate
            {
                if (!_isInitializing)
                {
                    _dockController.UpdateExpandedBoundsAfterResize();
                    SaveState();
                }
            };
            StateChanged += delegate
            {
                if (WindowState == WindowState.Normal)
                {
                    _dockController.EnsureExpanded();
                }
            };
            Loaded += delegate
            {
                DockEdge savedEdge = Enum.IsDefined(typeof(DockEdge), _appData.DockEdge)
                    ? (DockEdge)_appData.DockEdge
                    : DockEdge.None;
                _dockController.InitializeFromSaved(savedEdge);
            };
            Closing += (s, e) =>
            {
                if (!_isExiting)
                {
                    e.Cancel = true;
                    HideToTray();
                    return;
                }
                SaveState();
                DisposeTrayIcon();
            };
        }

        private void PositionTopRight()
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            var area = SystemParameters.WorkArea;
            Left = Math.Max(area.Left + 20, area.Right - Width - 28);
            Top = area.Top + 32;
        }

        private void BuildUi()
        {
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI, SimSun");

            _outerBorder = new Border
            {
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1),
                SnapsToDevicePixels = true
            };

            var rootGrid = new Grid();
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 0: Header
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 1: Opacity bar
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 2: Group bar + inline editor
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // 3: Workspace or History
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 4: Footer

            rootGrid.Children.Add(BuildHeader());
            rootGrid.Children.Add(BuildOpacityBar());
            rootGrid.Children.Add(BuildGroupSection());

            var bodyHost = new Grid();
            Grid.SetRow(bodyHost, 3);
            _todoWorkspace = BuildTodoWorkspace();
            _historyPanel = BuildHistoryPanel();
            bodyHost.Children.Add(_todoWorkspace);
            bodyHost.Children.Add(_historyPanel);
            rootGrid.Children.Add(bodyHost);

            rootGrid.Children.Add(BuildFooter());

            _outerBorder.Child = rootGrid;
            Content = _outerBorder;
        }

        private UIElement BuildHeader()
        {
            _headerBorder = new Border
            {
                CornerRadius = new CornerRadius(11, 11, 0, 0),
                Padding = new Thickness(12, 8, 8, 8),
                Cursor = Cursors.SizeAll
            };
            _headerBorder.MouseLeftButtonDown += (s, e) => BeginWindowDrag(e);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var leftPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };

            var titleText = new TextBlock
            {
                Text = "桌面便签",
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = BrushFromHex("#2C2923"),
                VerticalAlignment = VerticalAlignment.Center
            };

            var badgeBorder = new Border
            {
                Margin = new Thickness(8, 0, 0, 0),
                Padding = new Thickness(6, 1, 6, 1),
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromArgb(35, 0, 0, 0)),
                VerticalAlignment = VerticalAlignment.Center
            };
            _titleBadge = new TextBlock
            {
                Text = "0/0",
                FontSize = 11,
                Foreground = BrushFromHex("#444038")
            };
            badgeBorder.Child = _titleBadge;

            _dockBadgeBorder = new Border
            {
                Margin = new Thickness(5, 0, 0, 0),
                Padding = new Thickness(5, 1, 5, 1),
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(Color.FromArgb(40, 0, 0, 0)),
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed,
                ToolTip = "已贴边自动隐藏，拖离屏幕边缘即可取消"
            };
            _dockBadgeBorder.Child = new TextBlock
            {
                Text = "贴边",
                FontSize = 10,
                Foreground = BrushFromHex("#444038")
            };

            leftPanel.Children.Add(titleText);
            leftPanel.Children.Add(badgeBorder);
            leftPanel.Children.Add(_dockBadgeBorder);
            grid.Children.Add(leftPanel);

            var rightPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(rightPanel, 1);

            _themeBtn = CreateHeaderIconButton("🎨", "切换便签颜色");
            _themeBtn.Click += (s, e) =>
            {
                _themeIndex = (_themeIndex + 1) % NoteTheme.Presets.Length;
                ApplyTheme(_themeIndex);
                SaveState();
            };

            _pinBtn = CreateHeaderIconButton("📌", "置顶挂在桌面（点击切换）");
            _pinBtn.Click += (s, e) =>
            {
                _userTopMost = !_userTopMost;
                Topmost = (_dockController.CurrentEdge != DockEdge.None) || _userTopMost;
                UpdatePinAppearance();
                SaveState();
            };

            var minBtn = CreateHeaderIconButton("—", "隐藏到右下角托盘");
            minBtn.Click += (s, e) => HideToTray();

            var closeBtn = CreateHeaderIconButton("✕", "隐藏到后台托盘（右键右下角图标可退出）");
            closeBtn.Click += (s, e) => HideToTray();

            rightPanel.Children.Add(_themeBtn);
            rightPanel.Children.Add(_pinBtn);
            rightPanel.Children.Add(minBtn);
            rightPanel.Children.Add(closeBtn);
            grid.Children.Add(rightPanel);

            _headerBorder.Child = grid;
            Grid.SetRow(_headerBorder, 0);
            return _headerBorder;
        }

        private UIElement BuildOpacityBar()
        {
            var bar = new Border
            {
                Padding = new Thickness(12, 5, 12, 5),
                BorderThickness = new Thickness(0, 0, 0, 1),
                BorderBrush = new SolidColorBrush(Color.FromArgb(20, 0, 0, 0))
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var label = new TextBlock
            {
                Text = "透明度",
                FontSize = 11.5,
                Foreground = BrushFromHex("#5A554A"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };

            _opacitySlider = new Slider
            {
                Minimum = 0.25,
                Maximum = 1.0,
                TickFrequency = 0.05,
                SmallChange = 0.05,
                LargeChange = 0.1,
                IsSnapToTickEnabled = false,
                VerticalAlignment = VerticalAlignment.Center
            };
            _opacitySlider.ValueChanged += (s, e) =>
            {
                Opacity = _opacitySlider.Value;
                _opacityText.Text = string.Format("{0}%", (int)Math.Round(_opacitySlider.Value * 100));
                if (!_isInitializing)
                {
                    SaveState();
                }
            };
            Grid.SetColumn(_opacitySlider, 1);

            _opacityText = new TextBlock
            {
                Text = "95%",
                FontSize = 11.5,
                Width = 36,
                TextAlignment = TextAlignment.Right,
                Foreground = BrushFromHex("#5A554A"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0)
            };
            Grid.SetColumn(_opacityText, 2);

            grid.Children.Add(label);
            grid.Children.Add(_opacitySlider);
            grid.Children.Add(_opacityText);
            bar.Child = grid;

            Grid.SetRow(bar, 1);
            return bar;
        }

        private UIElement BuildGroupSection()
        {
            var stack = new StackPanel();
            Grid.SetRow(stack, 2);

            // Top group switcher bar
            var bar = new Border
            {
                Padding = new Thickness(12, 6, 12, 6),
                BorderThickness = new Thickness(0, 0, 0, 1),
                BorderBrush = new SolidColorBrush(Color.FromArgb(20, 0, 0, 0))
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _groupComboBox = new ComboBox
            {
                ItemsSource = _groups,
                DisplayMemberPath = "DisplayTitle",
                FontSize = 12,
                Height = 26,
                VerticalContentAlignment = VerticalAlignment.Center,
                ToolTip = "切换当前分组（可随时翻看历史记录）"
            };
            _groupComboBox.SelectionChanged += (s, e) =>
            {
                if (_isInitializing) return;
                var selected = _groupComboBox.SelectedItem as TodoGroup;
                if (selected != null && selected != _activeGroup)
                {
                    SwitchToGroup(selected, exitHistoryView: false);
                }
            };
            _groupComboBox.DropDownOpened += (s, e) =>
            {
                if (_dockController != null) _dockController.SetModalOpen(true);
            };
            _groupComboBox.DropDownClosed += (s, e) =>
            {
                if (_dockController != null) _dockController.SetModalOpen(false);
            };
            grid.Children.Add(_groupComboBox);

            _newGroupBtn = new Button
            {
                Content = "+ 新分组",
                Margin = new Thickness(6, 0, 0, 0),
                Padding = new Thickness(8, 3, 8, 3),
                Height = 26,
                FontSize = 11.5,
                Foreground = BrushFromHex("#3F3A30"),
                Background = new SolidColorBrush(Color.FromArgb(26, 0, 0, 0)),
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                ToolTip = "新建分组（如第二天的新任务），与之前记录分开保存"
            };
            _newGroupBtn.Click += (s, e) => OpenGroupEditor(null);
            Grid.SetColumn(_newGroupBtn, 1);
            grid.Children.Add(_newGroupBtn);

            _historyToggleBtn = new Button
            {
                Content = "历史/备份",
                Margin = new Thickness(5, 0, 0, 0),
                Padding = new Thickness(8, 3, 8, 3),
                Height = 26,
                FontSize = 11.5,
                Foreground = BrushFromHex("#3F3A30"),
                Background = new SolidColorBrush(Color.FromArgb(26, 0, 0, 0)),
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                ToolTip = "查看历史所有分组记录、搜索或导出/恢复备份"
            };
            _historyToggleBtn.Click += (s, e) => ToggleHistoryView(!_isHistoryView);
            Grid.SetColumn(_historyToggleBtn, 2);
            grid.Children.Add(_historyToggleBtn);

            bar.Child = grid;
            stack.Children.Add(bar);

            // Collapsible inline New / Rename group bar
            _groupEditBar = new Border
            {
                Visibility = Visibility.Collapsed,
                Padding = new Thickness(12, 6, 12, 6),
                Background = new SolidColorBrush(Color.FromArgb(16, 0, 0, 0)),
                BorderThickness = new Thickness(0, 0, 0, 1),
                BorderBrush = new SolidColorBrush(Color.FromArgb(20, 0, 0, 0))
            };

            var editGrid = new Grid();
            editGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            editGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            editGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            editGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _groupEditLabel = new TextBlock
            {
                Text = "新分组:",
                FontSize = 11.5,
                Foreground = BrushFromHex("#444038"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };
            editGrid.Children.Add(_groupEditLabel);

            _groupNameBox = new TextBox
            {
                FontSize = 12,
                Padding = new Thickness(6, 3, 6, 3),
                VerticalContentAlignment = VerticalAlignment.Center,
                BorderBrush = new SolidColorBrush(Color.FromArgb(45, 0, 0, 0)),
                BorderThickness = new Thickness(1)
            };
            _groupNameBox.TextChanged += (s, e) =>
            {
                if (!string.IsNullOrEmpty(_groupNameBox.Text) && _dockController != null)
                {
                    _dockController.NotifyUserTyping();
                }
            };
            _groupNameBox.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    ConfirmGroupEditor();
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape)
                {
                    CloseGroupEditor();
                    e.Handled = true;
                }
            };
            Grid.SetColumn(_groupNameBox, 1);
            editGrid.Children.Add(_groupNameBox);

            var okBtn = new Button
            {
                Content = "确定",
                Margin = new Thickness(6, 0, 0, 0),
                Padding = new Thickness(8, 3, 8, 3),
                FontSize = 11.5,
                Foreground = Brushes.White,
                Background = BrushFromHex("#4A6FE3"),
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand
            };
            okBtn.Click += (s, e) => ConfirmGroupEditor();
            Grid.SetColumn(okBtn, 2);
            editGrid.Children.Add(okBtn);

            var cancelBtn = new Button
            {
                Content = "取消",
                Margin = new Thickness(4, 0, 0, 0),
                Padding = new Thickness(7, 3, 7, 3),
                FontSize = 11.5,
                Foreground = BrushFromHex("#555046"),
                Background = new SolidColorBrush(Color.FromArgb(24, 0, 0, 0)),
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand
            };
            cancelBtn.Click += (s, e) => CloseGroupEditor();
            Grid.SetColumn(cancelBtn, 3);
            editGrid.Children.Add(cancelBtn);

            _groupEditBar.Child = editGrid;
            stack.Children.Add(_groupEditBar);

            return stack;
        }

        private Grid BuildTodoWorkspace()
        {
            var workspace = new Grid();
            workspace.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            workspace.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var addSection = BuildAddSection();
            Grid.SetRow(addSection, 0);
            workspace.Children.Add(addSection);

            var listSection = BuildTodoListSection();
            Grid.SetRow(listSection, 1);
            workspace.Children.Add(listSection);

            return workspace;
        }

        private UIElement BuildAddSection()
        {
            var container = new StackPanel
            {
                Margin = new Thickness(12, 8, 12, 6)
            };

            var modeRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 0, 0, 6)
            };

            _singleModeBtn = new Button
            {
                Content = "单条添加",
                FontSize = 11.5,
                Padding = new Thickness(9, 3, 9, 3),
                Margin = new Thickness(0, 0, 6, 0),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand
            };
            _singleModeBtn.Click += (s, e) => SetInputMode(false);

            _batchModeBtn = new Button
            {
                Content = "批量粘贴 (自动分割)",
                FontSize = 11.5,
                Padding = new Thickness(9, 3, 9, 3),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand
            };
            _batchModeBtn.Click += (s, e) => SetInputMode(true);

            modeRow.Children.Add(_singleModeBtn);
            modeRow.Children.Add(_batchModeBtn);
            container.Children.Add(modeRow);

            // Single Input Panel
            _singleInputPanel = new Grid();
            _singleInputPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _singleInputPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var singleBoxWrap = new Border
            {
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromArgb(45, 0, 0, 0)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 5, 8, 5)
            };

            var singleTextGrid = new Grid();
            _singlePlaceholder = new TextBlock
            {
                Text = "输入一条待办，按 Enter 添加...",
                FontSize = 12.5,
                Foreground = BrushFromHex("#A8A296"),
                IsHitTestVisible = false,
                VerticalAlignment = VerticalAlignment.Center
            };
            _singleInputBox = new TextBox
            {
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                FontSize = 12.5,
                Foreground = BrushFromHex("#2C2923"),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            _singleInputBox.TextChanged += (s, e) =>
            {
                bool isEmpty = string.IsNullOrEmpty(_singleInputBox.Text);
                _singlePlaceholder.Visibility = isEmpty ? Visibility.Visible : Visibility.Collapsed;
                if (!isEmpty && _dockController != null)
                {
                    _dockController.NotifyUserTyping();
                }
            };
            _singleInputBox.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    AddSingleTodo();
                    e.Handled = true;
                }
            };
            singleTextGrid.Children.Add(_singlePlaceholder);
            singleTextGrid.Children.Add(_singleInputBox);
            singleBoxWrap.Child = singleTextGrid;
            _singleInputPanel.Children.Add(singleBoxWrap);

            _singleAddBtn = new Button
            {
                Content = "+ 添加",
                Margin = new Thickness(6, 0, 0, 0),
                Padding = new Thickness(10, 5, 10, 5),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand
            };
            _singleAddBtn.Click += (s, e) => AddSingleTodo();
            Grid.SetColumn(_singleAddBtn, 1);
            _singleInputPanel.Children.Add(_singleAddBtn);
            container.Children.Add(_singleInputPanel);

            // Batch Input Panel
            _batchInputPanel = new Grid { Visibility = Visibility.Collapsed };
            _batchInputPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _batchInputPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var batchBoxWrap = new Border
            {
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromArgb(45, 0, 0, 0)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 6, 8, 6)
            };

            var batchTextGrid = new Grid();
            _batchPlaceholder = new TextBlock
            {
                Text = "粘贴一大坨待办，例如：\n1、买牛奶;2、写周报;3、回复客户邮件",
                FontSize = 12,
                Foreground = BrushFromHex("#A8A296"),
                IsHitTestVisible = false,
                TextWrapping = TextWrapping.Wrap
            };
            _batchInputBox = new TextBox
            {
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                FontSize = 12,
                Foreground = BrushFromHex("#2C2923"),
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                MinHeight = 62,
                MaxHeight = 110,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            _batchInputBox.TextChanged += (s, e) =>
            {
                UpdateBatchPreview();
                if (!string.IsNullOrEmpty(_batchInputBox.Text) && _dockController != null)
                {
                    _dockController.NotifyUserTyping();
                }
            };
            batchTextGrid.Children.Add(_batchPlaceholder);
            batchTextGrid.Children.Add(_batchInputBox);
            batchBoxWrap.Child = batchTextGrid;
            _batchInputPanel.Children.Add(batchBoxWrap);

            var batchActionGrid = new Grid { Margin = new Thickness(0, 6, 0, 0) };
            batchActionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            batchActionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _batchPreviewLabel = new TextBlock
            {
                Text = "支持 1、xxx;2、xxx 或换行自动分割",
                FontSize = 11,
                Foreground = BrushFromHex("#6C665A"),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            batchActionGrid.Children.Add(_batchPreviewLabel);

            _batchAddBtn = new Button
            {
                Content = "一键分割添加",
                Padding = new Thickness(10, 4, 10, 4),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                IsEnabled = false
            };
            _batchAddBtn.Click += (s, e) => AddBatchTodos();
            Grid.SetColumn(_batchAddBtn, 1);
            batchActionGrid.Children.Add(_batchAddBtn);

            Grid.SetRow(batchActionGrid, 1);
            _batchInputPanel.Children.Add(batchActionGrid);
            container.Children.Add(_batchInputPanel);

            return container;
        }

        private UIElement BuildTodoListSection()
        {
            var container = new Grid { Margin = new Thickness(8, 2, 8, 4) };

            _emptyStateText = new TextBlock
            {
                Text = "当前分组暂无待办事项\n在上方输入单条或粘贴批量待办 ✨",
                FontSize = 12.5,
                Foreground = BrushFromHex("#8A8375"),
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                LineHeight = 20
            };

            var scrollViewer = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Padding = new Thickness(2, 0, 4, 0)
            };

            _todoListControl = new ItemsControl
            {
                ItemTemplate = BuildTodoItemTemplate(0)
            };

            scrollViewer.Content = _todoListControl;
            container.Children.Add(scrollViewer);
            container.Children.Add(_emptyStateText);

            return container;
        }

        private const int MaxBranchDepth = 2;

        private DataTemplate BuildTodoItemTemplate(int depth)
        {
            var template = new DataTemplate(typeof(TodoItem));
            bool canAddBranch = depth < MaxBranchDepth;

            var outerStackFactory = new FrameworkElementFactory(typeof(StackPanel));

            var rowFactory = new FrameworkElementFactory(typeof(Border));
            rowFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            rowFactory.SetValue(Border.PaddingProperty, new Thickness(4, 5, 4, 5));
            rowFactory.SetValue(Border.MarginProperty, new Thickness(0, 1, 0, 1));
            rowFactory.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            rowFactory.AddHandler(UIElement.MouseEnterEvent, new MouseEventHandler((s, e) =>
            {
                var b = s as Border;
                if (b != null)
                {
                    b.Background = BrushFromHex(NoteTheme.Presets[_themeIndex].CardHoverHex);
                }
            }));
            rowFactory.AddHandler(UIElement.MouseLeaveEvent, new MouseEventHandler((s, e) =>
            {
                var b = s as Border;
                if (b != null)
                {
                    b.Background = Brushes.Transparent;
                }
            }));

            var rowMenu = new ContextMenu();
            rowMenu.Opened += (s, e) => { if (_dockController != null) _dockController.SetModalOpen(true); };
            rowMenu.Closed += (s, e) => { if (_dockController != null) _dockController.SetModalOpen(false); };
            if (canAddBranch)
            {
                var menuAddSub = new MenuItem { Header = "添加子分支" };
                menuAddSub.Click += (s, e) =>
                {
                    var item = GetTodoItemFromMenuSender(s);
                    if (item != null) BeginAddSubItem(item);
                };
                rowMenu.Items.Add(menuAddSub);
            }
            var menuEdit = new MenuItem { Header = "修改目标" };
            menuEdit.Click += (s, e) =>
            {
                var item = GetTodoItemFromMenuSender(s);
                if (item != null) BeginItemEdit(item);
            };
            var menuDelete = new MenuItem { Header = "删除该项" };
            menuDelete.Click += (s, e) =>
            {
                var item = GetTodoItemFromMenuSender(s);
                if (item != null) DeleteTodoItem(item);
            };
            rowMenu.Items.Add(menuEdit);
            rowMenu.Items.Add(menuDelete);
            rowFactory.SetValue(FrameworkElement.ContextMenuProperty, rowMenu);

            var gridFactory = new FrameworkElementFactory(typeof(Grid));

            var colExpand = new FrameworkElementFactory(typeof(ColumnDefinition));
            colExpand.SetValue(ColumnDefinition.WidthProperty, GridLength.Auto);
            var colCheck = new FrameworkElementFactory(typeof(ColumnDefinition));
            colCheck.SetValue(ColumnDefinition.WidthProperty, GridLength.Auto);
            var colText = new FrameworkElementFactory(typeof(ColumnDefinition));
            colText.SetValue(ColumnDefinition.WidthProperty, new GridLength(1, GridUnitType.Star));
            var colActions = new FrameworkElementFactory(typeof(ColumnDefinition));
            colActions.SetValue(ColumnDefinition.WidthProperty, GridLength.Auto);

            gridFactory.AppendChild(colExpand);
            gridFactory.AppendChild(colCheck);
            gridFactory.AppendChild(colText);
            gridFactory.AppendChild(colActions);

            // Column 0: Expand/Collapse branches toggle (only visible when HasSubItems == true)
            var expandBtnFactory = new FrameworkElementFactory(typeof(Button));
            expandBtnFactory.SetValue(Button.WidthProperty, 15.0);
            expandBtnFactory.SetValue(Button.HeightProperty, 18.0);
            expandBtnFactory.SetValue(Button.MarginProperty, new Thickness(0, 1, 2, 0));
            expandBtnFactory.SetValue(Button.PaddingProperty, new Thickness(0));
            expandBtnFactory.SetValue(Button.FontSizeProperty, 10.5);
            expandBtnFactory.SetValue(Button.ForegroundProperty, BrushFromHex("#6B6559"));
            expandBtnFactory.SetValue(Button.BackgroundProperty, Brushes.Transparent);
            expandBtnFactory.SetValue(Button.BorderThicknessProperty, new Thickness(0));
            expandBtnFactory.SetValue(Button.VerticalAlignmentProperty, VerticalAlignment.Top);
            expandBtnFactory.SetValue(Button.CursorProperty, Cursors.Hand);
            expandBtnFactory.SetValue(Button.ToolTipProperty, "展开/收起子分支");
            expandBtnFactory.SetBinding(Button.ContentProperty, new Binding("ExpandToggleIcon"));
            expandBtnFactory.AddHandler(Button.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var btn = s as Button;
                var item = btn != null ? btn.DataContext as TodoItem : null;
                if (item != null)
                {
                    item.IsExpanded = !item.IsExpanded;
                }
            }));
            expandBtnFactory.SetValue(
                FrameworkElement.StyleProperty,
                CreateBoolVisibilityStyle(typeof(Button), "HasSubItems", true, Visibility.Collapsed, Visibility.Visible));
            gridFactory.AppendChild(expandBtnFactory);

            // Column 1: CheckBox
            var checkFactory = new FrameworkElementFactory(typeof(CheckBox));
            checkFactory.SetValue(Grid.ColumnProperty, 1);
            checkFactory.SetValue(CheckBox.VerticalAlignmentProperty, VerticalAlignment.Top);
            checkFactory.SetValue(CheckBox.MarginProperty, new Thickness(0, 2, 7, 0));
            checkFactory.SetValue(CheckBox.CursorProperty, Cursors.Hand);
            checkFactory.SetValue(FrameworkElement.LayoutTransformProperty, new ScaleTransform(depth == 0 ? 1.15 : 1.02, depth == 0 ? 1.15 : 1.02));
            checkFactory.SetBinding(ToggleButton.IsCheckedProperty, new Binding("IsCompleted")
            {
                Mode = BindingMode.TwoWay,
                UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
            });
            checkFactory.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var cb = s as CheckBox;
                var item = cb != null ? cb.DataContext as TodoItem : null;
                if (item != null)
                {
                    OnItemToggled(item);
                }
            }));
            gridFactory.AppendChild(checkFactory);

            // Column 2: Display (Text + sub-progress badge) + Inline Edit TextBox
            var contentHostFactory = new FrameworkElementFactory(typeof(Grid));
            contentHostFactory.SetValue(Grid.ColumnProperty, 2);

            var displayGridFactory = new FrameworkElementFactory(typeof(Grid));
            var dColText = new FrameworkElementFactory(typeof(ColumnDefinition));
            dColText.SetValue(ColumnDefinition.WidthProperty, new GridLength(1, GridUnitType.Star));
            var dColBadge = new FrameworkElementFactory(typeof(ColumnDefinition));
            dColBadge.SetValue(ColumnDefinition.WidthProperty, GridLength.Auto);
            displayGridFactory.AppendChild(dColText);
            displayGridFactory.AppendChild(dColBadge);

            displayGridFactory.SetValue(
                FrameworkElement.StyleProperty,
                CreateBoolVisibilityStyle(typeof(Grid), "IsEditing", true, Visibility.Visible, Visibility.Collapsed));

            var textFactory = new FrameworkElementFactory(typeof(TextBlock));
            textFactory.SetValue(TextBlock.FontSizeProperty, depth == 0 ? 13.0 : 12.2);
            textFactory.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
            textFactory.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
            textFactory.SetValue(TextBlock.CursorProperty, Cursors.Hand);
            textFactory.SetValue(TextBlock.LineHeightProperty, depth == 0 ? 19.0 : 17.5);
            textFactory.SetBinding(TextBlock.TextProperty, new Binding("Text"));
            textFactory.AddHandler(UIElement.MouseLeftButtonUpEvent, new MouseButtonEventHandler((s, e) =>
            {
                var tb = s as TextBlock;
                var item = tb != null ? tb.DataContext as TodoItem : null;
                if (item != null && !item.IsEditing)
                {
                    item.IsCompleted = !item.IsCompleted;
                    OnItemToggled(item);
                }
            }));

            var textStyle = new Style(typeof(TextBlock));
            textStyle.Setters.Add(new Setter(TextBlock.ForegroundProperty, BrushFromHex(depth == 0 ? "#2C2923" : "#444038")));
            textStyle.Setters.Add(new Setter(TextBlock.TextDecorationsProperty, null));

            var completedTrigger = new DataTrigger
            {
                Binding = new Binding("IsCompleted"),
                Value = true
            };
            completedTrigger.Setters.Add(new Setter(TextBlock.ForegroundProperty, BrushFromHex("#969696")));
            completedTrigger.Setters.Add(new Setter(TextBlock.TextDecorationsProperty, TextDecorations.Strikethrough));
            textStyle.Triggers.Add(completedTrigger);

            textFactory.SetValue(FrameworkElement.StyleProperty, textStyle);
            displayGridFactory.AppendChild(textFactory);

            // Sub-task progress badge e.g. 1/3
            var subBadgeBorder = new FrameworkElementFactory(typeof(Border));
            subBadgeBorder.SetValue(Grid.ColumnProperty, 1);
            subBadgeBorder.SetValue(Border.MarginProperty, new Thickness(5, 1, 2, 0));
            subBadgeBorder.SetValue(Border.PaddingProperty, new Thickness(5, 0, 5, 0));
            subBadgeBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
            subBadgeBorder.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(24, 0, 0, 0)));
            subBadgeBorder.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            subBadgeBorder.SetValue(
                FrameworkElement.StyleProperty,
                CreateBoolVisibilityStyle(typeof(Border), "HasSubItems", true, Visibility.Collapsed, Visibility.Visible));

            var subBadgeText = new FrameworkElementFactory(typeof(TextBlock));
            subBadgeText.SetValue(TextBlock.FontSizeProperty, 10.5);
            subBadgeText.SetValue(TextBlock.ForegroundProperty, BrushFromHex("#6B6559"));
            subBadgeText.SetBinding(TextBlock.TextProperty, new Binding("SubProgressText"));
            subBadgeBorder.AppendChild(subBadgeText);
            displayGridFactory.AppendChild(subBadgeBorder);

            contentHostFactory.AppendChild(displayGridFactory);

            // Inline edit TextBox inside rounded white Border
            var editBoxBorderFactory = new FrameworkElementFactory(typeof(Border));
            editBoxBorderFactory.SetValue(Border.BackgroundProperty, Brushes.White);
            editBoxBorderFactory.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromArgb(90, 74, 111, 227)));
            editBoxBorderFactory.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            editBoxBorderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
            editBoxBorderFactory.SetValue(Border.PaddingProperty, new Thickness(5, 2, 5, 2));

            editBoxBorderFactory.SetValue(
                FrameworkElement.StyleProperty,
                CreateBoolVisibilityStyle(typeof(Border), "IsEditing", true, Visibility.Collapsed, Visibility.Visible));

            var editTextBoxFactory = new FrameworkElementFactory(typeof(TextBox));
            editTextBoxFactory.SetValue(TextBox.FontSizeProperty, depth == 0 ? 13.0 : 12.2);
            editTextBoxFactory.SetValue(TextBox.ForegroundProperty, BrushFromHex("#2C2923"));
            editTextBoxFactory.SetValue(TextBox.BackgroundProperty, Brushes.Transparent);
            editTextBoxFactory.SetValue(TextBox.BorderThicknessProperty, new Thickness(0));
            editTextBoxFactory.SetValue(TextBox.TextWrappingProperty, TextWrapping.Wrap);
            editTextBoxFactory.SetValue(TextBox.AcceptsReturnProperty, false);
            editTextBoxFactory.SetBinding(TextBox.TextProperty, new Binding("EditDraft")
            {
                Mode = BindingMode.TwoWay,
                UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
            });
            editTextBoxFactory.SetValue(AutoFocusOnVisibleProperty, true);
            editTextBoxFactory.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((s, e) =>
            {
                var tb = s as TextBox;
                if (tb != null && tb.IsVisible && _dockController != null)
                {
                    _dockController.NotifyUserTyping();
                }
            }));
            editTextBoxFactory.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((s, e) =>
            {
                var tb = s as TextBox;
                var item = tb != null ? tb.DataContext as TodoItem : null;
                if (item == null) return;

                if (e.Key == Key.Enter)
                {
                    CommitItemEdit(item);
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape)
                {
                    CancelItemEdit(item);
                    e.Handled = true;
                }
            }));
            editTextBoxFactory.AddHandler(UIElement.LostFocusEvent, new RoutedEventHandler((s, e) =>
            {
                var tb = s as TextBox;
                var item = tb != null ? tb.DataContext as TodoItem : null;
                if (item != null && item.IsEditing)
                {
                    CommitItemEdit(item);
                }
            }));

            editBoxBorderFactory.AppendChild(editTextBoxFactory);
            contentHostFactory.AppendChild(editBoxBorderFactory);
            gridFactory.AppendChild(contentHostFactory);

            // Column 3: Normal actions (+ / Edit / Delete) and Edit actions (Save / Cancel)
            var actionsHostFactory = new FrameworkElementFactory(typeof(Grid));
            actionsHostFactory.SetValue(Grid.ColumnProperty, 3);
            actionsHostFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Top);

            var normalActionsFactory = new FrameworkElementFactory(typeof(StackPanel));
            normalActionsFactory.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            normalActionsFactory.SetValue(
                FrameworkElement.StyleProperty,
                CreateBoolVisibilityStyle(typeof(StackPanel), "IsEditing", true, Visibility.Visible, Visibility.Collapsed));

            if (canAddBranch)
            {
                var addSubBtnFactory = new FrameworkElementFactory(typeof(Button));
                addSubBtnFactory.SetValue(Button.ContentProperty, "＋");
                addSubBtnFactory.SetValue(Button.FontSizeProperty, 11.0);
                addSubBtnFactory.SetValue(Button.ForegroundProperty, BrushFromHex("#7D7669"));
                addSubBtnFactory.SetValue(Button.BackgroundProperty, Brushes.Transparent);
                addSubBtnFactory.SetValue(Button.BorderThicknessProperty, new Thickness(0));
                addSubBtnFactory.SetValue(Button.PaddingProperty, new Thickness(4, 1, 3, 1));
                addSubBtnFactory.SetValue(Button.CursorProperty, Cursors.Hand);
                addSubBtnFactory.SetValue(Button.ToolTipProperty, "添加子分支小目标");
                addSubBtnFactory.AddHandler(Button.ClickEvent, new RoutedEventHandler((s, e) =>
                {
                    var btn = s as Button;
                    var item = btn != null ? btn.DataContext as TodoItem : null;
                    if (item != null) BeginAddSubItem(item);
                }));
                normalActionsFactory.AppendChild(addSubBtnFactory);
            }

            var editBtnFactory = new FrameworkElementFactory(typeof(Button));
            editBtnFactory.SetValue(Button.ContentProperty, "✎");
            editBtnFactory.SetValue(Button.FontSizeProperty, 11.5);
            editBtnFactory.SetValue(Button.ForegroundProperty, BrushFromHex("#8A8375"));
            editBtnFactory.SetValue(Button.BackgroundProperty, Brushes.Transparent);
            editBtnFactory.SetValue(Button.BorderThicknessProperty, new Thickness(0));
            editBtnFactory.SetValue(Button.PaddingProperty, new Thickness(4, 1, 3, 1));
            editBtnFactory.SetValue(Button.CursorProperty, Cursors.Hand);
            editBtnFactory.SetValue(Button.ToolTipProperty, "修改该项");
            editBtnFactory.AddHandler(Button.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var btn = s as Button;
                var item = btn != null ? btn.DataContext as TodoItem : null;
                if (item != null) BeginItemEdit(item);
            }));

            var delFactory = new FrameworkElementFactory(typeof(Button));
            delFactory.SetValue(Button.ContentProperty, "✕");
            delFactory.SetValue(Button.FontSizeProperty, 11.0);
            delFactory.SetValue(Button.ForegroundProperty, BrushFromHex("#9A9385"));
            delFactory.SetValue(Button.BackgroundProperty, Brushes.Transparent);
            delFactory.SetValue(Button.BorderThicknessProperty, new Thickness(0));
            delFactory.SetValue(Button.PaddingProperty, new Thickness(3, 1, 5, 1));
            delFactory.SetValue(Button.CursorProperty, Cursors.Hand);
            delFactory.SetValue(Button.ToolTipProperty, "删除该项");
            delFactory.AddHandler(Button.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var btn = s as Button;
                var item = btn != null ? btn.DataContext as TodoItem : null;
                if (item != null) DeleteTodoItem(item);
            }));

            normalActionsFactory.AppendChild(editBtnFactory);
            normalActionsFactory.AppendChild(delFactory);

            var editActionsFactory = new FrameworkElementFactory(typeof(StackPanel));
            editActionsFactory.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            editActionsFactory.SetValue(
                FrameworkElement.StyleProperty,
                CreateBoolVisibilityStyle(typeof(StackPanel), "IsEditing", true, Visibility.Collapsed, Visibility.Visible));

            var saveBtnFactory = new FrameworkElementFactory(typeof(Button));
            saveBtnFactory.SetValue(Button.ContentProperty, "✓");
            saveBtnFactory.SetValue(Button.FontSizeProperty, 12.0);
            saveBtnFactory.SetValue(Button.FontWeightProperty, FontWeights.Bold);
            saveBtnFactory.SetValue(Button.ForegroundProperty, BrushFromHex("#2E9E66"));
            saveBtnFactory.SetValue(Button.BackgroundProperty, Brushes.Transparent);
            saveBtnFactory.SetValue(Button.BorderThicknessProperty, new Thickness(0));
            saveBtnFactory.SetValue(Button.PaddingProperty, new Thickness(5, 1, 4, 1));
            saveBtnFactory.SetValue(Button.CursorProperty, Cursors.Hand);
            saveBtnFactory.SetValue(Button.ToolTipProperty, "保存修改 (Enter)");
            saveBtnFactory.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler((s, e) =>
            {
                var btn = s as Button;
                var item = btn != null ? btn.DataContext as TodoItem : null;
                if (item != null)
                {
                    CommitItemEdit(item);
                    e.Handled = true;
                }
            }));

            var cancelBtnFactory = new FrameworkElementFactory(typeof(Button));
            cancelBtnFactory.SetValue(Button.ContentProperty, "✕");
            cancelBtnFactory.SetValue(Button.FontSizeProperty, 11.0);
            cancelBtnFactory.SetValue(Button.ForegroundProperty, BrushFromHex("#B54545"));
            cancelBtnFactory.SetValue(Button.BackgroundProperty, Brushes.Transparent);
            cancelBtnFactory.SetValue(Button.BorderThicknessProperty, new Thickness(0));
            cancelBtnFactory.SetValue(Button.PaddingProperty, new Thickness(4, 1, 6, 1));
            cancelBtnFactory.SetValue(Button.CursorProperty, Cursors.Hand);
            cancelBtnFactory.SetValue(Button.ToolTipProperty, "取消修改 (Esc)");
            cancelBtnFactory.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler((s, e) =>
            {
                var btn = s as Button;
                var item = btn != null ? btn.DataContext as TodoItem : null;
                if (item != null)
                {
                    CancelItemEdit(item);
                    e.Handled = true;
                }
            }));

            editActionsFactory.AppendChild(saveBtnFactory);
            editActionsFactory.AppendChild(cancelBtnFactory);

            actionsHostFactory.AppendChild(normalActionsFactory);
            actionsHostFactory.AppendChild(editActionsFactory);
            gridFactory.AppendChild(actionsHostFactory);

            rowFactory.AppendChild(gridFactory);
            outerStackFactory.AppendChild(rowFactory);

            // Downward branch section: sub-items + inline add-branch input box
            if (canAddBranch)
            {
                var branchContainerFactory = new FrameworkElementFactory(typeof(Border));
                branchContainerFactory.SetValue(Border.MarginProperty, new Thickness(18, 1, 2, 3));
                branchContainerFactory.SetValue(Border.PaddingProperty, new Thickness(8, 0, 0, 0));
                branchContainerFactory.SetValue(Border.BorderThicknessProperty, new Thickness(1.5, 0, 0, 0));
                branchContainerFactory.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromArgb(42, 0, 0, 0)));

                var branchContainerStyle = new Style(typeof(Border));
                branchContainerStyle.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
                branchContainerStyle.Triggers.Add(CreateBoolVisibilityTrigger("ShowSubItemsArea", true, Visibility.Visible));
                branchContainerStyle.Triggers.Add(CreateBoolVisibilityTrigger("IsAddingSubItem", true, Visibility.Visible));
                branchContainerFactory.SetValue(FrameworkElement.StyleProperty, branchContainerStyle);

                var branchStackFactory = new FrameworkElementFactory(typeof(StackPanel));

                // Sub-items list
                var subItemsControlFactory = new FrameworkElementFactory(typeof(ItemsControl));
                subItemsControlFactory.SetBinding(ItemsControl.ItemsSourceProperty, new Binding("SubItems"));
                subItemsControlFactory.SetValue(ItemsControl.ItemTemplateProperty, BuildTodoItemTemplate(depth + 1));
                subItemsControlFactory.SetValue(
                    FrameworkElement.StyleProperty,
                    CreateBoolVisibilityStyle(typeof(ItemsControl), "ShowSubItemsArea", true, Visibility.Collapsed, Visibility.Visible));
                branchStackFactory.AppendChild(subItemsControlFactory);

                // Inline Add Sub-item bar
                var addSubWrapFactory = new FrameworkElementFactory(typeof(Border));
                addSubWrapFactory.SetValue(Border.MarginProperty, new Thickness(0, 3, 0, 2));
                addSubWrapFactory.SetValue(Border.PaddingProperty, new Thickness(6, 3, 4, 3));
                addSubWrapFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
                addSubWrapFactory.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(220, 255, 255, 255)));
                addSubWrapFactory.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromArgb(50, 0, 0, 0)));
                addSubWrapFactory.SetValue(Border.BorderThicknessProperty, new Thickness(1));
                addSubWrapFactory.SetValue(
                    FrameworkElement.StyleProperty,
                    CreateBoolVisibilityStyle(typeof(Border), "IsAddingSubItem", true, Visibility.Collapsed, Visibility.Visible));

                var addSubGrid = new FrameworkElementFactory(typeof(Grid));
                var sCol0 = new FrameworkElementFactory(typeof(ColumnDefinition));
                sCol0.SetValue(ColumnDefinition.WidthProperty, new GridLength(1, GridUnitType.Star));
                var sCol1 = new FrameworkElementFactory(typeof(ColumnDefinition));
                sCol1.SetValue(ColumnDefinition.WidthProperty, GridLength.Auto);
                var sCol2 = new FrameworkElementFactory(typeof(ColumnDefinition));
                sCol2.SetValue(ColumnDefinition.WidthProperty, GridLength.Auto);
                addSubGrid.AppendChild(sCol0);
                addSubGrid.AppendChild(sCol1);
                addSubGrid.AppendChild(sCol2);

                var subTextHost = new FrameworkElementFactory(typeof(Grid));
                var subPlaceholder = new FrameworkElementFactory(typeof(TextBlock));
                subPlaceholder.SetValue(TextBlock.TextProperty, "输入子目标（支持 1、xx;2、yy），Enter 添加");
                subPlaceholder.SetValue(TextBlock.FontSizeProperty, 11.5);
                subPlaceholder.SetValue(TextBlock.ForegroundProperty, BrushFromHex("#A8A296"));
                subPlaceholder.SetValue(TextBlock.IsHitTestVisibleProperty, false);
                subPlaceholder.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
                subPlaceholder.SetBinding(UIElement.VisibilityProperty, new Binding("SubItemDraft")
                {
                    Converter = new EmptyStringToVisibilityConverter()
                });

                var subInputBox = new FrameworkElementFactory(typeof(TextBox));
                subInputBox.SetValue(TextBox.FontSizeProperty, 12.0);
                subInputBox.SetValue(TextBox.ForegroundProperty, BrushFromHex("#2C2923"));
                subInputBox.SetValue(TextBox.BackgroundProperty, Brushes.Transparent);
                subInputBox.SetValue(TextBox.BorderThicknessProperty, new Thickness(0));
                subInputBox.SetValue(TextBox.VerticalContentAlignmentProperty, VerticalAlignment.Center);
                subInputBox.SetBinding(TextBox.TextProperty, new Binding("SubItemDraft")
                {
                    Mode = BindingMode.TwoWay,
                    UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
                });
                subInputBox.SetValue(AutoFocusOnVisibleProperty, true);
                subInputBox.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((s, e) =>
                {
                    var tb = s as TextBox;
                    if (tb != null && tb.IsVisible && _dockController != null)
                    {
                        _dockController.NotifyUserTyping();
                    }
                }));
                subInputBox.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((s, e) =>
                {
                    var tb = s as TextBox;
                    var item = tb != null ? tb.DataContext as TodoItem : null;
                    if (item == null) return;

                    if (e.Key == Key.Enter)
                    {
                        CommitAddSubItems(item, closeAfter: false);
                        e.Handled = true;
                    }
                    else if (e.Key == Key.Escape)
                    {
                        CancelAddSubItem(item);
                        e.Handled = true;
                    }
                }));
                subInputBox.AddHandler(UIElement.LostFocusEvent, new RoutedEventHandler((s, e) =>
                {
                    var tb = s as TextBox;
                    var item = tb != null ? tb.DataContext as TodoItem : null;
                    if (item != null && item.IsAddingSubItem)
                    {
                        if (!string.IsNullOrWhiteSpace(item.SubItemDraft))
                        {
                            CommitAddSubItems(item, closeAfter: true);
                        }
                        else
                        {
                            CancelAddSubItem(item);
                        }
                    }
                }));

                subTextHost.AppendChild(subPlaceholder);
                subTextHost.AppendChild(subInputBox);
                addSubGrid.AppendChild(subTextHost);

                var addSubConfirmBtn = new FrameworkElementFactory(typeof(Button));
                addSubConfirmBtn.SetValue(Grid.ColumnProperty, 1);
                addSubConfirmBtn.SetValue(Button.ContentProperty, "+");
                addSubConfirmBtn.SetValue(Button.FontSizeProperty, 12.5);
                addSubConfirmBtn.SetValue(Button.FontWeightProperty, FontWeights.Bold);
                addSubConfirmBtn.SetValue(Button.ForegroundProperty, BrushFromHex("#2E9E66"));
                addSubConfirmBtn.SetValue(Button.BackgroundProperty, Brushes.Transparent);
                addSubConfirmBtn.SetValue(Button.BorderThicknessProperty, new Thickness(0));
                addSubConfirmBtn.SetValue(Button.PaddingProperty, new Thickness(5, 0, 4, 0));
                addSubConfirmBtn.SetValue(Button.CursorProperty, Cursors.Hand);
                addSubConfirmBtn.SetValue(Button.ToolTipProperty, "添加分支 (Enter)");
                addSubConfirmBtn.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler((s, e) =>
                {
                    var btn = s as Button;
                    var item = btn != null ? btn.DataContext as TodoItem : null;
                    if (item != null)
                    {
                        CommitAddSubItems(item, closeAfter: false);
                        e.Handled = true;
                    }
                }));
                addSubGrid.AppendChild(addSubConfirmBtn);

                var closeSubBtn = new FrameworkElementFactory(typeof(Button));
                closeSubBtn.SetValue(Grid.ColumnProperty, 2);
                closeSubBtn.SetValue(Button.ContentProperty, "✕");
                closeSubBtn.SetValue(Button.FontSizeProperty, 10.5);
                closeSubBtn.SetValue(Button.ForegroundProperty, BrushFromHex("#9A9385"));
                closeSubBtn.SetValue(Button.BackgroundProperty, Brushes.Transparent);
                closeSubBtn.SetValue(Button.BorderThicknessProperty, new Thickness(0));
                closeSubBtn.SetValue(Button.PaddingProperty, new Thickness(4, 0, 2, 0));
                closeSubBtn.SetValue(Button.CursorProperty, Cursors.Hand);
                closeSubBtn.SetValue(Button.ToolTipProperty, "收起输入框 (Esc)");
                closeSubBtn.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler((s, e) =>
                {
                    var btn = s as Button;
                    var item = btn != null ? btn.DataContext as TodoItem : null;
                    if (item != null)
                    {
                        CancelAddSubItem(item);
                        e.Handled = true;
                    }
                }));
                addSubGrid.AppendChild(closeSubBtn);

                addSubWrapFactory.AppendChild(addSubGrid);
                branchStackFactory.AppendChild(addSubWrapFactory);
                branchContainerFactory.AppendChild(branchStackFactory);
                outerStackFactory.AppendChild(branchContainerFactory);
            }

            template.VisualTree = outerStackFactory;
            return template;
        }

        private Grid BuildHistoryPanel()
        {
            var panel = new Grid
            {
                Visibility = Visibility.Collapsed,
                Margin = new Thickness(12, 8, 12, 6)
            };
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Search box
            panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // History list
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Backup controls

            // Search box
            var searchWrap = new Border
            {
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromArgb(45, 0, 0, 0)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(0, 0, 0, 8)
            };
            var searchGrid = new Grid();
            _historySearchPlaceholder = new TextBlock
            {
                Text = "搜索历史分组名称或待办关键词...",
                FontSize = 12,
                Foreground = BrushFromHex("#A8A296"),
                IsHitTestVisible = false,
                VerticalAlignment = VerticalAlignment.Center
            };
            _historySearchBox = new TextBox
            {
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                FontSize = 12,
                Foreground = BrushFromHex("#2C2923"),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            _historySearchBox.TextChanged += (s, e) =>
            {
                bool isEmpty = string.IsNullOrEmpty(_historySearchBox.Text);
                _historySearchPlaceholder.Visibility = isEmpty ? Visibility.Visible : Visibility.Collapsed;
                if (!isEmpty && _dockController != null)
                {
                    _dockController.NotifyUserTyping();
                }
                RefreshHistoryFilter();
            };
            searchGrid.Children.Add(_historySearchPlaceholder);
            searchGrid.Children.Add(_historySearchBox);
            searchWrap.Child = searchGrid;
            Grid.SetRow(searchWrap, 0);
            panel.Children.Add(searchWrap);

            // History group cards list
            var listHost = new Grid();
            Grid.SetRow(listHost, 1);

            _historyEmptyText = new TextBlock
            {
                Text = "没有找到匹配的分组记录",
                FontSize = 12,
                Foreground = BrushFromHex("#8A8375"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed
            };

            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            _historyListControl = new ItemsControl
            {
                ItemsSource = _filteredGroups,
                ItemTemplate = BuildHistoryGroupTemplate()
            };
            scroll.Content = _historyListControl;
            listHost.Children.Add(scroll);
            listHost.Children.Add(_historyEmptyText);
            panel.Children.Add(listHost);

            // Backup & Restore bar
            var backupBox = new Border
            {
                Margin = new Thickness(0, 8, 0, 0),
                Padding = new Thickness(8, 8, 8, 8),
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromArgb(20, 0, 0, 0))
            };
            var backupStack = new StackPanel();

            _backupStatusText = new TextBlock
            {
                Text = "已开启每日自动备份（保存在同目录 backups 文件夹）",
                FontSize = 10.8,
                Foreground = BrushFromHex("#5C564A"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 6)
            };
            backupStack.Children.Add(_backupStatusText);

            var btnGrid = new Grid();
            btnGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            btnGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            btnGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var exportJsonBtn = CreateBackupActionButton("导出备份(.json)", "保存所有分组与历史记录到指定备份文件");
            exportJsonBtn.Margin = new Thickness(0, 0, 4, 0);
            exportJsonBtn.Click += (s, e) => ExportJsonBackupWithDialog();

            var exportTxtBtn = CreateBackupActionButton("导出文本(.txt)", "导出可读的历史待办清单文档");
            exportTxtBtn.Margin = new Thickness(2, 0, 2, 0);
            exportTxtBtn.Click += (s, e) => ExportTextArchiveWithDialog();
            Grid.SetColumn(exportTxtBtn, 1);

            var importBtn = CreateBackupActionButton("从备份恢复", "从 .json 备份文件导入恢复历史分组");
            importBtn.Margin = new Thickness(4, 0, 0, 0);
            importBtn.Click += (s, e) => ImportJsonBackupWithDialog();
            Grid.SetColumn(importBtn, 2);

            btnGrid.Children.Add(exportJsonBtn);
            btnGrid.Children.Add(exportTxtBtn);
            btnGrid.Children.Add(importBtn);
            backupStack.Children.Add(btnGrid);

            backupBox.Child = backupStack;
            Grid.SetRow(backupBox, 2);
            panel.Children.Add(backupBox);

            return panel;
        }

        private DataTemplate BuildHistoryGroupTemplate()
        {
            var template = new DataTemplate(typeof(TodoGroup));

            var cardFactory = new FrameworkElementFactory(typeof(Border));
            cardFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            cardFactory.SetValue(Border.PaddingProperty, new Thickness(9, 7, 9, 7));
            cardFactory.SetValue(Border.MarginProperty, new Thickness(0, 0, 0, 6));
            cardFactory.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(145, 255, 255, 255)));
            cardFactory.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromArgb(28, 0, 0, 0)));
            cardFactory.SetValue(Border.BorderThicknessProperty, new Thickness(1));

            var stackFactory = new FrameworkElementFactory(typeof(StackPanel));

            // Row 1: Group Name + Stats
            var topGrid = new FrameworkElementFactory(typeof(Grid));
            var c1 = new FrameworkElementFactory(typeof(ColumnDefinition));
            c1.SetValue(ColumnDefinition.WidthProperty, new GridLength(1, GridUnitType.Star));
            var c2 = new FrameworkElementFactory(typeof(ColumnDefinition));
            c2.SetValue(ColumnDefinition.WidthProperty, GridLength.Auto);
            topGrid.AppendChild(c1);
            topGrid.AppendChild(c2);

            var nameFactory = new FrameworkElementFactory(typeof(TextBlock));
            nameFactory.SetValue(TextBlock.FontSizeProperty, 13.0);
            nameFactory.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
            nameFactory.SetValue(TextBlock.ForegroundProperty, BrushFromHex("#2C2923"));
            nameFactory.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            nameFactory.SetBinding(TextBlock.TextProperty, new Binding("Name"));
            topGrid.AppendChild(nameFactory);

            var statsFactory = new FrameworkElementFactory(typeof(TextBlock));
            statsFactory.SetValue(Grid.ColumnProperty, 1);
            statsFactory.SetValue(TextBlock.FontSizeProperty, 11.0);
            statsFactory.SetValue(TextBlock.ForegroundProperty, BrushFromHex("#6B6559"));
            statsFactory.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
            statsFactory.SetValue(TextBlock.MarginProperty, new Thickness(8, 0, 0, 0));
            statsFactory.SetBinding(TextBlock.TextProperty, new Binding("StatsText"));
            topGrid.AppendChild(statsFactory);

            stackFactory.AppendChild(topGrid);

            // Row 2: Preview text
            var previewFactory = new FrameworkElementFactory(typeof(TextBlock));
            previewFactory.SetValue(TextBlock.FontSizeProperty, 11.5);
            previewFactory.SetValue(TextBlock.ForegroundProperty, BrushFromHex("#726C5F"));
            previewFactory.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            previewFactory.SetValue(TextBlock.MarginProperty, new Thickness(0, 3, 0, 5));
            previewFactory.SetBinding(TextBlock.TextProperty, new Binding("PreviewText"));
            stackFactory.AppendChild(previewFactory);

            // Row 3: CreatedAt + Action buttons
            var bottomGrid = new FrameworkElementFactory(typeof(Grid));
            var bc1 = new FrameworkElementFactory(typeof(ColumnDefinition));
            bc1.SetValue(ColumnDefinition.WidthProperty, new GridLength(1, GridUnitType.Star));
            var bc2 = new FrameworkElementFactory(typeof(ColumnDefinition));
            bc2.SetValue(ColumnDefinition.WidthProperty, GridLength.Auto);
            bottomGrid.AppendChild(bc1);
            bottomGrid.AppendChild(bc2);

            var timeFactory = new FrameworkElementFactory(typeof(TextBlock));
            timeFactory.SetValue(TextBlock.FontSizeProperty, 10.5);
            timeFactory.SetValue(TextBlock.ForegroundProperty, BrushFromHex("#938C7E"));
            timeFactory.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
            timeFactory.SetBinding(TextBlock.TextProperty, new Binding("CreatedAtText"));
            bottomGrid.AppendChild(timeFactory);

            var actionPanel = new FrameworkElementFactory(typeof(StackPanel));
            actionPanel.SetValue(Grid.ColumnProperty, 1);
            actionPanel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);

            var openBtn = CreateSmallCardButtonFactory("打开", "#4A6FE3", Brushes.White);
            openBtn.AddHandler(Button.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var group = ((Button)s).DataContext as TodoGroup;
                if (group != null)
                {
                    SwitchToGroup(group, exitHistoryView: true);
                }
            }));

            var renameBtn = CreateSmallCardButtonFactory("重命名", "#E8E3D5", BrushFromHex("#444038"));
            renameBtn.SetValue(Button.MarginProperty, new Thickness(5, 0, 0, 0));
            renameBtn.AddHandler(Button.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var group = ((Button)s).DataContext as TodoGroup;
                if (group != null)
                {
                    OpenGroupEditor(group);
                }
            }));

            var delBtn = CreateSmallCardButtonFactory("删除", "#F6DEDE", BrushFromHex("#B54545"));
            delBtn.SetValue(Button.MarginProperty, new Thickness(5, 0, 0, 0));
            delBtn.AddHandler(Button.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var group = ((Button)s).DataContext as TodoGroup;
                if (group != null)
                {
                    DeleteGroupWithConfirm(group);
                }
            }));

            actionPanel.AppendChild(openBtn);
            actionPanel.AppendChild(renameBtn);
            actionPanel.AppendChild(delBtn);
            bottomGrid.AppendChild(actionPanel);

            stackFactory.AppendChild(bottomGrid);
            cardFactory.AppendChild(stackFactory);
            template.VisualTree = cardFactory;
            return template;
        }

        private static FrameworkElementFactory CreateSmallCardButtonFactory(string text, string bgHex, Brush fg)
        {
            var f = new FrameworkElementFactory(typeof(Button));
            f.SetValue(Button.ContentProperty, text);
            f.SetValue(Button.FontSizeProperty, 11.0);
            f.SetValue(Button.PaddingProperty, new Thickness(8, 2, 8, 2));
            f.SetValue(Button.BackgroundProperty, BrushFromHex(bgHex));
            f.SetValue(Button.ForegroundProperty, fg);
            f.SetValue(Button.BorderThicknessProperty, new Thickness(0));
            f.SetValue(Button.CursorProperty, Cursors.Hand);
            return f;
        }

        private static Button CreateBackupActionButton(string text, string tooltip)
        {
            return new Button
            {
                Content = text,
                ToolTip = tooltip,
                FontSize = 11,
                Padding = new Thickness(4, 5, 4, 5),
                Foreground = BrushFromHex("#3A362E"),
                Background = new SolidColorBrush(Color.FromArgb(190, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(40, 0, 0, 0)),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand
            };
        }

        private UIElement BuildFooter()
        {
            _footerBorder = new Border
            {
                CornerRadius = new CornerRadius(0, 0, 11, 11),
                Padding = new Thickness(12, 6, 20, 7),
                BorderThickness = new Thickness(0, 1, 0, 0),
                BorderBrush = new SolidColorBrush(Color.FromArgb(20, 0, 0, 0)),
                Cursor = Cursors.SizeAll
            };
            _footerBorder.MouseLeftButtonDown += (s, e) => BeginWindowDrag(e);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _footerSummaryText = new TextBlock
            {
                Text = "共 0 项 · 已完成 0 项",
                FontSize = 11.5,
                Foreground = BrushFromHex("#6B6559"),
                VerticalAlignment = VerticalAlignment.Center
            };
            grid.Children.Add(_footerSummaryText);

            _clearCompletedBtn = new Button
            {
                Content = "清除已完成",
                FontSize = 11.5,
                Foreground = BrushFromHex("#6B6559"),
                Background = new SolidColorBrush(Color.FromArgb(22, 0, 0, 0)),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(8, 3, 8, 3),
                Cursor = Cursors.Hand,
                Visibility = Visibility.Collapsed
            };
            _clearCompletedBtn.Click += (s, e) => ClearCompletedTodos();
            Grid.SetColumn(_clearCompletedBtn, 1);
            grid.Children.Add(_clearCompletedBtn);

            _footerBorder.Child = grid;
            Grid.SetRow(_footerBorder, 4);
            return _footerBorder;
        }

        private Button CreateHeaderIconButton(string content, string tooltip)
        {
            return new Button
            {
                Content = content,
                ToolTip = tooltip,
                Width = 26,
                Height = 24,
                Margin = new Thickness(2, 0, 0, 0),
                FontSize = 12,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = BrushFromHex("#444038"),
                Cursor = Cursors.Hand
            };
        }

        private void LoadState()
        {
            _themeIndex = _appData.ThemeIndex;
            if (_themeIndex < 0 || _themeIndex >= NoteTheme.Presets.Length)
            {
                _themeIndex = 0;
            }

            _userTopMost = _appData.TopMost;
            Topmost = _userTopMost;
            UpdatePinAppearance();

            _opacitySlider.Value = _appData.Opacity;
            Opacity = _appData.Opacity;
            _opacityText.Text = string.Format("{0}%", (int)Math.Round(_appData.Opacity * 100));

            _groups.Clear();
            foreach (var group in StorageService.ToGroupList(_appData.Groups))
            {
                _groups.Add(group);
            }

            if (_groups.Count == 0)
            {
                _groups.Add(new TodoGroup(DateTime.Now.ToString("yyyy-MM-dd")));
            }

            TodoGroup active = _groups.FirstOrDefault(g => g.Id == _appData.ActiveGroupId) ?? _groups[0];
            SwitchToGroup(active, exitHistoryView: true);
            SetInputMode(false);
        }

        private AppData BuildAppDataSnapshot()
        {
            if (WindowState == WindowState.Normal)
            {
                if (_dockController != null && _dockController.CurrentEdge != DockEdge.None)
                {
                    _appData.WindowLeft = _dockController.ExpandedLeft;
                    _appData.WindowTop = _dockController.ExpandedTop;
                }
                else
                {
                    _appData.WindowLeft = Left;
                    _appData.WindowTop = Top;
                }
                _appData.WindowWidth = Width;
                _appData.WindowHeight = Height;
            }

            _appData.Opacity = _opacitySlider.Value;
            _appData.TopMost = _userTopMost;
            _appData.ThemeIndex = _themeIndex;
            _appData.DockEdge = _dockController != null ? (int)_dockController.CurrentEdge : 0;
            _appData.ActiveGroupId = _activeGroup != null ? _activeGroup.Id : null;
            _appData.Groups = StorageService.ToGroupDtoList(_groups);
            _appData.Items = new List<TodoItemDto>();
            return _appData;
        }

        private void SaveState()
        {
            if (_isInitializing) return;
            _storage.Save(BuildAppDataSnapshot());
        }

        private void SwitchToGroup(TodoGroup group, bool exitHistoryView)
        {
            if (group == null) return;
            CommitAllPendingEdits();
            _activeGroup = group;
            _todoListControl.ItemsSource = _activeGroup.Items;

            if (_groupComboBox.SelectedItem != _activeGroup)
            {
                _groupComboBox.SelectedItem = _activeGroup;
            }

            if (exitHistoryView && _isHistoryView)
            {
                ToggleHistoryView(false);
            }

            UpdateStats();
            SaveState();
        }

        private void OpenGroupEditor(TodoGroup targetForRename)
        {
            _renamingTargetGroup = targetForRename;
            if (targetForRename == null)
            {
                _groupEditLabel.Text = "新分组:";
                _groupNameBox.Text = SuggestNewGroupName();
            }
            else
            {
                _groupEditLabel.Text = "重命名:";
                _groupNameBox.Text = targetForRename.Name;
            }

            _groupEditBar.Visibility = Visibility.Visible;
            _groupNameBox.Focus();
            _groupNameBox.SelectAll();
        }

        private void CloseGroupEditor()
        {
            _groupEditBar.Visibility = Visibility.Collapsed;
            _renamingTargetGroup = null;
            if (_dockController != null) _dockController.ClearTypingGrace();
        }

        private void ConfirmGroupEditor()
        {
            string name = (_groupNameBox.Text ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(name))
            {
                return;
            }

            if (_renamingTargetGroup == null)
            {
                var newGroup = new TodoGroup(name);
                _groups.Insert(0, newGroup);
                CloseGroupEditor();
                SwitchToGroup(newGroup, exitHistoryView: true);
                if (!_isBatchMode)
                {
                    _singleInputBox.Focus();
                }
            }
            else
            {
                _renamingTargetGroup.Name = name;
                CloseGroupEditor();
                RefreshHistoryFilter();
                SaveState();
            }
        }

        private string SuggestNewGroupName()
        {
            string baseName = DateTime.Now.ToString("yyyy-MM-dd");
            if (!_groups.Any(g => string.Equals(g.Name, baseName, StringComparison.OrdinalIgnoreCase)))
            {
                return baseName;
            }

            int index = 2;
            while (_groups.Any(g => string.Equals(g.Name, baseName + " (" + index + ")", StringComparison.OrdinalIgnoreCase)))
            {
                index++;
            }
            return baseName + " (" + index + ")";
        }

        private void DeleteGroupWithConfirm(TodoGroup group)
        {
            if (group == null) return;

            bool confirmed = true;
            if (group.Items.Count > 0)
            {
                confirmed = ShowModalConfirm(
                    string.Format("确定要删除分组「{0}」及其中的 {1} 条记录吗？\n删除后可通过备份文件恢复。", group.Name, group.Items.Count),
                    "确认删除分组");
            }

            if (!confirmed) return;

            bool wasActive = (_activeGroup == group);
            _groups.Remove(group);

            if (_groups.Count == 0)
            {
                var fallback = new TodoGroup(DateTime.Now.ToString("yyyy-MM-dd"));
                _groups.Add(fallback);
            }

            if (wasActive || _activeGroup == null)
            {
                SwitchToGroup(_groups[0], exitHistoryView: false);
            }

            RefreshHistoryFilter();
            UpdateStats();
            SaveState();
        }

        private void ToggleHistoryView(bool showHistory)
        {
            if (showHistory)
            {
                CommitAllPendingEdits();
            }
            _isHistoryView = showHistory;
            _todoWorkspace.Visibility = showHistory ? Visibility.Collapsed : Visibility.Visible;
            _historyPanel.Visibility = showHistory ? Visibility.Visible : Visibility.Collapsed;
            _historyToggleBtn.Content = showHistory ? "返回便签" : "历史/备份";

            if (showHistory)
            {
                RefreshHistoryFilter();
            }

            UpdateStats();
        }

        private void RefreshHistoryFilter()
        {
            string query = (_historySearchBox != null ? _historySearchBox.Text : string.Empty).Trim();
            _filteredGroups.Clear();

            foreach (var group in _groups)
            {
                if (string.IsNullOrEmpty(query) || GroupMatchesQuery(group, query))
                {
                    _filteredGroups.Add(group);
                }
            }

            if (_historyEmptyText != null)
            {
                _historyEmptyText.Visibility = _filteredGroups.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private static bool GroupMatchesQuery(TodoGroup group, string query)
        {
            if (group.Name != null && group.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            if (group.CreatedAtText.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            if (group.Items != null && ItemsMatchQuery(group.Items, query))
            {
                return true;
            }

            return false;
        }

        private static bool ItemsMatchQuery(IEnumerable<TodoItem> items, string query)
        {
            foreach (var item in items)
            {
                if (item.Text != null && item.Text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
                if (item.SubItems != null && item.SubItems.Count > 0 && ItemsMatchQuery(item.SubItems, query))
                {
                    return true;
                }
            }
            return false;
        }

        private void ExportJsonBackupWithDialog()
        {
            _dockController.SetModalOpen(true);
            try
            {
                var dlg = new SaveFileDialog
                {
                    Title = "导出便签备份文件",
                    Filter = "JSON 备份文件 (*.json)|*.json",
                    FileName = "便签待办备份_" + DateTime.Now.ToString("yyyy-MM-dd") + ".json"
                };

                if (dlg.ShowDialog(this) == true)
                {
                    _storage.ExportJsonBackup(dlg.FileName, BuildAppDataSnapshot());
                    _backupStatusText.Text = "已导出备份：" + System.IO.Path.GetFileName(dlg.FileName);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "导出备份失败：" + ex.Message, "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                _dockController.SetModalOpen(false);
            }
        }

        private void ExportTextArchiveWithDialog()
        {
            _dockController.SetModalOpen(true);
            try
            {
                var dlg = new SaveFileDialog
                {
                    Title = "导出历史待办文本",
                    Filter = "文本文件 (*.txt)|*.txt",
                    FileName = "便签待办存档_" + DateTime.Now.ToString("yyyy-MM-dd") + ".txt"
                };

                if (dlg.ShowDialog(this) == true)
                {
                    _storage.ExportTextArchive(dlg.FileName, _groups);
                    _backupStatusText.Text = "已导出文本：" + System.IO.Path.GetFileName(dlg.FileName);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "导出文本失败：" + ex.Message, "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                _dockController.SetModalOpen(false);
            }
        }

        private void ImportJsonBackupWithDialog()
        {
            _dockController.SetModalOpen(true);
            try
            {
                var dlg = new OpenFileDialog
                {
                    Title = "选择备份文件恢复",
                    Filter = "JSON 备份文件 (*.json)|*.json",
                    InitialDirectory = System.IO.Directory.Exists(_storage.BackupDirectory)
                        ? _storage.BackupDirectory
                        : System.IO.Path.GetDirectoryName(_storage.FilePath)
                };

                if (dlg.ShowDialog(this) == true)
                {
                    int added = _storage.ImportJsonBackup(dlg.FileName, _groups);
                    RefreshHistoryFilter();
                    UpdateStats();
                    SaveState();
                    _backupStatusText.Text = added > 0
                        ? string.Format("已从备份恢复 {0} 个分组（原有记录已保留）", added)
                        : "备份中的记录已全部存在，无需重复恢复";
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "恢复备份失败：" + ex.Message, "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                _dockController.SetModalOpen(false);
            }
        }

        private bool ShowModalConfirm(string message, string title)
        {
            _dockController.SetModalOpen(true);
            try
            {
                return MessageBox.Show(this, message, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
            }
            finally
            {
                _dockController.SetModalOpen(false);
            }
        }

        private void BeginWindowDrag(MouseButtonEventArgs e)
        {
            if (e.ButtonState != MouseButtonState.Pressed) return;

            _dockController.BeginDrag();
            try
            {
                DragMove();
            }
            finally
            {
                _dockController.EndDrag();
                SaveState();
            }
        }

        private void OnDockStateChanged()
        {
            bool isDocked = _dockController.CurrentEdge != DockEdge.None;
            _dockBadgeBorder.Visibility = isDocked ? Visibility.Visible : Visibility.Collapsed;

            Topmost = isDocked || _userTopMost;
            UpdatePinAppearance();

            Opacity = _dockController.IsHidden
                ? Math.Max(_opacitySlider.Value, 0.78)
                : _opacitySlider.Value;
        }

        private void SetInputMode(bool batchMode)
        {
            _isBatchMode = batchMode;
            _singleInputPanel.Visibility = batchMode ? Visibility.Collapsed : Visibility.Visible;
            _batchInputPanel.Visibility = batchMode ? Visibility.Visible : Visibility.Collapsed;
            UpdateModeButtonStyles();
        }

        private void UpdateModeButtonStyles()
        {
            var theme = NoteTheme.Presets[_themeIndex];
            var accentBrush = BrushFromHex(theme.AccentHex);
            var inactiveBg = new SolidColorBrush(Color.FromArgb(20, 0, 0, 0));
            var inactiveFg = BrushFromHex("#524D43");

            if (!_isBatchMode)
            {
                _singleModeBtn.Background = accentBrush;
                _singleModeBtn.BorderBrush = accentBrush;
                _singleModeBtn.Foreground = Brushes.White;

                _batchModeBtn.Background = inactiveBg;
                _batchModeBtn.BorderBrush = Brushes.Transparent;
                _batchModeBtn.Foreground = inactiveFg;
            }
            else
            {
                _batchModeBtn.Background = accentBrush;
                _batchModeBtn.BorderBrush = accentBrush;
                _batchModeBtn.Foreground = Brushes.White;

                _singleModeBtn.Background = inactiveBg;
                _singleModeBtn.BorderBrush = Brushes.Transparent;
                _singleModeBtn.Foreground = inactiveFg;
            }
        }

        private void ApplyTheme(int index)
        {
            var theme = NoteTheme.Presets[index];
            _outerBorder.Background = BrushFromHex(theme.BackgroundHex);
            _outerBorder.BorderBrush = BrushFromHex(theme.BorderHex);
            _headerBorder.Background = BrushFromHex(theme.HeaderHex);

            var accent = BrushFromHex(theme.AccentHex);
            _singleAddBtn.Background = accent;
            _batchAddBtn.Background = accent;

            UpdateModeButtonStyles();
            UpdatePinAppearance();
        }

        private void InitializeTrayIcon()
        {
            _trayMenu = new WinForms.ContextMenu();

            _trayToggleItem = new WinForms.MenuItem("隐藏便签", (s, e) => ToggleVisibilityFromTray());
            _trayToggleItem.DefaultItem = true;

            var newGroupItem = new WinForms.MenuItem("新建分组...", (s, e) =>
            {
                ShowFromTray();
                if (_isHistoryView) ToggleHistoryView(false);
                OpenGroupEditor(null);
            });

            var historyItem = new WinForms.MenuItem("历史与备份", (s, e) =>
            {
                ShowFromTray();
                if (!_isHistoryView) ToggleHistoryView(true);
            });

            _trayPinItem = new WinForms.MenuItem("置顶显示", (s, e) =>
            {
                _userTopMost = !_userTopMost;
                Topmost = (_dockController.CurrentEdge != DockEdge.None) || _userTopMost;
                UpdatePinAppearance();
                SaveState();
            });

            var exitItem = new WinForms.MenuItem("退出", (s, e) => ExitApplication());

            _trayMenu.MenuItems.Add(_trayToggleItem);
            _trayMenu.MenuItems.Add(newGroupItem);
            _trayMenu.MenuItems.Add(historyItem);
            _trayMenu.MenuItems.Add("-");
            _trayMenu.MenuItems.Add(_trayPinItem);
            _trayMenu.MenuItems.Add("-");
            _trayMenu.MenuItems.Add(exitItem);

            _trayMenu.Popup += (s, e) =>
            {
                bool visibleOnScreen = IsVisible && WindowState != WindowState.Minimized && (_dockController == null || !_dockController.IsHidden);
                _trayToggleItem.Text = visibleOnScreen ? "隐藏便签" : "显示便签";
                _trayPinItem.Checked = Topmost;
                _trayPinItem.Enabled = (_dockController == null || _dockController.CurrentEdge == DockEdge.None);
            };

            System.Drawing.Icon trayIcon = null;
            try
            {
                string exePath = System.Reflection.Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrEmpty(exePath) && System.IO.File.Exists(exePath))
                {
                    trayIcon = System.Drawing.Icon.ExtractAssociatedIcon(exePath);
                }
            }
            catch
            {
                trayIcon = null;
            }

            _notifyIcon = new WinForms.NotifyIcon
            {
                Icon = trayIcon ?? System.Drawing.SystemIcons.Application,
                Text = "桌面便签（左键显示/隐藏，右键更多操作）",
                ContextMenu = _trayMenu,
                Visible = true
            };

            _notifyIcon.MouseClick += (s, e) =>
            {
                if (e.Button == WinForms.MouseButtons.Left)
                {
                    OnTrayLeftClick();
                }
            };
        }

        private void OnTrayLeftClick()
        {
            var now = DateTime.UtcNow;
            if ((now - _lastTrayLeftClickUtc).TotalMilliseconds < 350)
            {
                return;
            }
            _lastTrayLeftClickUtc = now;

            if (!IsVisible || WindowState == WindowState.Minimized || (_dockController != null && _dockController.IsHidden))
            {
                ShowFromTray();
                return;
            }

            if (Topmost)
            {
                HideToTray();
            }
            else
            {
                ShowFromTray();
            }
        }

        private void ToggleVisibilityFromTray()
        {
            if (!IsVisible || WindowState == WindowState.Minimized || (_dockController != null && _dockController.IsHidden))
            {
                ShowFromTray();
            }
            else
            {
                HideToTray();
            }
        }

        public void HideToTray()
        {
            CommitAllPendingEdits();
            SaveState();
            Hide();
        }

        public void ShowFromTray()
        {
            if (!IsVisible)
            {
                Show();
            }

            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }

            if (_dockController != null && _dockController.CurrentEdge != DockEdge.None)
            {
                _dockController.EnsureExpanded();
            }

            if (!Topmost)
            {
                Topmost = true;
                Activate();
                Topmost = false;
            }
            else
            {
                Activate();
            }
        }

        public void ExitApplication()
        {
            if (_isExiting) return;
            _isExiting = true;
            CommitAllPendingEdits();
            SaveState();
            DisposeTrayIcon();
            Application.Current.Shutdown();
        }

        private void DisposeTrayIcon()
        {
            if (_notifyIcon != null)
            {
                _notifyIcon.Visible = false;
                _notifyIcon.Dispose();
                _notifyIcon = null;
            }
            if (_trayMenu != null)
            {
                _trayMenu.Dispose();
                _trayMenu = null;
            }
        }

        private void UpdatePinAppearance()
        {
            if (Topmost)
            {
                var theme = NoteTheme.Presets[_themeIndex];
                _pinBtn.Background = new SolidColorBrush(Color.FromArgb(40, 0, 0, 0));
                _pinBtn.Foreground = BrushFromHex(theme.AccentHex);
                _pinBtn.ToolTip = "已置顶在桌面（点击取消置顶）";
            }
            else
            {
                _pinBtn.Background = Brushes.Transparent;
                _pinBtn.Foreground = BrushFromHex("#777166");
                _pinBtn.ToolTip = "未置顶（点击置顶挂在桌面）";
            }
        }

        private void AddSingleTodo()
        {
            if (_activeGroup == null) return;
            string text = TodoParser.ParseSingle(_singleInputBox.Text);
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            _activeGroup.Items.Add(new TodoItem(text));
            _activeGroup.RefreshSummary();
            _singleInputBox.Clear();
            _singleInputBox.Focus();
            _dockController.ClearTypingGrace();
            UpdateStats();
            SaveState();
        }

        private void UpdateBatchPreview()
        {
            string raw = _batchInputBox.Text;
            _batchPlaceholder.Visibility = string.IsNullOrEmpty(raw) ? Visibility.Visible : Visibility.Collapsed;

            List<string> parsed = TodoParser.ParseBatch(raw);
            if (parsed.Count == 0)
            {
                _batchPreviewLabel.Text = "支持 1、xxx;2、xxx 或换行自动分割";
                _batchAddBtn.Content = "一键分割添加";
                _batchAddBtn.IsEnabled = false;
            }
            else
            {
                _batchPreviewLabel.Text = string.Format("已识别 {0} 条待办目标", parsed.Count);
                _batchAddBtn.Content = string.Format("添加 {0} 条", parsed.Count);
                _batchAddBtn.IsEnabled = true;
            }
        }

        private void AddBatchTodos()
        {
            if (_activeGroup == null) return;
            List<string> parsed = TodoParser.ParseBatch(_batchInputBox.Text);
            if (parsed.Count == 0)
            {
                return;
            }

            foreach (string text in parsed)
            {
                _activeGroup.Items.Add(new TodoItem(text));
            }

            _activeGroup.RefreshSummary();
            _batchInputBox.Clear();
            _dockController.ClearTypingGrace();
            UpdateBatchPreview();
            UpdateStats();
            SaveState();
        }

        private void OnItemToggled(TodoItem item)
        {
            if (item == null || _activeGroup == null) return;

            // Toggling a parent checks/unchecks all of its sub-branches.
            if (item.HasSubItems)
            {
                item.PropagateCompletionToChildren();
            }

            // Toggling a child updates parent progress & completion automatically.
            SyncParentChain(_activeGroup.Items, item);

            _activeGroup.RefreshSummary();
            UpdateStats();
            SaveState();
        }

        private static TodoItem FindParentItem(IEnumerable<TodoItem> list, TodoItem target)
        {
            if (list == null || target == null) return null;
            foreach (var item in list)
            {
                if (item.SubItems == null) continue;
                if (item.SubItems.Contains(target)) return item;
                var nested = FindParentItem(item.SubItems, target);
                if (nested != null) return nested;
            }
            return null;
        }

        private static void SyncParentChain(ObservableCollection<TodoItem> rootItems, TodoItem changedItem)
        {
            var current = changedItem;
            while (current != null)
            {
                var parent = FindParentItem(rootItems, current);
                if (parent == null) break;
                parent.SyncCompletionFromChildren();
                current = parent;
            }
        }

        private static TodoItem GetTodoItemFromMenuSender(object sender)
        {
            var menuItem = sender as MenuItem;
            var ctxMenu = menuItem != null ? menuItem.Parent as ContextMenu : null;
            var target = ctxMenu != null ? ctxMenu.PlacementTarget as FrameworkElement : null;
            return target != null ? target.DataContext as TodoItem : null;
        }

        private void BeginAddSubItem(TodoItem parent)
        {
            if (parent == null || _activeGroup == null) return;
            CommitAllPendingEdits(exceptSubHost: parent);
            parent.IsExpanded = true;
            parent.SubItemDraft = string.Empty;
            parent.IsAddingSubItem = true;
            if (_dockController != null)
            {
                _dockController.NotifyUserTyping();
            }
        }

        private void CommitAddSubItems(TodoItem parent, bool closeAfter)
        {
            if (parent == null || _activeGroup == null) return;
            List<string> parsed = TodoParser.ParseBatch(parent.SubItemDraft);
            if (parsed.Count == 0)
            {
                if (closeAfter)
                {
                    CancelAddSubItem(parent);
                }
                return;
            }

            foreach (string text in parsed)
            {
                parent.SubItems.Add(new TodoItem(text));
            }

            parent.SubItemDraft = string.Empty;
            parent.IsExpanded = true;
            parent.SyncCompletionFromChildren();
            SyncParentChain(_activeGroup.Items, parent);

            if (closeAfter)
            {
                parent.IsAddingSubItem = false;
                if (_dockController != null) _dockController.ClearTypingGrace();
            }

            _activeGroup.RefreshSummary();
            UpdateStats();
            SaveState();
        }

        private void CancelAddSubItem(TodoItem parent)
        {
            if (parent == null || !parent.IsAddingSubItem) return;
            parent.SubItemDraft = string.Empty;
            parent.IsAddingSubItem = false;
            if (_dockController != null)
            {
                _dockController.ClearTypingGrace();
            }
        }

        private void BeginItemEdit(TodoItem item)
        {
            if (item == null || _activeGroup == null) return;
            CommitAllPendingEdits(exceptItem: item);
            item.EditDraft = item.Text;
            item.IsEditing = true;
            if (_dockController != null)
            {
                _dockController.NotifyUserTyping();
            }
        }

        private void CommitItemEdit(TodoItem item)
        {
            if (item == null || !item.IsEditing) return;

            string updated = TodoParser.ParseSingle(item.EditDraft);
            if (!string.IsNullOrEmpty(updated))
            {
                item.Text = updated;
            }
            else
            {
                item.EditDraft = item.Text;
            }

            item.IsEditing = false;
            if (_dockController != null)
            {
                _dockController.ClearTypingGrace();
            }
            if (_activeGroup != null)
            {
                _activeGroup.RefreshSummary();
            }
            SaveState();
        }

        private void CancelItemEdit(TodoItem item)
        {
            if (item == null || !item.IsEditing) return;
            item.EditDraft = item.Text;
            item.IsEditing = false;
            if (_dockController != null)
            {
                _dockController.ClearTypingGrace();
            }
        }

        private void CommitAllPendingEdits(TodoItem exceptItem = null, TodoItem exceptSubHost = null)
        {
            if (_activeGroup == null || _activeGroup.Items == null) return;
            CommitPendingInList(_activeGroup.Items, exceptItem, exceptSubHost);
        }

        private void CommitPendingInList(IEnumerable<TodoItem> items, TodoItem exceptItem, TodoItem exceptSubHost)
        {
            if (items == null) return;
            foreach (var existing in items)
            {
                if (existing != exceptItem && existing.IsEditing)
                {
                    CommitItemEdit(existing);
                }
                if (existing != exceptSubHost && existing.IsAddingSubItem)
                {
                    if (!string.IsNullOrWhiteSpace(existing.SubItemDraft))
                    {
                        CommitAddSubItems(existing, closeAfter: true);
                    }
                    else
                    {
                        CancelAddSubItem(existing);
                    }
                }
                if (existing.SubItems != null && existing.SubItems.Count > 0)
                {
                    CommitPendingInList(existing.SubItems, exceptItem, exceptSubHost);
                }
            }
        }

        private void DeleteTodoItem(TodoItem item)
        {
            if (item == null || _activeGroup == null) return;
            if (!_activeGroup.Items.Remove(item))
            {
                var parent = FindParentItem(_activeGroup.Items, item);
                if (parent != null)
                {
                    parent.SubItems.Remove(item);
                    parent.SyncCompletionFromChildren();
                    SyncParentChain(_activeGroup.Items, parent);
                }
            }
            _activeGroup.RefreshSummary();
            UpdateStats();
            SaveState();
        }

        private void ClearCompletedTodos()
        {
            if (_activeGroup == null) return;
            for (int i = _activeGroup.Items.Count - 1; i >= 0; i--)
            {
                if (_activeGroup.Items[i].IsCompleted)
                {
                    _activeGroup.Items.RemoveAt(i);
                }
            }
            _activeGroup.RefreshSummary();
            UpdateStats();
            SaveState();
        }

        private void UpdateStats()
        {
            int total = _activeGroup != null ? _activeGroup.TotalCount : 0;
            int completed = _activeGroup != null ? _activeGroup.CompletedCount : 0;

            _titleBadge.Text = string.Format("{0}/{1}", completed, total);
            _emptyStateText.Visibility = total == 0 ? Visibility.Visible : Visibility.Collapsed;

            if (_isHistoryView)
            {
                _footerSummaryText.Text = string.Format("共 {0} 个分组记录", _groups.Count);
                _clearCompletedBtn.Visibility = Visibility.Collapsed;
            }
            else
            {
                _footerSummaryText.Text = string.Format("共 {0} 项 · 已完成 {1} 项", total, completed);
                _clearCompletedBtn.Visibility = completed > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private static Style CreateBoolVisibilityStyle(
            Type targetType,
            string propertyPath,
            bool triggerValue,
            Visibility defaultVisibility,
            Visibility triggeredVisibility)
        {
            var style = new Style(targetType);
            style.Setters.Add(new Setter(UIElement.VisibilityProperty, defaultVisibility));
            style.Triggers.Add(CreateBoolVisibilityTrigger(propertyPath, triggerValue, triggeredVisibility));
            return style;
        }

        private static DataTrigger CreateBoolVisibilityTrigger(string propertyPath, bool triggerValue, Visibility visibility)
        {
            var trigger = new DataTrigger
            {
                Binding = new Binding(propertyPath),
                Value = triggerValue
            };
            trigger.Setters.Add(new Setter(UIElement.VisibilityProperty, visibility));
            return trigger;
        }

        private static SolidColorBrush BrushFromHex(string hex)
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        public static readonly DependencyProperty AutoFocusOnVisibleProperty =
            DependencyProperty.RegisterAttached(
                "AutoFocusOnVisible",
                typeof(bool),
                typeof(MainWindow),
                new PropertyMetadata(false, OnAutoFocusOnVisibleChanged));

        private static void OnAutoFocusOnVisibleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var tb = d as TextBox;
            if (tb != null && (bool)e.NewValue)
            {
                tb.IsVisibleChanged += (s, args) =>
                {
                    if (tb.IsVisible)
                    {
                        tb.Dispatcher.BeginInvoke(new Action(() =>
                        {
                            tb.Focus();
                            tb.SelectAll();
                        }), DispatcherPriority.Input);
                    }
                };
            }
        }

        private class EmptyStringToVisibilityConverter : IValueConverter
        {
            public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            {
                var str = value as string;
                return string.IsNullOrEmpty(str) ? Visibility.Visible : Visibility.Collapsed;
            }

            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            {
                throw new NotSupportedException();
            }
        }
    }
}
