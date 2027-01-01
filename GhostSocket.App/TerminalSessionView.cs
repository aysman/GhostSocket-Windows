using System;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using GhostSocket.App.Services;
using GhostSocket.Core;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using RichTextBox = System.Windows.Controls.RichTextBox;

namespace GhostSocket.App.Controls;

public sealed partial class TerminalSessionView : Grid, IDisposable
{
    [GeneratedRegex(@"\x1B\[[0-9;?]*[ -/]*[@-~]|\x1B\][^\x07\x1B]*(?:\x07|\x1B\\)|\x1B[@-Z\\-_]")]
    private static partial Regex AnsiEscapeRegex();

    private static readonly Brush BgBrush = new SolidColorBrush(Color.FromRgb(16, 19, 26));
    private static readonly Brush DefaultFg = new SolidColorBrush(Color.FromRgb(226, 232, 240));
    private static readonly Brush IpBrush = new SolidColorBrush(Color.FromRgb(56, 189, 248));
    private static readonly Brush IfaceBrush = new SolidColorBrush(Color.FromRgb(192, 132, 252));
    private static readonly Brush UpBrush = new SolidColorBrush(Color.FromRgb(74, 222, 128));
    private static readonly Brush DownBrush = new SolidColorBrush(Color.FromRgb(248, 113, 113));
    private static readonly Brush WarnBrush = new SolidColorBrush(Color.FromRgb(251, 191, 36));

    private readonly ITerminalTransport _transport;
    private readonly RichTextBox _terminalBox;
    private readonly Paragraph _paragraph;
    private readonly StringBuilder _currentLine = new();
    private readonly object _pendingLock = new();
    private readonly StringBuilder _pendingInput = new();
    private readonly DispatcherTimer _flushTimer;
    private int _currentLineInlineStartIndex;
    private bool _started;

    public TerminalSessionView(ITerminalTransport transport)
    {
        _transport = transport;
        Background = BgBrush;
        Focusable = true;

        _paragraph = new Paragraph
        {
            Margin = new Thickness(0),
            LineHeight = 19
        };

        _terminalBox = new RichTextBox(new FlowDocument(_paragraph))
        {
            Background = BgBrush,
            Foreground = DefaultFg,
            BorderThickness = new Thickness(0),
            FontFamily = new FontFamily("Cascadia Code, Consolas, Courier New"),
            FontSize = 13.5,
            IsReadOnly = true,
            IsReadOnlyCaretVisible = true,
            IsUndoEnabled = false,
            Focusable = true,
            IsTabStop = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(12, 10, 12, 10),
            CaretBrush = Brushes.LightGray
        };

                RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(_searchBar, 0);
        Children.Add(_searchBar);
        Grid.SetRow(_terminalBox, 1);
        Children.Add(_terminalBox);
        _terminalBox.IsInactiveSelectionHighlightEnabled = true;
        BuildSearchBar();

        _flushTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(33)
        };
        _flushTimer.Tick += (_, _) => FlushPendingOutput();
        _flushTimer.Start();

        PreviewMouseDown += (_, _) => FocusTerminal();
        _terminalBox.PreviewMouseDown += (_, _) => _terminalBox.Focus();
        _terminalBox.PreviewKeyDown += OnTerminalPreviewKeyDown;
        _terminalBox.PreviewTextInput += OnTerminalPreviewTextInput;
        _terminalBox.SizeChanged += OnTerminalSizeChanged;

        _transport.DataReceived += OnTransportDataReceived;
        _transport.Disconnected += OnTransportDisconnected;

        Loaded += async (_, _) =>
        {
            FocusTerminal();
            if (_started) return;
            _started = true;
            try
            {
                await _transport.ConnectAsync();
                UpdateTerminalDimensions();
                FocusTerminal();
            }
            catch (Exception ex)
            {
                EnqueueOutput($"\r\n[Connection error] {ex.Message}\r\n");
            }
        };
    }

    public void FocusTerminal()
    {
        Focus();
        _terminalBox.Focus();
        _terminalBox.CaretPosition = _terminalBox.Document.ContentEnd;
        Keyboard.Focus(_terminalBox);
    }

    private void OnTransportDataReceived(string rawChunk)
    {
        EnqueueOutput(rawChunk);
    }

    private void OnTransportDisconnected(string reason)
    {
        EnqueueOutput($"\n[Disconnected: {reason}]\n");
    }

    private void EnqueueOutput(string rawChunk)
    {
        if (string.IsNullOrEmpty(rawChunk)) return;
        lock (_pendingLock)
        {
            _pendingInput.Append(rawChunk);
            WriteToSessionLog(rawChunk);
        }
    }

    private void FlushPendingOutput()
    {
        string chunk;
        lock (_pendingLock)
        {
            if (_pendingInput.Length == 0) return;
            chunk = _pendingInput.ToString();
            _pendingInput.Clear();
        }

        string clean = AnsiEscapeRegex().Replace(chunk, "");
        ProcessText(clean);
        TrimBufferIfNeeded();
        _terminalBox.ScrollToEnd();
        if (_terminalBox.IsKeyboardFocused)
            _terminalBox.CaretPosition = _terminalBox.Document.ContentEnd;
    }

    private void ProcessText(string text)
    {
        if (string.IsNullOrEmpty(text)) return;

        bool lineDirty = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n')
                {
                    CommitCurrentLine(addLineBreak: true);
                    lineDirty = false;
                    i++;
                }
                else
                {
                    // Ignoruj samotne \r z urzadzen sieciowych (np. Cisco ISE / FTD), zeby nie kasowalo bufora linii
                    lineDirty = true;
                }
            }
            else if (c == '\n')
            {
                CommitCurrentLine(addLineBreak: true);
                lineDirty = false;
            }
            else if (c == '\b' || c == '\x7F')
            {
                if (_currentLine.Length > 0)
                {
                    _currentLine.Length--;
                    lineDirty = true;
                }
            }
            else if (c == '\a')
            {
                // BEL - ignore
            }
            else
            {
                _currentLine.Append(c);
                lineDirty = true;
            }
        }

        if (lineDirty)
            RenderCurrentLine();
    }

    private void CommitCurrentLine(bool addLineBreak)
    {
        RenderCurrentLine();
        if (addLineBreak)
            _paragraph.Inlines.Add(new LineBreak());
        _currentLine.Clear();
        _currentLineInlineStartIndex = _paragraph.Inlines.Count;
    }

    private void RenderCurrentLine()
    {
        var inlines = _paragraph.Inlines;
        while (inlines.Count > _currentLineInlineStartIndex && inlines.LastInline is not null)
        {
            inlines.Remove(inlines.LastInline);
        }

        string line = _currentLine.ToString();
        if (string.IsNullOrEmpty(line)) return;

        var spans = NetworkSyntaxHighlighter.AnalyzeLine(line);
        if (spans.Count == 0)
        {
            inlines.Add(new Run(line) { Foreground = DefaultFg });
            return;
        }

        int cursor = 0;
        foreach (var span in spans)
        {
            if (span.Start < cursor) continue;
            if (span.Start > cursor)
                inlines.Add(new Run(line[cursor..span.Start]) { Foreground = DefaultFg });

            string token = line.Substring(span.Start, Math.Min(span.Length, line.Length - span.Start));
            var run = new Run(token)
            {
                Foreground = span.Kind switch
                {
                    HighlightTokenKind.IpAddress => IpBrush,
                    HighlightTokenKind.InterfaceName => IfaceBrush,
                    HighlightTokenKind.StateUp => UpBrush,
                    HighlightTokenKind.StateDown => DownBrush,
                    HighlightTokenKind.StateWarning => WarnBrush,
                    _ => DefaultFg
                },
                FontWeight = span.Kind is HighlightTokenKind.StateDown or HighlightTokenKind.StateUp
                    ? FontWeights.SemiBold
                    : FontWeights.Normal
            };
            inlines.Add(run);
            cursor = span.Start + token.Length;
        }

        if (cursor < line.Length)
            inlines.Add(new Run(line[cursor..]) { Foreground = DefaultFg });
    }

    private void TrimBufferIfNeeded()
    {
        if (_paragraph.Inlines.Count <= 3500) return;

        int toRemove = Math.Min(_paragraph.Inlines.Count - 2500, _currentLineInlineStartIndex);
        for (int i = 0; i < toRemove; i++)
        {
            if (_paragraph.Inlines.FirstInline is null) break;
            _paragraph.Inlines.Remove(_paragraph.Inlines.FirstInline);
        }
        _currentLineInlineStartIndex = Math.Max(0, _currentLineInlineStartIndex - toRemove);
    }

    private void OnTerminalPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (!_terminalBox.IsKeyboardFocused)
            _terminalBox.Focus();
        if (!string.IsNullOrEmpty(e.Text))
        {
            _transport.SendText(e.Text); UserInputSent?.Invoke(e.Text);
            e.Handled = true;
        }
    }

    private void OnTerminalPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            ToggleSearchBar();
            e.Handled = true;
            return;
        }
        if ((e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control) ||
            (e.Key == Key.Insert && Keyboard.Modifiers == ModifierKeys.Shift))
        {
            if (System.Windows.Clipboard.ContainsText())
                { var pasteTxt = System.Windows.Clipboard.GetText(); _transport.SendText(pasteTxt); UserInputSent?.Invoke(pasteTxt); }
            e.Handled = true;
            return;
        }

        if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (!_terminalBox.Selection.IsEmpty)
                System.Windows.Clipboard.SetText(_terminalBox.Selection.Text);
            else
                _transport.SendRaw([0x03]);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.D && Keyboard.Modifiers == ModifierKeys.Control)
        {
            _transport.SendRaw([0x04]);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.L && Keyboard.Modifiers == ModifierKeys.Control)
        {
            _transport.SendRaw([0x0C]);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.U && Keyboard.Modifiers == ModifierKeys.Control)
        {
            _transport.SendRaw([0x15]);
            e.Handled = true;
            return;
        }

        string? seq = e.Key switch
        {
            Key.Enter => "\r",
            Key.Space => " ",
            Key.Back => "\x7F",
            Key.Tab => "\t",
            Key.Escape => "\x1B",
            Key.Up => "\x1B[A",
            Key.Down => "\x1B[B",
            Key.Right => "\x1B[C",
            Key.Left => "\x1B[D",
            Key.Home => "\x1B[H",
            Key.End => "\x1B[F",
            Key.Delete => "\x1B[3~",
            Key.PageUp => "\x1B[5~",
            Key.PageDown => "\x1B[6~",
            _ => null
        };

        if (seq is not null)
        {
            _transport.SendText(seq); UserInputSent?.Invoke(seq);
            e.Handled = true;
        }
    }

    private void OnTerminalSizeChanged(object sender, SizeChangedEventArgs e) => UpdateTerminalDimensions();

    private void UpdateTerminalDimensions()
    {
        int cols = Math.Max(40, (int)((ActualWidth - 24) / 8.1));
        int rows = Math.Max(12, (int)((ActualHeight - 20) / 19.0));
        _transport.Resize(cols, rows);
    }

    public void Dispose()
    {
        _flushTimer.Stop();
        _transport.Dispose();
    }

    public event Action<string>? UserInputSent;

    public void SendRawText(string text)
    {
        if (string.IsNullOrEmpty(text))
            return;
        try
        {
            _transport.SendText(text);
        }
        catch { }
    }

    // --- Search Bar (Ctrl+F) ---
    private readonly Border _searchBar = new()
    {
        Visibility = Visibility.Collapsed,
        Background = new SolidColorBrush(Color.FromRgb(0x1D, 0x20, 0x28)),
        BorderBrush = new SolidColorBrush(Color.FromRgb(0x2A, 0x30, 0x3D)),
        BorderThickness = new Thickness(0, 0, 0, 1),
        Padding = new Thickness(8, 5, 8, 5)
    };
    private readonly System.Windows.Controls.TextBox _searchBox = new()
    {
        Width = 220,
        FontSize = 12,
        Margin = new Thickness(6, 0, 6, 0),
        VerticalContentAlignment = VerticalAlignment.Center
    };
    private readonly System.Windows.Controls.CheckBox _caseCheck = new()
    {
        FontSize = 11.5,
        Foreground = new SolidColorBrush(Color.FromRgb(0xCB, 0xD5, 0xE1)),
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(4, 0, 8, 0)
    };
    private readonly TextBlock _matchLabel = new()
    {
        FontSize = 11.5,
        FontFamily = new FontFamily("Consolas"),
        Foreground = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8)),
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(4, 0, 8, 0)
    };
    private readonly List<(TextPointer Start, TextPointer End)> _matches = new();
    private int _currentMatchIdx = -1;

    private void BuildSearchBar()
    {
        var sp = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        sp.Children.Add(new TextBlock { Text = "🔍", VerticalAlignment = VerticalAlignment.Center, FontSize = 12 });
        _searchBox.ToolTip = L10n.T("Find_Placeholder");
        _searchBox.TextChanged += (_, _) => RunBufferSearch();
        _searchBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                bool forward = (Keyboard.Modifiers & ModifierKeys.Shift) == 0;
                if (_matches.Count == 0) RunBufferSearch();
                else StepMatch(forward);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                ToggleSearchBar(false);
                e.Handled = true;
            }
        };
        sp.Children.Add(_searchBox);

        var findBtn = new System.Windows.Controls.Button { Content = L10n.T("Find_Button"), Padding = new Thickness(8, 2, 8, 2), FontSize = 11.5, Margin = new Thickness(0, 0, 6, 0) };
        findBtn.Click += (_, _) =>
        {
            if (_matches.Count == 0) RunBufferSearch();
            else StepMatch(true);
        };
        sp.Children.Add(findBtn);

        _caseCheck.Content = L10n.T("Find_CaseSensitive");
        _caseCheck.Checked += (_, _) => RunBufferSearch();
        _caseCheck.Unchecked += (_, _) => RunBufferSearch();
        sp.Children.Add(_caseCheck);

        sp.Children.Add(_matchLabel);

        var prevBtn = new System.Windows.Controls.Button { Content = "▲", Padding = new Thickness(5, 1, 5, 1), FontSize = 10, Margin = new Thickness(0, 0, 3, 0) };
        prevBtn.Click += (_, _) => { if (_matches.Count == 0) RunBufferSearch(); else StepMatch(false); };
        sp.Children.Add(prevBtn);

        var nextBtn = new System.Windows.Controls.Button { Content = "▼", Padding = new Thickness(5, 1, 5, 1), FontSize = 10, Margin = new Thickness(0, 0, 8, 0) };
        nextBtn.Click += (_, _) => { if (_matches.Count == 0) RunBufferSearch(); else StepMatch(true); };
        sp.Children.Add(nextBtn);

        var closeBtn = new System.Windows.Controls.Button { Content = "✕", Padding = new Thickness(6, 1, 6, 1), FontSize = 11, ToolTip = L10n.T("Find_Close"), Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
        closeBtn.Click += (_, _) => ToggleSearchBar(false);
        sp.Children.Add(closeBtn);

        _searchBar.Child = sp;
    }

    public void ToggleSearchBar(bool? forceState = null)
    {
        bool show = forceState ?? (_searchBar.Visibility != Visibility.Visible);
        _searchBar.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show)
        {
            Dispatcher.BeginInvoke(() => { _searchBox.Focus(); _searchBox.SelectAll(); if (!string.IsNullOrEmpty(_searchBox.Text)) RunBufferSearch(); });
        }
        else
        {
            _matches.Clear();
            _currentMatchIdx = -1;
            _matchLabel.Text = "";
            FocusTerminal();
        }
    }

    private void RunBufferSearch()
    {
        _matches.Clear();
        _currentMatchIdx = -1;
        string q = _searchBox.Text;
        if (string.IsNullOrEmpty(q))
        {
            _matchLabel.Text = "";
            return;
        }

        var cmp = _caseCheck.IsChecked == true ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var nav = _terminalBox.Document.ContentStart;
        while (nav is not null)
        {
            if (nav.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.Text)
            {
                string run = nav.GetTextInRun(LogicalDirection.Forward);
                int idx = 0;
                while ((idx = run.IndexOf(q, idx, cmp)) >= 0)
                {
                    var s = nav.GetPositionAtOffset(idx);
                    var e = nav.GetPositionAtOffset(idx + q.Length);
                    if (s is not null && e is not null)
                        _matches.Add((s, e));
                    idx += Math.Max(1, q.Length);
                }
            }
            nav = nav.GetNextContextPosition(LogicalDirection.Forward);
        }

        if (_matches.Count == 0)
        {
            _matchLabel.Text = L10n.T("Find_NoMatches");
            return;
        }

        _currentMatchIdx = 0;
        SelectMatch(_currentMatchIdx);
    }

    private void StepMatch(bool forward)
    {
        if (_matches.Count == 0) return;
        _currentMatchIdx = forward
            ? (_currentMatchIdx + 1) % _matches.Count
            : (_currentMatchIdx - 1 + _matches.Count) % _matches.Count;
        SelectMatch(_currentMatchIdx);
    }

    private void SelectMatch(int idx)
    {
        var (start, end) = _matches[idx];
        _matchLabel.Text = $"{idx + 1}/{_matches.Count}";
        _terminalBox.Selection.Select(start, end);
        var rect = start.GetCharacterRect(LogicalDirection.Forward);
        if (!rect.IsEmpty)
            _terminalBox.ScrollToVerticalOffset(_terminalBox.VerticalOffset + rect.Top - (_terminalBox.ViewportHeight / 2));
        (start.Parent as FrameworkContentElement)?.BringIntoView();
    }

    // --- Session Log Recording ---
    private readonly object _logLock = new();
    private System.IO.StreamWriter? _logWriter;
    private bool _logTimestamps = true;
    private bool _logMaskSecrets = true;

    public bool IsSessionLogging => _logWriter is not null;
    public string? ActiveSessionLogPath { get; private set; }

    public void StartSessionLog(string path, bool includeTimestamps, bool maskSecrets)
    {
        lock (_logLock)
        {
            StopSessionLog();
            _logTimestamps = includeTimestamps;
            _logMaskSecrets = maskSecrets;
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            _logWriter = new System.IO.StreamWriter(path, append: true, System.Text.Encoding.UTF8) { AutoFlush = true };
            ActiveSessionLogPath = path;
        }
    }

    public void SetSessionLogOptions(bool includeTimestamps, bool maskSecrets)
    {
        lock (_logLock)
        {
            _logTimestamps = includeTimestamps;
            _logMaskSecrets = maskSecrets;
        }
    }

    public void StopSessionLog()
    {
        lock (_logLock)
        {
            _logWriter?.Dispose();
            _logWriter = null;
        }
    }

    private void WriteToSessionLog(string rawChunk)
    {
        lock (_logLock)
        {
            if (_logWriter is null || string.IsNullOrEmpty(rawChunk)) return;
            string line = rawChunk;
            if (_logMaskSecrets && (line.Contains("password", StringComparison.OrdinalIgnoreCase) || line.Contains("secret", StringComparison.OrdinalIgnoreCase)))
                line = "[MASKED]\n";
            if (_logTimestamps)
                line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {line}";
            _logWriter.Write(line);
        }
    }

    public void ResetAfterMultiExec()
    {
        IsEnabled = true;
        Visibility = Visibility.Visible;
        Focusable = true;
        _terminalBox.IsEnabled = true;
        _terminalBox.IsReadOnly = true;
        _terminalBox.Focusable = true;
        _terminalBox.Visibility = Visibility.Visible;
        InvalidateMeasure();
        InvalidateArrange();
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(FocusTerminal));
    }
}