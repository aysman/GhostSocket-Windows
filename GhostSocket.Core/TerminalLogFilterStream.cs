using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace GhostSocket.Core;

/// <summary>
/// Potok filtrujący dane terminala przed zapisem na dysk.
/// Redaguje jawne wzorce sekretów oraz linie bezpośrednio po wykrytych promptach hasła.
/// Uwaga: maskowanie jest heurystyczne.
/// </summary>
public sealed class TerminalLogFilterStream : Stream
{
    private static readonly Regex SecretKvRegex = new(
        @"(?i)\b(password|passwd|secret|token|api_key|apikey|passphrase)\s*([=:])\s*([^\s;&'""]+)",
        RegexOptions.Compiled);

    private static readonly Regex PasswordPromptRegex = new(
        @"(?i)(password|passphrase|enter pin|verification code)\s*:\s*$",
        RegexOptions.Compiled);

    private readonly Stream _inner;
    private readonly bool _leaveOpen;
    private readonly Encoding _encoding;
    private readonly StringBuilder _lineBuffer = new();
    private bool _redactNextLine;

    public TerminalLogFilterStream(Stream inner, Encoding? encoding = null, bool leaveOpen = false)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _encoding = encoding ?? Encoding.UTF8;
        _leaveOpen = leaveOpen;
    }

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => _inner.CanWrite;
    public override long Length => throw new NotSupportedException();
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override void Flush()
    {
        FlushPendingLine();
        _inner.Flush();
    }

    public override async Task FlushAsync(CancellationToken cancellationToken)
    {
        FlushPendingLine();
        await _inner.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        if (count <= 0) return;
        var chunk = _encoding.GetString(buffer, offset, count);
        ProcessText(chunk);
    }

    public override async Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        if (count <= 0) return;
        var chunk = _encoding.GetString(buffer, offset, count);
        ProcessText(chunk);
        await Task.CompletedTask;
    }

    private void ProcessText(string text)
    {
        foreach (var ch in text)
        {
            _lineBuffer.Append(ch);
            if (ch == '\n')
            {
                EmitLine(_lineBuffer.ToString());
                _lineBuffer.Clear();
            }
        }

        // Wykryj prompt hasła bez końcowego znaku nowej linii
        var pending = _lineBuffer.ToString();
        if (PasswordPromptRegex.IsMatch(pending))
        {
            EmitRaw(pending);
            _lineBuffer.Clear();
            _redactNextLine = true;
        }
    }

    private void FlushPendingLine()
    {
        if (_lineBuffer.Length == 0) return;
        EmitLine(_lineBuffer.ToString());
        _lineBuffer.Clear();
    }

    private void EmitLine(string line)
    {
        string sanitized;
        if (_redactNextLine)
        {
            var eol = line.EndsWith("\r\n") ? "\r\n" : (line.EndsWith("\n") ? "\n" : "");
            sanitized = "[REDACTED]" + eol;
            _redactNextLine = false;
        }
        else
        {
            sanitized = SecretKvRegex.Replace(line, "$1$2[REDACTED]");
        }

        EmitRaw(sanitized);
    }

    private void EmitRaw(string text)
    {
        var bytes = _encoding.GetBytes(text);
        _inner.Write(bytes, 0, bytes.Length);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            FlushPendingLine();
            if (!_leaveOpen) _inner.Dispose();
        }
        base.Dispose(disposing);
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}