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

public sealed class TerminalSessionView : Grid, IDisposable
{
    private static readonly Regex AnsiEscapeRegex = new(@"\x1B\[[0-9;?]*[ -/]*[@-~]|\x1B\][^\x07\x1B]*(?:\x07|\x1B\\)|\x1B[@-Z\\-_]", RegexOptions.Compiled);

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

        Children.Add(_terminalBox);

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

        string clean = AnsiEscapeRegex.Replace(chunk, "");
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
            _transport.SendText(e.Text);
            e.Handled = true;
        }
    }

    private void OnTerminalPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if ((e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control) ||
            (e.Key == Key.Insert && Keyboard.Modifiers == ModifierKeys.Shift))
        {
            if (System.Windows.Clipboard.ContainsText())
                _transport.SendText(System.Windows.Clipboard.GetText());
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
            _transport.SendText(seq);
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
}