using System;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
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
    private static readonly Regex AnsiEscapeRegex = new(@"\x1B\[[0-9;?]*[ -/]*[@-~]|\x1B\][^\x07\x1B]*(?:\x07|\x1B\\)", RegexOptions.Compiled);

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
                AppendHighlightedText($"\r\n[Connection error] {ex.Message}\r\n");
            }
        };
    }

    public void FocusTerminal()
    {
        Focus();
        _terminalBox.Focus();
        Keyboard.Focus(_terminalBox);
    }

    private void OnTransportDataReceived(string rawChunk)
    {
        Dispatcher.BeginInvoke(() =>
        {
            string clean = AnsiEscapeRegex.Replace(rawChunk, "");
            if (clean.Contains('\b'))
            {
                foreach (char c in clean)
                {
                    if (c == '\b')
                    {
                        if (_paragraph.Inlines.LastInline is Run lastRun && lastRun.Text.Length > 0)
                            lastRun.Text = lastRun.Text[..^1];
                    }
                    else if (c != '\r')
                    {
                        AppendHighlightedText(c.ToString());
                    }
                }
            }
            else
            {
                AppendHighlightedText(clean.Replace("\r\n", "\n").Replace("\r", ""));
            }

            TrimBufferIfNeeded();
            _terminalBox.ScrollToEnd();
        });
    }

    private void OnTransportDisconnected(string reason)
    {
        Dispatcher.BeginInvoke(() =>
        {
            AppendHighlightedText($"\n[Disconnected: {reason}]\n");
            _terminalBox.ScrollToEnd();
        });
    }

    private void AppendHighlightedText(string text)
    {
        if (string.IsNullOrEmpty(text)) return;

        string[] lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0) _paragraph.Inlines.Add(new LineBreak());
            string line = lines[i];
            if (string.IsNullOrEmpty(line)) continue;

            var spans = NetworkSyntaxHighlighter.AnalyzeLine(line);
            if (spans.Count == 0)
            {
                _paragraph.Inlines.Add(new Run(line) { Foreground = DefaultFg });
                continue;
            }

            int cursor = 0;
            foreach (var span in spans)
            {
                if (span.Start < cursor) continue;
                if (span.Start > cursor)
                    _paragraph.Inlines.Add(new Run(line[cursor..span.Start]) { Foreground = DefaultFg });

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
                _paragraph.Inlines.Add(run);
                cursor = span.Start + token.Length;
            }

            if (cursor < line.Length)
                _paragraph.Inlines.Add(new Run(line[cursor..]) { Foreground = DefaultFg });
        }
    }

    private void TrimBufferIfNeeded()
    {
        while (_paragraph.Inlines.Count > 4500)
            _paragraph.Inlines.Remove(_paragraph.Inlines.FirstInline);
    }

    private void OnTerminalPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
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

        string? seq = e.Key switch
        {
            Key.Enter => "\r",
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

    public void Dispose() => _transport.Dispose();
}
