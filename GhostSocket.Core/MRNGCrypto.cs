using System;
using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Modes;
using Org.BouncyCastle.Crypto.Parameters;

namespace GhostSocket.Core;

/// <summary>
/// Implementacja szyfrowania mRemoteNG (EncryptionEngine="AES", BlockCipherMode="GCM").
/// Układ bloku po dekodowaniu Base64: [salt 16B][nonce 16B][ciphertext ...][tag 16B].
/// Klucz: PBKDF2-HMAC-SHA1(password, salt, iterations) -> 32B. AAD = salt.
/// </summary>
public static class MRNGCrypto
{
    public const string DefaultPassword = "mR3m";
    public const string ProtectedMarker = "ThisIsProtected";
    public const string UnprotectedMarker = "ThisIsNotProtected";

    public static byte[] Pbkdf2Sha1(string password, ReadOnlySpan<byte> salt, int iterations, int keyLength = 32)
    {
        byte[] pwBytes = Encoding.UTF8.GetBytes(password);
        return Rfc2898DeriveBytes.Pbkdf2(pwBytes, salt, iterations, HashAlgorithmName.SHA1, keyLength);
    }

    public static string? Decrypt(string base64, string password, int iterations)
    {
        if (string.IsNullOrWhiteSpace(base64)) return null;

        byte[] blob;
        try
        {
            blob = Convert.FromBase64String(base64.Trim());
        }
        catch
        {
            return null;
        }

        if (blob.Length <= 48) return null; // 16B salt + 16B nonce + min 1B + 16B tag

        byte[] salt = blob[..16];
        byte[] nonce = blob[16..32];
        byte[] ciphertextWithTag = blob[32..];
        byte[] key = Pbkdf2Sha1(password, salt, iterations, 32);

        try
        {
            var cipher = new GcmBlockCipher(new AesEngine());
            var parameters = new AeadParameters(new KeyParameter(key), 128, nonce, salt);
            cipher.Init(false, parameters);

            byte[] plaintext = new byte[cipher.GetOutputSize(ciphertextWithTag.Length)];
            int len = cipher.ProcessBytes(ciphertextWithTag, 0, ciphertextWithTag.Length, plaintext, 0);
            len += cipher.DoFinal(plaintext, len);

            return Encoding.UTF8.GetString(plaintext, 0, len);
        }
        catch
        {
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    public static string? Encrypt(string plaintext, string password, int iterations)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        byte[] nonce = RandomNumberGenerator.GetBytes(16);
        byte[] key = Pbkdf2Sha1(password, salt, iterations, 32);
        byte[] plainBytes = Encoding.UTF8.GetBytes(plaintext);

        try
        {
            var cipher = new GcmBlockCipher(new AesEngine());
            var parameters = new AeadParameters(new KeyParameter(key), 128, nonce, salt);
            cipher.Init(true, parameters);

            byte[] ciphertextAndTag = new byte[cipher.GetOutputSize(plainBytes.Length)];
            int len = cipher.ProcessBytes(plainBytes, 0, plainBytes.Length, ciphertextAndTag, 0);
            len += cipher.DoFinal(ciphertextAndTag, len);

            byte[] output = new byte[16 + 16 + len];
            Buffer.BlockCopy(salt, 0, output, 0, 16);
            Buffer.BlockCopy(nonce, 0, output, 16, 16);
            Buffer.BlockCopy(ciphertextAndTag, 0, output, 32, len);

            return Convert.ToBase64String(output);
        }
        catch
        {
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    public static string? MakeProtected(string password, int iterations)
    {
        string marker = password == DefaultPassword ? UnprotectedMarker : ProtectedMarker;
        return Encrypt(marker, password, iterations);
    }

    public static bool PasswordIsCorrect(string protectedBase64, string password, int iterations)
    {
        return Decrypt(protectedBase64, password, iterations) is not null;
    }
}
