using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CheckBox = System.Windows.Controls.CheckBox;
using Button = System.Windows.Controls.Button;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Orientation = System.Windows.Controls.Orientation;
using Panel = System.Windows.Controls.Panel;
using GhostSocket.App;
using GhostSocket.App.Controls;

namespace GhostSocket.App;

public enum MultiExecLayout
{
    TwoSideBySide,
    TwoStacked,
    ThreeTwoTopOneBottom,
    ThreeOneTopTwoBottom,
    ThreeOneLeftTwoRight,
    ThreeTwoLeftOneRight,
    FourGrid2x2,
    FourColumns,
    FourRows
}

public sealed class MultiExecSessionItem
{
    public TabItem Tab { get; init; } = null!;
    public TerminalSessionView View { get; init; } = null!;
    public string Title { get; init; } = "";
    public string Host { get; init; } = "";
    public CheckBox Check { get; set; } = null!;
}

public sealed class MultiExecPickerWindow : Window
{
    private readonly List<MultiExecSessionItem> _items;
    private readonly List<MultiExecSessionItem> _selected = new();
    private readonly TextBlock _countText;
    private readonly StackPanel _layoutPanel;
    private readonly StackPanel _slotsPanel;
    private readonly Button _startBtn;
    public MultiExecLayout SelectedLayout { get; private set; } = MultiExecLayout.TwoSideBySide;
    public List<MultiExecSessionItem> ResultSessions { get; private set; } = new();
    public bool RequestExit { get; private set; }

    public MultiExecPickerWindow(Window owner, List<MultiExecSessionItem> eligible, List<TerminalSessionView> preselected, MultiExecLayout currentLayout, bool isActive)
    {
        Owner = owner;
        Title = "MultiExec";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(0x18, 0x1B, 0x22));
        Foreground = new SolidColorBrush(Color.FromRgb(0xE2, 0xE8, 0xF0));
        ResizeMode = ResizeMode.NoResize;

        _items = eligible;
        SelectedLayout = currentLayout;

        foreach (var v in preselected)
        {
            var match = _items.FirstOrDefault(i => i.View == v);
            if (match != null && _selected.Count < 4)
                _selected.Add(match);
        }

        var root = new StackPanel { Margin = new Thickness(16) };

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        _countText = new TextBlock { Text = $"{_selected.Count} / 4", Foreground = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(_countText, Dock.Right);
        header.Children.Add(_countText);
        header.Children.Add(new TextBlock { Text = "MultiExec — Select 2 to 4 open SSH/Telnet sessions", FontWeight = FontWeights.SemiBold, FontSize = 14 });
        root.Children.Add(header);

        var listPanel = new StackPanel();
        if (_items.Count == 0)
        {
            listPanel.Children.Add(new TextBlock { Text = "No open SSH or Telnet sessions.", Foreground = Brushes.Gray, Margin = new Thickness(0, 16, 0, 16) });
        }
        else
        {
            foreach (var item in _items)
            {
                var cb = new CheckBox
                {
                    Content = $"{item.Title}  ({item.Host})",
                    Foreground = Foreground,
                    IsChecked = _selected.Contains(item),
                    Margin = new Thickness(0, 4, 0, 4)
                };
                item.Check = cb;
                cb.Checked += (_, _) =>
                {
                    if (_selected.Count >= 4 && !_selected.Contains(item)) { cb.IsChecked = false; return; }
                    if (!_selected.Contains(item)) _selected.Add(item);
                    UpdateUi();
                };
                cb.Unchecked += (_, _) =>
                {
                    _selected.Remove(item);
                    UpdateUi();
                };
                listPanel.Children.Add(cb);
            }
        }
        root.Children.Add(new ScrollViewer { Content = listPanel, MaxHeight = 190, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        root.Children.Add(new TextBlock { Text = "Layout", Foreground = Brushes.Gray, FontSize = 12, Margin = new Thickness(0, 12, 0, 6) });
        _layoutPanel = new StackPanel { Orientation = Orientation.Horizontal };
        root.Children.Add(_layoutPanel);
        root.Children.Add(new TextBlock { Text = "Slot assignment", Foreground = Brushes.Gray, FontSize = 12, Margin = new Thickness(0, 12, 0, 6) });
        _slotsPanel = new StackPanel();
        root.Children.Add(_slotsPanel);

        var footer = new DockPanel { Margin = new Thickness(0, 16, 0, 0) };
        if (isActive)
        {
            var exitBtn = new Button { Content = "Exit MultiExec", Padding = new Thickness(12, 6, 12, 6), Background = new SolidColorBrush(Color.FromRgb(0x7F, 0x1D, 0x1D)), Foreground = Brushes.White, BorderThickness = new Thickness(0) };
            exitBtn.Click += (_, _) => { RequestExit = true; DialogResult = false; Close(); };
            DockPanel.SetDock(exitBtn, Dock.Left);
            footer.Children.Add(exitBtn);
        }

        var btnStack = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right };
        var cancelBtn = new Button { Content = "Cancel", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 0) };
        cancelBtn.Click += (_, _) => { DialogResult = false; Close(); };
        _startBtn = new Button { Content = "Start MultiExec", Padding = new Thickness(14, 6, 14, 6), Background = new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB)), Foreground = Brushes.White, BorderThickness = new Thickness(0) };
        _startBtn.Click += (_, _) =>
        {
            ResultSessions = _selected.ToList();
            DialogResult = true;
            Close();
        };
        btnStack.Children.Add(cancelBtn);
        btnStack.Children.Add(_startBtn);
        footer.Children.Add(btnStack);
        root.Children.Add(footer);

        Content = root;
        UpdateUi();
    }

    public static MultiExecLayout[] OptionsFor(int count) => count switch
    {
        2 => new[] { MultiExecLayout.TwoSideBySide, MultiExecLayout.TwoStacked },
        3 => new[] { MultiExecLayout.ThreeTwoTopOneBottom, MultiExecLayout.ThreeOneTopTwoBottom, MultiExecLayout.ThreeOneLeftTwoRight, MultiExecLayout.ThreeTwoLeftOneRight },
        4 => new[] { MultiExecLayout.FourGrid2x2, MultiExecLayout.FourColumns, MultiExecLayout.FourRows },
        _ => Array.Empty<MultiExecLayout>()
    };

    public static string LabelFor(MultiExecLayout l) => l switch
    {
        MultiExecLayout.TwoSideBySide => "1×2",
        MultiExecLayout.TwoStacked => "2×1",
        MultiExecLayout.ThreeTwoTopOneBottom => "2 + 1",
        MultiExecLayout.ThreeOneTopTwoBottom => "1 + 2",
        MultiExecLayout.ThreeOneLeftTwoRight => "1 | 2",
        MultiExecLayout.ThreeTwoLeftOneRight => "2 | 1",
        MultiExecLayout.FourGrid2x2 => "2×2",
        MultiExecLayout.FourColumns => "1×4",
        MultiExecLayout.FourRows => "4×1",
        _ => "2×2"
    };

    private void UpdateUi()
    {
        _countText.Text = $"{_selected.Count} / 4";
        _startBtn.IsEnabled = _selected.Count >= 2;
        foreach (var item in _items)
            if (item.Check != null)
                item.Check.IsEnabled = _selected.Contains(item) || _selected.Count < 4;

        _layoutPanel.Children.Clear();
        var opts = OptionsFor(_selected.Count);
        if (opts.Length > 0 && !opts.Contains(SelectedLayout))
            SelectedLayout = opts[0];

        
        _slotsPanel.Children.Clear();
        if (_selected.Count >= 2)
        {
            for (int i = 0; i < _selected.Count; i++)
            {
                int slotIdx = i;
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                var lbl = new TextBlock
                {
                    Text = $"Slot {slotIdx + 1}",
                    Width = 54,
                    Foreground = Brushes.Gray,
                    VerticalAlignment = VerticalAlignment.Center
                };
                DockPanel.SetDock(lbl, Dock.Left);
                row.Children.Add(lbl);

                var combo = new System.Windows.Controls.ComboBox
                {
                    SelectedIndex = slotIdx,
                    Background = new SolidColorBrush(Color.FromRgb(0x26, 0x2A, 0x34)),
                    Foreground = Brushes.White
                };
                foreach (var s in _selected)
                    combo.Items.Add(s.Title);

                combo.SelectionChanged += (_, _) =>
                {
                    int otherIdx = combo.SelectedIndex;
                    if (otherIdx < 0 || otherIdx == slotIdx || otherIdx >= _selected.Count) return;
                    (_selected[slotIdx], _selected[otherIdx]) = (_selected[otherIdx], _selected[slotIdx]);
                    UpdateUi();
                };
                row.Children.Add(combo);
                _slotsPanel.Children.Add(row);
            }
        }
        foreach (var opt in opts)
        {
            var isSel = opt == SelectedLayout;
            var btn = new Button
            {
                Content = new StackPanel { Children = { BuildLayoutIcon(opt, isSel), new TextBlock { Text = LabelFor(opt), HorizontalAlignment = System.Windows.HorizontalAlignment.Center, FontSize = 10, Margin = new Thickness(0, 2, 0, 0) } } },
                Margin = new Thickness(0, 0, 8, 0),
                Padding = new Thickness(12, 6, 12, 6),
                Background = isSel ? new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB)) : new SolidColorBrush(Color.FromRgb(0x26, 0x2A, 0x34)),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0)
            };
            var captured = opt;
            btn.Click += (_, _) => { SelectedLayout = captured; UpdateUi(); };
            _layoutPanel.Children.Add(btn);
        }
    }

    private static FrameworkElement BuildLayoutIcon(MultiExecLayout layout, bool isSelected)
    {
        var fill = isSelected
            ? new SolidColorBrush(Color.FromArgb(0x66, 0x3B, 0x82, 0xF6))
            : new SolidColorBrush(Color.FromArgb(0x40, 0x94, 0xA3, 0xB8));
        var stroke = isSelected
            ? new SolidColorBrush(Color.FromRgb(0x3B, 0x82, 0xF6))
            : new SolidColorBrush(Color.FromRgb(0x64, 0x74, 0x8B));

        var g = new Grid { Width = 44, Height = 28 };
        void R(int rows) { for (int i = 0; i < rows; i++) g.RowDefinitions.Add(new RowDefinition()); }
        void C(int cols) { for (int i = 0; i < cols; i++) g.ColumnDefinitions.Add(new ColumnDefinition()); }
        void Box(int r, int c, int rs = 1, int cs = 1)
        {
            var b = new Border { Background = fill, BorderBrush = stroke, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(1.5), Margin = new Thickness(1) };
            Grid.SetRow(b, r); Grid.SetColumn(b, c); Grid.SetRowSpan(b, rs); Grid.SetColumnSpan(b, cs);
            g.Children.Add(b);
        }

        switch (layout)
        {
            case MultiExecLayout.TwoSideBySide: R(1); C(2); Box(0, 0); Box(0, 1); break;
            case MultiExecLayout.TwoStacked: R(2); C(1); Box(0, 0); Box(1, 0); break;
            case MultiExecLayout.ThreeTwoTopOneBottom: R(2); C(2); Box(0, 0); Box(0, 1); Box(1, 0, 1, 2); break;
            case MultiExecLayout.ThreeOneTopTwoBottom: R(2); C(2); Box(0, 0, 1, 2); Box(1, 0); Box(1, 1); break;
            case MultiExecLayout.ThreeOneLeftTwoRight: R(2); C(2); Box(0, 0, 2, 1); Box(0, 1); Box(1, 1); break;
            case MultiExecLayout.ThreeTwoLeftOneRight: R(2); C(2); Box(0, 0); Box(1, 0); Box(0, 1, 2, 1); break;
            case MultiExecLayout.FourColumns: R(1); C(4); Box(0, 0); Box(0, 1); Box(0, 2); Box(0, 3); break;
            case MultiExecLayout.FourRows: R(4); C(1); Box(0, 0); Box(1, 0); Box(2, 0); Box(3, 0); break;
            default: R(2); C(2); Box(0, 0); Box(0, 1); Box(1, 0); Box(1, 1); break;
        }
        return g;
    }
}