using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace GhostSocket.Core;

/// <summary>
/// Filtering stream that sanitizes terminal output before writing it to disk.
/// Redacts explicit secret key/value patterns, bearer/basic auth headers, private keys,
/// and lines immediately following detected password prompts.
/// Note: redaction is heuristic.
/// </summary>
public sealed class TerminalLogFilterStream : Stream
{
    private const int MaxLineBufferChars = 65_536;

    private static readonly Regex SecretKvRegex = new(
        @"(?i)\b(password|passwd|secret|token|api_key|apikey|passphrase)\s*([=:])\s*([^\s;&'""]+)",
        RegexOptions.Compiled);

    private static readonly Regex AuthHeaderRegex = new(
        @"(?i)(authorization\s*:\s*(?:bearer|basic)\s+)([^\s\r\n]+)",
        RegexOptions.Compiled);

    private static readonly Regex AnsiEscapeRegex = new(
        @"\x1B(?:\[[0-?]*[ -/]*[@-~]|\][^\x07\x1B]*(?:\x07|\x1B\\))",
        RegexOptions.Compiled);

    private static readonly Regex PasswordPromptRegex = new(
        @"(?i)(password|passphrase|enter pin|verification code)\s*:\s*$",
        RegexOptions.Compiled);

    private readonly Stream _inner;
    private readonly bool _leaveOpen;
    private readonly Encoding _encoding;
    private readonly Decoder _decoder;
    private readonly StringBuilder _lineBuffer = new();
    private bool _redactNextLine;
    private bool _inPrivateKeyBlock;

    public TerminalLogFilterStream(Stream inner, Encoding? encoding = null, bool leaveOpen = false)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _encoding = encoding ?? Encoding.UTF8;
        _decoder = _encoding.GetDecoder();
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
        ProcessBytes(buffer.AsSpan(offset, count));
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        if (buffer.IsEmpty) return;
        ProcessBytes(buffer);
    }

    public override async Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        if (count <= 0) return;
        ProcessBytes(buffer.AsSpan(offset, count));
        await _inner.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (buffer.IsEmpty) return;
        ProcessBytes(buffer.Span);
        await _inner.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private void ProcessBytes(ReadOnlySpan<byte> bytes)
    {
        int maxChars = _decoder.GetCharCount(bytes, flush: false);
        if (maxChars <= 0) return;
        char[] chars = System.Buffers.ArrayPool<char>.Shared.Rent(maxChars);
        try
        {
            int written = _decoder.GetChars(bytes, chars, flush: false);
            ProcessText(chars.AsSpan(0, written));
        }
        finally
        {
            System.Buffers.ArrayPool<char>.Shared.Return(chars);
        }
    }

    private void ProcessText(ReadOnlySpan<char> text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            _lineBuffer.Append(ch);

            if (ch == '\n' || _lineBuffer.Length >= MaxLineBufferChars)
            {
                EmitLine(_lineBuffer.ToString());
                _lineBuffer.Clear();
            }
        }

        // Detect password prompts that do not end with a newline (strip ANSI and CR first).
        if (_lineBuffer.Length > 0)
        {
            var pending = _lineBuffer.ToString();
            var normalized = AnsiEscapeRegex.Replace(pending, string.Empty).Replace("\r", string.Empty);
            if (PasswordPromptRegex.IsMatch(normalized))
            {
                EmitRaw(pending);
                _lineBuffer.Clear();
                _redactNextLine = true;
            }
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
        var eol = line.EndsWith("\r\n", StringComparison.Ordinal) ? "\r\n"
                : (line.EndsWith("\n", StringComparison.Ordinal) ? "\n" : string.Empty);

        string sanitized;
        if (_inPrivateKeyBlock)
        {
            sanitized = "[REDACTED PRIVATE KEY]" + eol;
            if (line.Contains("END ", StringComparison.Ordinal) && line.Contains("PRIVATE KEY", StringComparison.Ordinal))
                _inPrivateKeyBlock = false;
        }
        else if (line.Contains("BEGIN ", StringComparison.Ordinal) && line.Contains("PRIVATE KEY", StringComparison.Ordinal))
        {
            _inPrivateKeyBlock = true;
            sanitized = "[REDACTED PRIVATE KEY]" + eol;
        }
        else if (_redactNextLine)
        {
            sanitized = "[REDACTED]" + eol;
            _redactNextLine = false;
        }
        else
        {
            sanitized = SecretKvRegex.Replace(line, "$1$2[REDACTED]");
            sanitized = AuthHeaderRegex.Replace(sanitized, "$1[REDACTED]");
        }

        EmitRaw(sanitized);
    }

    private void EmitRaw(string text)
    {
        var bytes = _encoding.GetBytes(text);
        _inner.Write(bytes, 0, bytes.Length);
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            FlushPendingLine();
            if (!_leaveOpen) _inner.Dispose();
        }
        base.Dispose(disposing);
    }
}