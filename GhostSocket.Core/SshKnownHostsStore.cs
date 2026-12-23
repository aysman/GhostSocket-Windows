using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GhostSocket.Core;

public enum HostKeyTrustStatus
{
    FirstSeen,
    Matched,
    Changed,
    Rejected
}

public sealed class SshKnownHostHistoryEntry
{
    public string FingerprintSha256 { get; set; } = "";
    public string HostKeyAlgorithm { get; set; } = "";
    public DateTimeOffset ReplacedAtUtc { get; set; }
    public string Reason { get; set; } = "";
}

public sealed class SshKnownHostRecord
{
    public string Host { get; set; } = "";
    public int Port { get; set; }
    public string HostKeyAlgorithm { get; set; } = "";
    public string FingerprintSha256 { get; set; } = "";
    public string PublicKeyBase64 { get; set; } = "";
    public DateTimeOffset FirstSeenUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastSeenUtc { get; set; } = DateTimeOffset.UtcNow;
    public List<SshKnownHostHistoryEntry> History { get; set; } = new();

    public string Key => FormatEndpointKey(Host, Port);

    public static string FormatEndpointKey(string host, int port)
    {
        string normalized = host.Trim().ToLowerInvariant();
        if (normalized.Contains(':') && !normalized.StartsWith('['))
            normalized = $"[{normalized}]";
        return port == 22 ? normalized : $"[{normalized}]:{port}";
    }
}

public sealed record HostKeyCheckResult(
    HostKeyTrustStatus Status,
    string EndpointKey,
    string PresentedAlgorithm,
    string PresentedFingerprintSha256,
    SshKnownHostRecord? ExistingRecord);

/// <summary>
/// Isolated SSH known_hosts store with SHA-256 fingerprint pinning, change history,
/// and OpenSSH-compatible known_hosts export (for the optional OpenSSH backend).
/// Never silently trusts unknown or changed host keys.
/// </summary>
public sealed class SshKnownHostsStore
{
    public static SshKnownHostsStore Shared { get; } = new();

    private readonly object _sync = new();
    private readonly string _jsonPath;
    private readonly string _openSshKnownHostsPath;
    private readonly bool _useDpapi;
    private readonly Dictionary<string, SshKnownHostRecord> _records = new(StringComparer.OrdinalIgnoreCase);

    public string OpenSshKnownHostsPath => _openSshKnownHostsPath;
    public string? LastLoadError { get; private set; }

    public SshKnownHostsStore(string? customDirectory = null, bool useDpapi = true)
    {
        string baseDir = customDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "GhostSocket");
        Directory.CreateDirectory(baseDir);

        _jsonPath = Path.Combine(baseDir, "ssh_known_hosts.dat");
        _openSshKnownHostsPath = Path.Combine(baseDir, "known_hosts");
        _useDpapi = useDpapi;

        Load();
    }

    public static string ComputeSha256Fingerprint(byte[] hostKeyBytes)
    {
        byte[] hash = SHA256.HashData(hostKeyBytes);
        return "SHA256:" + Convert.ToBase64String(hash).TrimEnd('=');
    }

    public IReadOnlyList<SshKnownHostRecord> GetAll()
    {
        lock (_sync)
        {
            return _records.Values
                .OrderBy(r => r.Key, StringComparer.OrdinalIgnoreCase)
                .Select(CloneRecord)
                .ToList();
        }
    }

    public HostKeyCheckResult CheckHostKey(string host, int port, string algorithm, byte[] hostKeyBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        ArgumentNullException.ThrowIfNull(hostKeyBytes);

        string fingerprint = ComputeSha256Fingerprint(hostKeyBytes);
        return CheckFingerprint(host, port, algorithm, fingerprint);
    }

    public HostKeyCheckResult CheckFingerprint(string host, int port, string algorithm, string fingerprintSha256)
    {
        string key = SshKnownHostRecord.FormatEndpointKey(host, port);
        lock (_sync)
        {
            if (!_records.TryGetValue(key, out var existing))
            {
                return new HostKeyCheckResult(HostKeyTrustStatus.FirstSeen, key, algorithm, fingerprintSha256, null);
            }

            if (string.Equals(existing.FingerprintSha256, fingerprintSha256, StringComparison.Ordinal))
            {
                existing.LastSeenUtc = DateTimeOffset.UtcNow;
                TryPersistUnlocked();
                return new HostKeyCheckResult(HostKeyTrustStatus.Matched, key, algorithm, fingerprintSha256, CloneRecord(existing));
            }

            return new HostKeyCheckResult(HostKeyTrustStatus.Changed, key, algorithm, fingerprintSha256, CloneRecord(existing));
        }
    }

    /// <summary>
    /// Pins a host key seen for the first time. Refuses to silently overwrite a different existing key.
    /// </summary>
    public void TrustNew(string host, int port, string algorithm, byte[] hostKeyBytes)
    {
        string fingerprint = ComputeSha256Fingerprint(hostKeyBytes);
        string pubBase64 = Convert.ToBase64String(hostKeyBytes);
        string key = SshKnownHostRecord.FormatEndpointKey(host, port);

        lock (_sync)
        {
            if (_records.TryGetValue(key, out var existing) &&
                !string.Equals(existing.FingerprintSha256, fingerprint, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Host key for {key} already exists with a different fingerprint. Use ReplaceTrusted explicitly.");
            }

            var now = DateTimeOffset.UtcNow;
            _records[key] = new SshKnownHostRecord
            {
                Host = host.Trim(),
                Port = port,
                HostKeyAlgorithm = algorithm,
                FingerprintSha256 = fingerprint,
                PublicKeyBase64 = pubBase64,
                FirstSeenUtc = existing?.FirstSeenUtc ?? now,
                LastSeenUtc = now,
                History = existing?.History ?? new()
            };
            PersistUnlocked();
        }
    }

    /// <summary>
    /// Explicitly replaces a changed host key while preserving the previous fingerprint in history.
    /// </summary>
    public void ReplaceTrusted(string host, int port, string algorithm, byte[] hostKeyBytes, string reason = "User explicitly replaced changed key")
    {
        string fingerprint = ComputeSha256Fingerprint(hostKeyBytes);
        string pubBase64 = Convert.ToBase64String(hostKeyBytes);
        string key = SshKnownHostRecord.FormatEndpointKey(host, port);

        lock (_sync)
        {
            var now = DateTimeOffset.UtcNow;
            var history = new List<SshKnownHostHistoryEntry>();
            DateTimeOffset firstSeen = now;

            if (_records.TryGetValue(key, out var existing))
            {
                firstSeen = existing.FirstSeenUtc;
                history.AddRange(existing.History);
                history.Add(new SshKnownHostHistoryEntry
                {
                    FingerprintSha256 = existing.FingerprintSha256,
                    HostKeyAlgorithm = existing.HostKeyAlgorithm,
                    ReplacedAtUtc = now,
                    Reason = reason
                });
            }

            _records[key] = new SshKnownHostRecord
            {
                Host = host.Trim(),
                Port = port,
                HostKeyAlgorithm = algorithm,
                FingerprintSha256 = fingerprint,
                PublicKeyBase64 = pubBase64,
                FirstSeenUtc = firstSeen,
                LastSeenUtc = now,
                History = history
            };
            PersistUnlocked();
        }
    }

    public bool Remove(string endpointKey)
    {
        lock (_sync)
        {
            if (!_records.Remove(endpointKey)) return false;
            PersistUnlocked();
            return true;
        }
    }

    public void Clear()
    {
        lock (_sync)
        {
            _records.Clear();
            PersistUnlocked();
        }
    }

    public void Reload()
    {
        lock (_sync)
        {
            Load();
        }
    }

    private void Load()
    {
        _records.Clear();
        LastLoadError = null;

        if (!File.Exists(_jsonPath))
            return;

        try
        {
            byte[] raw = File.ReadAllBytes(_jsonPath);
            byte[] payload = _useDpapi
                ? ProtectedData.Unprotect(raw, Entropy, DataProtectionScope.CurrentUser)
                : raw;

            var envelope = JsonSerializer.Deserialize<IntegrityEnvelope>(payload)
                           ?? throw new InvalidDataException("Empty known_hosts envelope.");

            byte[] dataBytes = Convert.FromBase64String(envelope.PayloadBase64);
            byte[] expectedMac = SHA256.HashData(dataBytes);
            byte[] actualMac = Convert.FromBase64String(envelope.Sha256Base64);
            if (!CryptographicOperations.FixedTimeEquals(expectedMac, actualMac))
                throw new CryptographicException("Integrity check failed for ssh_known_hosts.dat.");

            var list = JsonSerializer.Deserialize<List<SshKnownHostRecord>>(dataBytes) ?? new();
            foreach (var rec in list)
            {
                _records[rec.Key] = rec;
            }
        }
        catch (Exception ex)
        {
            // Fail-closed: surface load error without silently wiping/overwriting existing file.
            LastLoadError = ex.Message;
        }
    }

    private void TryPersistUnlocked()
    {
        try { PersistUnlocked(); } catch { }
    }

    private void PersistUnlocked()
    {
        var list = _records.Values.OrderBy(r => r.Key, StringComparer.OrdinalIgnoreCase).ToList();
        byte[] dataBytes = JsonSerializer.SerializeToUtf8Bytes(list);
        var envelope = new IntegrityEnvelope
        {
            Version = 1,
            PayloadBase64 = Convert.ToBase64String(dataBytes),
            Sha256Base64 = Convert.ToBase64String(SHA256.HashData(dataBytes))
        };

        byte[] jsonBytes = JsonSerializer.SerializeToUtf8Bytes(envelope);
        byte[] stored = _useDpapi
            ? ProtectedData.Protect(jsonBytes, Entropy, DataProtectionScope.CurrentUser)
            : jsonBytes;

        string tmpPath = _jsonPath + ".tmp";
        File.WriteAllBytes(tmpPath, stored);
        File.Move(tmpPath, _jsonPath, overwrite: true);

        WriteOpenSshKnownHostsUnlocked(list);
    }

    private void WriteOpenSshKnownHostsUnlocked(List<SshKnownHostRecord> list)
    {
        var sb = new StringBuilder();
        foreach (var rec in list)
        {
            if (string.IsNullOrWhiteSpace(rec.HostKeyAlgorithm) || string.IsNullOrWhiteSpace(rec.PublicKeyBase64))
                continue;
            sb.Append(rec.Key)
              .Append(' ')
              .Append(rec.HostKeyAlgorithm)
              .Append(' ')
              .Append(rec.PublicKeyBase64)
              .Append('\n');
        }

        string tmp = _openSshKnownHostsPath + ".tmp";
        File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
        File.Move(tmp, _openSshKnownHostsPath, overwrite: true);
    }

    private static SshKnownHostRecord CloneRecord(SshKnownHostRecord src) => new()
    {
        Host = src.Host,
        Port = src.Port,
        HostKeyAlgorithm = src.HostKeyAlgorithm,
        FingerprintSha256 = src.FingerprintSha256,
        PublicKeyBase64 = src.PublicKeyBase64,
        FirstSeenUtc = src.FirstSeenUtc,
        LastSeenUtc = src.LastSeenUtc,
        History = src.History.Select(h => new SshKnownHostHistoryEntry
        {
            FingerprintSha256 = h.FingerprintSha256,
            HostKeyAlgorithm = h.HostKeyAlgorithm,
            ReplacedAtUtc = h.ReplacedAtUtc,
            Reason = h.Reason
        }).ToList()
    };

    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("GhostSocket.SshKnownHosts.v1");

    private sealed class IntegrityEnvelope
    {
        public int Version { get; set; } = 1;
        public string PayloadBase64 { get; set; } = "";
        public string Sha256Base64 { get; set; } = "";
    }
}
