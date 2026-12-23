using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GhostSocket.Core;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace GhostSocket.App.Services;

public sealed record SftpEntryInfo(
    string Name,
    string FullPath,
    long Size,
    bool IsDirectory,
    bool IsSymbolicLink,
    DateTime LastWriteTime,
    string Permissions);

public sealed class SftpFileManagerService : IDisposable
{
    private readonly string _host;
    private readonly int _port;
    private readonly string _username;
    private readonly string _password;
    private readonly string? _privateKeyPath;
    private readonly SshKnownHostsStore _knownHosts;
    private readonly Func<HostKeyCheckResult, bool>? _confirmHostKey;

    private SftpClient? _client;
    private int _disposed;

    public bool IsConnected => _client?.IsConnected == true;
    public string WorkingDirectory => _client?.WorkingDirectory ?? "/";

    public SftpFileManagerService(
        string host,
        int port,
        string username,
        string password = "",
        string? privateKeyPath = null,
        SshKnownHostsStore? knownHosts = null,
        Func<HostKeyCheckResult, bool>? confirmHostKey = null)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _port = port > 0 ? port : 22;
        _username = username ?? "";
        _password = password ?? "";
        _privateKeyPath = privateKeyPath;
        _knownHosts = knownHosts ?? SshKnownHostsStore.Shared;
        _confirmHostKey = confirmHostKey;
    }

    public Task ConnectAsync(CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed != 0, this);
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();

            var authMethods = new List<AuthenticationMethod>();
            if (!string.IsNullOrWhiteSpace(_privateKeyPath) && File.Exists(_privateKeyPath))
            {
                var keyFile = string.IsNullOrEmpty(_password)
                    ? new PrivateKeyFile(_privateKeyPath)
                    : new PrivateKeyFile(_privateKeyPath, _password);
                authMethods.Add(new PrivateKeyAuthenticationMethod(_username, keyFile));
            }
            if (!string.IsNullOrEmpty(_password))
            {
                authMethods.Add(new PasswordAuthenticationMethod(_username, _password));
            }

            var connInfo = new ConnectionInfo(_host, _port, _username, authMethods.ToArray());
            var client = new SftpClient(connInfo);

            client.HostKeyReceived += (_, e) =>
            {
                var check = _knownHosts.CheckHostKey(_host, _port, e.HostKeyName, e.HostKey);
                switch (check.Status)
                {
                    case HostKeyTrustStatus.Matched:
                        e.CanTrust = true;
                        break;

                    case HostKeyTrustStatus.FirstSeen:
                    {
                        bool accepted = _confirmHostKey?.Invoke(check) ?? false;
                        if (accepted)
                            _knownHosts.TrustNew(_host, _port, e.HostKeyName, e.HostKey);
                        e.CanTrust = accepted;
                        break;
                    }

                    case HostKeyTrustStatus.Changed:
                    {
                        bool accepted = _confirmHostKey?.Invoke(check) ?? false;
                        if (accepted)
                            _knownHosts.ReplaceTrusted(_host, _port, e.HostKeyName, e.HostKey);
                        e.CanTrust = accepted;
                        break;
                    }

                    default:
                        e.CanTrust = false;
                        break;
                }
            };

            client.Connect();
            _client = client;
        }, ct);
    }

    public Task<IReadOnlyList<SftpEntryInfo>> ListDirectoryAsync(string remotePath, CancellationToken ct = default)
    {
        EnsureConnected();
        return Task.Run<IReadOnlyList<SftpEntryInfo>>(() =>
        {
            ct.ThrowIfCancellationRequested();
            var target = string.IsNullOrWhiteSpace(remotePath) ? _client!.WorkingDirectory : remotePath;
            return _client!.ListDirectory(target)
                .Where(f => f.Name is not "." and not "..")
                .OrderByDescending(f => f.IsDirectory)
                .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                .Select(f => new SftpEntryInfo(
                    f.Name,
                    f.FullName,
                    f.Length,
                    f.IsDirectory,
                    f.IsSymbolicLink,
                    f.LastWriteTime,
                    $"{(f.OwnerCanRead ? 'r' : '-')}{(f.OwnerCanWrite ? 'w' : '-')}{(f.OwnerCanExecute ? 'x' : '-')}" +
                    $"{(f.GroupCanRead ? 'r' : '-')}{(f.GroupCanWrite ? 'w' : '-')}{(f.GroupCanExecute ? 'x' : '-')}" +
                    $"{(f.OthersCanRead ? 'r' : '-')}{(f.OthersCanWrite ? 'w' : '-')}{(f.OthersCanExecute ? 'x' : '-')}"))
                .ToList();
        }, ct);
    }

    public Task UploadFileAsync(string localPath, string remotePath, IProgress<long>? progress = null, CancellationToken ct = default)
    {
        EnsureConnected();
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            using var fs = File.OpenRead(localPath);
            _client!.UploadFile(fs, remotePath, canOverride: true, bytes =>
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report((long)bytes);
            });
        }, ct);
    }

    public Task DownloadFileAsync(string remotePath, string localPath, IProgress<long>? progress = null, CancellationToken ct = default)
    {
        EnsureConnected();
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            var dir = Path.GetDirectoryName(localPath);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
            using var fs = File.Create(localPath);
            _client!.DownloadFile(remotePath, fs, bytes =>
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report((long)bytes);
            });
        }, ct);
    }

    public Task CreateDirectoryAsync(string remotePath, CancellationToken ct = default)
    {
        EnsureConnected();
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            _client!.CreateDirectory(remotePath);
        }, ct);
    }

    public Task RenameAsync(string oldRemotePath, string newRemotePath, CancellationToken ct = default)
    {
        EnsureConnected();
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            _client!.RenameFile(oldRemotePath, newRemotePath);
        }, ct);
    }

    public Task DeleteAsync(string remotePath, bool isDirectory, CancellationToken ct = default)
    {
        EnsureConnected();
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            if (isDirectory) _client!.DeleteDirectory(remotePath);
            else _client!.DeleteFile(remotePath);
        }, ct);
    }

    private void EnsureConnected()
    {
        ObjectDisposedException.ThrowIf(_disposed != 0, this);
        if (_client is not { IsConnected: true })
            throw new InvalidOperationException("Brak aktywnego połączenia SFTP.");
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        try { _client?.Disconnect(); } catch { }
        _client?.Dispose();
        _client = null;
    }
}