using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GhostSocket.Core;

public sealed class VaultCredential
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Username { get; set; } = "";
    public string Domain { get; set; } = "";
    public string Password { get; set; } = "";
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public string DisplayTitle => string.IsNullOrWhiteSpace(Domain)
        ? $"{Name} ({Username})"
        : $"{Name} ({Domain}\\{Username})";
}

internal sealed class VaultEnvelope
{
    public int Version { get; set; } = 1;
    public bool UsesMasterPassword { get; set; }
    public byte[]? Salt { get; set; }
    public int Iterations { get; set; } = 210_000;
    public byte[] Ciphertext { get; set; } = Array.Empty<byte>();
}

/// <summary>
/// Centralny Sejf Haseł (Credential Vault) chroniony przez Windows DPAPI (CurrentUser)
/// oraz opcjonalne Hasło Główne szyfrowane AES-256-GCM + PBKDF2-HMAC-SHA256 (210 000 iteracji).
/// </summary>
public sealed class VaultStore
{
    public static VaultStore Shared { get; } = new();

    private readonly string _vaultFilePath;
    private readonly List<VaultCredential> _credentials = new();
    private byte[]? _activeMasterKey;

    public event Action? StateChanged;

    public IReadOnlyList<VaultCredential> Credentials => _credentials;
    public bool IsLocked { get; private set; }
    public bool HasMasterPassword { get; private set; }
    public bool IsWindowsHelloEnabled { get; private set; }

    public VaultStore(string? customDirectory = null)
    {
        string baseDir = customDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "GhostSocket");
        Directory.CreateDirectory(baseDir);
        _vaultFilePath = Path.Combine(baseDir, "vault.dat");

        ReloadMetadata();
    }

    public void BindToNodeResolver()
    {
        MRNGNode.CredentialResolver = id =>
        {
            if (IsLocked) return null;
            var cred = GetCredential(id);
            return cred is null ? null : new ResolvedVaultSecret(cred.Username, cred.Domain, cred.Password);
        };
    }

    public void ReloadMetadata()
    {
        var envelope = ReadEnvelope();
        if (envelope is null)
        {
            HasMasterPassword = false;
            IsLocked = false;
            _credentials.Clear();
            StateChanged?.Invoke();
            return;
        }

        HasMasterPassword = envelope.UsesMasterPassword;

        if (!envelope.UsesMasterPassword)
        {
            try
            {
                var items = JsonSerializer.Deserialize<List<VaultCredential>>(envelope.Ciphertext) ?? new();
                ReplaceCredentials(items);
                IsLocked = false;
            }
            catch
            {
                _credentials.Clear();
                IsLocked = true;
            }
        }
        else if (_activeMasterKey is not null)
        {
            try
            {
                var items = DecryptPayload(envelope.Ciphertext, _activeMasterKey);
                ReplaceCredentials(items);
                IsLocked = false;
            }
            catch
            {
                _credentials.Clear();
                IsLocked = true;
            }
        }
        else
        {
            _credentials.Clear();
            IsLocked = true;
        }

        StateChanged?.Invoke();
    }

    public void Unlock(string masterPassword)
    {
        var envelope = ReadEnvelope();
        if (envelope is null || !envelope.UsesMasterPassword || envelope.Salt is null)
        {
            ReloadMetadata();
            return;
        }

        byte[] derivedKey = DeriveKey(masterPassword, envelope.Salt, envelope.Iterations);
        try
        {
            var items = DecryptPayload(envelope.Ciphertext, derivedKey);
            WipeActiveKey();
            _activeMasterKey = derivedKey;
            ReplaceCredentials(items);
            IsLocked = false;
            StateChanged?.Invoke();
        }
        catch
        {
            CryptographicOperations.ZeroMemory(derivedKey);
            throw new UnauthorizedAccessException("Nieprawidłowe hasło główne magazynu.");
        }
    }

    public void Lock()
    {
        if (!HasMasterPassword) return;
        WipeActiveKey();
        _credentials.Clear();
        IsLocked = true;
        StateChanged?.Invoke();
    }

    public void SetMasterPassword(string newPassword, bool enableWindowsHello = false)
    {
        if (string.IsNullOrEmpty(newPassword))
            throw new ArgumentException("Hasło główne nie może być puste.", nameof(newPassword));
        if (HasMasterPassword && IsLocked)
            throw new InvalidOperationException("Magazyn jest zablokowany.");

        byte[] salt = RandomNumberGenerator.GetBytes(32);
        const int iterations = 210_000;
        byte[] newKey = DeriveKey(newPassword, salt, iterations);

        WipeActiveKey();
        _activeMasterKey = newKey;
        HasMasterPassword = true;
        IsLocked = false;
        IsWindowsHelloEnabled = enableWindowsHello;

        Persist(salt, iterations);
        StateChanged?.Invoke();
    }

    public void RemoveMasterPassword(string currentPassword)
    {
        if (IsLocked)
        {
            Unlock(currentPassword);
        }
        else if (HasMasterPassword)
        {
            var envelope = ReadEnvelope();
            if (envelope?.Salt is not null)
            {
                byte[] checkKey = DeriveKey(currentPassword, envelope.Salt, envelope.Iterations);
                try { _ = DecryptPayload(envelope.Ciphertext, checkKey); }
                finally { CryptographicOperations.ZeroMemory(checkKey); }
            }
        }

        WipeActiveKey();
        HasMasterPassword = false;
        IsLocked = false;
        IsWindowsHelloEnabled = false;
        Persist(null, 210_000);
        StateChanged?.Invoke();
    }

    public VaultCredential? GetCredential(Guid? id)
    {
        if (id is null || IsLocked) return null;
        return _credentials.FirstOrDefault(c => c.Id == id.Value);
    }

    public void Upsert(VaultCredential item)
    {
        if (IsLocked) throw new InvalidOperationException("Magazyn haseł jest zablokowany.");
        item.UpdatedAt = DateTimeOffset.UtcNow;

        int idx = _credentials.FindIndex(c => c.Id == item.Id);
        if (idx >= 0) _credentials[idx] = item;
        else _credentials.Add(item);

        SortCredentials();
        SaveCurrentState();
        StateChanged?.Invoke();
    }

    public void Delete(Guid id)
    {
        if (IsLocked) throw new InvalidOperationException("Magazyn haseł jest zablokowany.");
        _credentials.RemoveAll(c => c.Id == id);
        SaveCurrentState();
        StateChanged?.Invoke();
    }

    private void SaveCurrentState()
    {
        if (HasMasterPassword)
        {
            var existing = ReadEnvelope() ?? throw new InvalidOperationException("Brak pliku sejfu.");
            Persist(existing.Salt, existing.Iterations);
        }
        else
        {
            Persist(null, 210_000);
        }
    }

    private void Persist(byte[]? salt, int iterations)
    {
        byte[] plainJson = JsonSerializer.SerializeToUtf8Bytes(_credentials);
        byte[] payload;

        if (HasMasterPassword)
        {
            if (_activeMasterKey is null) throw new InvalidOperationException("Magazyn jest zablokowany.");
            payload = EncryptPayload(plainJson, _activeMasterKey);
        }
        else
        {
            payload = plainJson;
        }

        var envelope = new VaultEnvelope
        {
            Version = 1,
            UsesMasterPassword = HasMasterPassword,
            Salt = salt,
            Iterations = iterations,
            Ciphertext = payload
        };

        byte[] envelopeJson = JsonSerializer.SerializeToUtf8Bytes(envelope);
        // Ochrona na poziomie użytkownika Windows (DPAPI CurrentUser)
        byte[] protectedBytes = ProtectedData.Protect(envelopeJson, null, DataProtectionScope.CurrentUser);
        // Atomic write: write to a temp file in the same directory, then replace the target.
        var tempPath = _vaultFilePath + ".tmp";
        File.WriteAllBytes(tempPath, protectedBytes);
        File.Move(tempPath, _vaultFilePath, overwrite: true);
    }

    private VaultEnvelope? ReadEnvelope()
    {
        if (!File.Exists(_vaultFilePath)) return null;
        try
        {
            byte[] protectedBytes = File.ReadAllBytes(_vaultFilePath);
            byte[] envelopeJson = ProtectedData.Unprotect(protectedBytes, null, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<VaultEnvelope>(envelopeJson);
        }
        catch
        {
            return null;
        }
    }

    private static byte[] EncryptPayload(byte[] plaintext, byte[] key)
    {
        byte[] nonce = RandomNumberGenerator.GetBytes(12);
        byte[] ciphertext = new byte[plaintext.Length];
        byte[] tag = new byte[16];

        using var aesGcm = new AesGcm(key, 16);
        aesGcm.Encrypt(nonce, plaintext, ciphertext, tag);

        // Format combined: [nonce 12B][ciphertext][tag 16B]
        byte[] combined = new byte[12 + ciphertext.Length + 16];
        Buffer.BlockCopy(nonce, 0, combined, 0, 12);
        Buffer.BlockCopy(ciphertext, 0, combined, 12, ciphertext.Length);
        Buffer.BlockCopy(tag, 0, combined, 12 + ciphertext.Length, 16);
        return combined;
    }

    private static List<VaultCredential> DecryptPayload(byte[] combined, byte[] key)
    {
        if (combined.Length < 28) throw new CryptographicException("Nieprawidłowy format bloku AES-GCM.");
        ReadOnlySpan<byte> span = combined;
        ReadOnlySpan<byte> nonce = span.Slice(0, 12);
        ReadOnlySpan<byte> ciphertext = span.Slice(12, combined.Length - 28);
        ReadOnlySpan<byte> tag = span.Slice(combined.Length - 16, 16);

        byte[] plaintext = new byte[ciphertext.Length];
        using var aesGcm = new AesGcm(key, 16);
        aesGcm.Decrypt(nonce, ciphertext, tag, plaintext);

        return JsonSerializer.Deserialize<List<VaultCredential>>(plaintext) ?? new();
    }

    private static byte[] DeriveKey(string password, byte[] salt, int iterations)
    {
        return Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password),
            salt,
            iterations,
            HashAlgorithmName.SHA256,
            32);
    }

    private void ReplaceCredentials(List<VaultCredential> items)
    {
        _credentials.Clear();
        _credentials.AddRange(items);
        SortCredentials();
    }

    private void SortCredentials()
    {
        _credentials.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
    }

    private void WipeActiveKey()
    {
        if (_activeMasterKey is not null)
        {
            CryptographicOperations.ZeroMemory(_activeMasterKey);
            _activeMasterKey = null;
        }
    }
}
