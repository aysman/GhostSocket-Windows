using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GhostSocket.Core;

public enum RdpCertificateTrustStatus
{
    FirstSeen,
    Matched,
    Changed,
    TrustedByCA,
    Rejected
}

public sealed class RdpCertificateHistoryEntry
{
    public string FingerprintSha256 { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Issuer { get; set; } = "";
    public DateTimeOffset ReplacedAtUtc { get; set; }
    public string Reason { get; set; } = "";
}

public sealed class RdpCertificateRecord
{
    public string Host { get; set; } = "";
    public int Port { get; set; }
    public string CommonName { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Issuer { get; set; } = "";
    public string FingerprintSha256 { get; set; } = "";
    public DateTimeOffset FirstSeenUtc { get; set; }
    public DateTimeOffset LastSeenUtc { get; set; }
    public List<RdpCertificateHistoryEntry> History { get; set; } = [];

    public string Key => FormatEndpointKey(Host, Port);

    public static string FormatEndpointKey(string host, int port)
    {
        var normalized = host.Trim().ToLowerInvariant();
        return normalized.Contains(':') && !normalized.StartsWith('[')
            ? $"[{normalized}]:{port}"
            : $"{normalized}:{port}";
    }
}

public sealed record RdpCertificateCheckResult(
    RdpCertificateTrustStatus Status,
    string EndpointKey,
    string IncomingFingerprintSha256,
    RdpCertificateRecord? ExistingRecord);

public sealed class RdpCertificateStore
{
    private sealed class ProtectedEnvelope
    {
        public string PayloadBase64 { get; set; } = "";
        public string Sha256Base64 { get; set; } = "";
    }

    public static RdpCertificateStore Shared { get; } = new();

    private readonly string _filePath;
    private readonly object _sync = new();
    private Dictionary<string, RdpCertificateRecord> _records = new(StringComparer.OrdinalIgnoreCase);

    public string? LastLoadError { get; private set; }

    public RdpCertificateStore(string? customFilePath = null)
    {
        if (!string.IsNullOrWhiteSpace(customFilePath))
        {
            _filePath = customFilePath;
        }
        else
        {
            var appData = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "GhostSocket");
            Directory.CreateDirectory(appData);
            _filePath = Path.Combine(appData, "rdp_certificates.dat");
        }
        Load();
    }

    public RdpCertificateCheckResult CheckCertificate(
        string host,
        int port,
        string fingerprintSha256,
        bool trustedBySystemCa = false,
        bool authRequiredWithoutCa = false)
    {
        var key = RdpCertificateRecord.FormatEndpointKey(host, port);
        var fp = NormalizeFingerprint(fingerprintSha256);

        if (trustedBySystemCa)
        {
            return new RdpCertificateCheckResult(RdpCertificateTrustStatus.TrustedByCA, key, fp, null);
        }

        if (authRequiredWithoutCa)
        {
            return new RdpCertificateCheckResult(RdpCertificateTrustStatus.Rejected, key, fp, null);
        }

        lock (_sync)
        {
            if (!_records.TryGetValue(key, out var existing))
            {
                return new RdpCertificateCheckResult(RdpCertificateTrustStatus.FirstSeen, key, fp, null);
            }

            if (string.Equals(existing.FingerprintSha256, fp, StringComparison.OrdinalIgnoreCase))
            {
                existing.LastSeenUtc = DateTimeOffset.UtcNow;
                Save();
                return new RdpCertificateCheckResult(RdpCertificateTrustStatus.Matched, key, fp, existing);
            }

            // Fail-closed: nie nadpisuj automatycznie starego wpisu.
            return new RdpCertificateCheckResult(RdpCertificateTrustStatus.Changed, key, fp, existing);
        }
    }

    public void TrustNew(string host, int port, string fingerprintSha256, string commonName = "", string subject = "", string issuer = "")
    {
        var key = RdpCertificateRecord.FormatEndpointKey(host, port);
        var now = DateTimeOffset.UtcNow;
        lock (_sync)
        {
            _records[key] = new RdpCertificateRecord
            {
                Host = host,
                Port = port,
                CommonName = commonName,
                Subject = subject,
                Issuer = issuer,
                FingerprintSha256 = NormalizeFingerprint(fingerprintSha256),
                FirstSeenUtc = now,
                LastSeenUtc = now
            };
            Save();
        }
    }

    public void ReplaceTrusted(
        string host,
        int port,
        string newFingerprintSha256,
        string commonName = "",
        string subject = "",
        string issuer = "",
        string reason = "User explicitly replaced changed certificate")
    {
        var key = RdpCertificateRecord.FormatEndpointKey(host, port);
        var now = DateTimeOffset.UtcNow;
        lock (_sync)
        {
            if (_records.TryGetValue(key, out var existing))
            {
                existing.History.Add(new RdpCertificateHistoryEntry
                {
                    FingerprintSha256 = existing.FingerprintSha256,
                    Subject = existing.Subject,
                    Issuer = existing.Issuer,
                    ReplacedAtUtc = now,
                    Reason = reason
                });
                existing.CommonName = commonName;
                existing.Subject = subject;
                existing.Issuer = issuer;
                existing.FingerprintSha256 = NormalizeFingerprint(newFingerprintSha256);
                existing.LastSeenUtc = now;
            }
            else
            {
                _records[key] = new RdpCertificateRecord
                {
                    Host = host,
                    Port = port,
                    CommonName = commonName,
                    Subject = subject,
                    Issuer = issuer,
                    FingerprintSha256 = NormalizeFingerprint(newFingerprintSha256),
                    FirstSeenUtc = now,
                    LastSeenUtc = now
                };
            }
            Save();
        }
    }

    public IReadOnlyList<RdpCertificateRecord> GetAll()
    {
        lock (_sync)
        {
            return _records.Values.OrderBy(r => r.Key, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    public bool Remove(string endpointKey)
    {
        lock (_sync)
        {
            var removed = _records.Remove(endpointKey);
            if (removed) Save();
            return removed;
        }
    }

    private void Load()
    {
        LastLoadError = null;
        if (!File.Exists(_filePath)) return;

        try
        {
            var raw = File.ReadAllText(_filePath, Encoding.UTF8);
            var env = JsonSerializer.Deserialize<ProtectedEnvelope>(raw);
            if (env is null || string.IsNullOrEmpty(env.PayloadBase64) || string.IsNullOrEmpty(env.Sha256Base64))
                throw new InvalidDataException("Uszkodzona koperta pliku certyfikatów RDP.");

            var protectedBytes = Convert.FromBase64String(env.PayloadBase64);
            var expectedHash = Convert.FromBase64String(env.Sha256Base64);
            var actualHash = SHA256.HashData(protectedBytes);
            if (!CryptographicOperations.FixedTimeEquals(expectedHash, actualHash))
                throw new CryptographicException("Nieprawidłowa suma integralności magazynu certyfikatów RDP.");

            var plainBytes = ProtectedData.Unprotect(protectedBytes, null, DataProtectionScope.CurrentUser);
            var list = JsonSerializer.Deserialize<List<RdpCertificateRecord>>(plainBytes) ?? [];
            _records = list.ToDictionary(r => r.Key, r => r, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            // Fail-closed: nie resetuj po cichu uszkodzonego magazynu.
            LastLoadError = ex.Message;
            _records = new Dictionary<string, RdpCertificateRecord>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private void Save()
    {
        // Fail-closed: never overwrite a corrupted store until explicitly reset or repaired.
        if (LastLoadError is not null)
            throw new InvalidOperationException($"Refusing to overwrite certificate store while load error is active: {LastLoadError}");

        var dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);

        var plainBytes = JsonSerializer.SerializeToUtf8Bytes(_records.Values.ToList());
        var protectedBytes = ProtectedData.Protect(plainBytes, null, DataProtectionScope.CurrentUser);
        var env = new ProtectedEnvelope
        {
            PayloadBase64 = Convert.ToBase64String(protectedBytes),
            Sha256Base64 = Convert.ToBase64String(SHA256.HashData(protectedBytes))
        };

        var tmp = _filePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(env), Encoding.UTF8);
        File.Move(tmp, _filePath, overwrite: true);
    }

    private static string NormalizeFingerprint(string fp) =>
        (fp ?? "").Trim().Replace(":", "").Replace(" ", "").ToUpperInvariant();
}