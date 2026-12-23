using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace GhostSocket.Core;

public static class GhostSocketTransferLimits
{
    public const long MaximumFileBytes = 50L * 1024 * 1024;
    public const int MaximumFileCount = 10;
    public const long MaximumQueueBytes = 500L * 1024 * 1024;
}

public enum GhostSocketTransferViolationKind
{
    EmptySelection,
    FileMissing,
    NotARegularFile,
    SymbolicLinkNotAllowed,
    FileUnreadable,
    FileChangedDuringValidation,
    SingleFileTooLarge,
    TooManyFiles,
    QueueTooLarge
}

public sealed record GhostSocketTransferViolation(
    GhostSocketTransferViolationKind Kind,
    string? Path,
    string Message,
    long? ActualValue = null,
    long? LimitValue = null);

public sealed record GhostSocketTransferFile(
    string Path,
    string Name,
    long Length,
    DateTime LastWriteTimeUtc);

public sealed record GhostSocketTransferValidationResult(
    IReadOnlyList<GhostSocketTransferFile> Files,
    IReadOnlyList<GhostSocketTransferViolation> Violations,
    long TotalBytes)
{
    public bool IsAllowed => Violations.Count == 0;
    public int FileCount => Files.Count;
    public bool ShouldUseRedirectedDrive => !IsAllowed;
}

/// <summary>
/// Polityka walidacji bezpośredniego transferu plików w sesji RDP (CLIPRDR).
/// Odrzuca katalogi, dowiązania symboliczne / reparse points, pliki zmienione podczas walidacji (TOCTOU)
/// oraz przekroczenia limitów 50 MiB / 10 plików / 500 MiB.
/// </summary>
public sealed class GhostSocketDirectTransferPolicy
{
    public GhostSocketTransferValidationResult Validate(IEnumerable<string> paths)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var normalizedPaths = new List<string>();

        foreach (var raw in paths)
        {
            var trimmed = raw?.Trim();
            if (string.IsNullOrEmpty(trimmed)) continue;
            string full;
            try
            {
                full = Path.GetFullPath(trimmed);
            }
            catch
            {
                full = trimmed;
            }
            if (seen.Add(full))
                normalizedPaths.Add(full);
        }

        var validFiles = new List<GhostSocketTransferFile>();
        var violations = new List<GhostSocketTransferViolation>();
        long totalBytes = 0;

        if (normalizedPaths.Count == 0)
        {
            violations.Add(new GhostSocketTransferViolation(
                GhostSocketTransferViolationKind.EmptySelection,
                null,
                "Wybierz co najmniej jeden plik do bezpośredniego transferu."));
        }

        if (normalizedPaths.Count > GhostSocketTransferLimits.MaximumFileCount)
        {
            violations.Add(new GhostSocketTransferViolation(
                GhostSocketTransferViolationKind.TooManyFiles,
                null,
                $"Wybrano {normalizedPaths.Count} plików; limit to {GhostSocketTransferLimits.MaximumFileCount}.",
                normalizedPaths.Count,
                GhostSocketTransferLimits.MaximumFileCount));
        }

        foreach (var path in normalizedPaths)
        {
            ValidateSingleFile(path, validFiles, violations, ref totalBytes);
        }

        if (totalBytes > GhostSocketTransferLimits.MaximumQueueBytes)
        {
            violations.Add(new GhostSocketTransferViolation(
                GhostSocketTransferViolationKind.QueueTooLarge,
                null,
                $"Łączny rozmiar kolejki ({FormatBytes(totalBytes)}) przekracza limit {FormatBytes(GhostSocketTransferLimits.MaximumQueueBytes)}.",
                totalBytes,
                GhostSocketTransferLimits.MaximumQueueBytes));
        }

        return new GhostSocketTransferValidationResult(validFiles, violations, totalBytes);
    }

    private static void ValidateSingleFile(
        string path,
        List<GhostSocketTransferFile> validFiles,
        List<GhostSocketTransferViolation> violations,
        ref long totalBytes)
    {
        if (Directory.Exists(path))
        {
            var dirAttrs = File.GetAttributes(path);
            if ((dirAttrs & FileAttributes.ReparsePoint) != 0)
            {
                violations.Add(new GhostSocketTransferViolation(
                    GhostSocketTransferViolationKind.SymbolicLinkNotAllowed,
                    path,
                    $"Dowiązania symboliczne są zablokowane dla bezpośredniego transferu: {path}"));
                return;
            }
            violations.Add(new GhostSocketTransferViolation(
                GhostSocketTransferViolationKind.NotARegularFile,
                path,
                $"Katalogi nie są obsługiwane w bezpośrednim transferze: {path}"));
            return;
        }

        if (!File.Exists(path))
        {
            violations.Add(new GhostSocketTransferViolation(
                GhostSocketTransferViolationKind.FileMissing,
                path,
                $"Plik nie istnieje: {path}"));
            return;
        }

        FileAttributes attrs;
        long initialSize;
        DateTime initialWriteUtc;
        try
        {
            var info = new FileInfo(path);
            attrs = info.Attributes;
            if ((attrs & FileAttributes.ReparsePoint) != 0 || info.LinkTarget is not null)
            {
                violations.Add(new GhostSocketTransferViolation(
                    GhostSocketTransferViolationKind.SymbolicLinkNotAllowed,
                    path,
                    $"Dowiązania symboliczne są zablokowane dla bezpośredniego transferu: {path}"));
                return;
            }
            if ((attrs & FileAttributes.Directory) != 0)
            {
                violations.Add(new GhostSocketTransferViolation(
                    GhostSocketTransferViolationKind.NotARegularFile,
                    path,
                    $"Katalogi nie są obsługiwane w bezpośrednim transferze: {path}"));
                return;
            }
            initialSize = info.Length;
            initialWriteUtc = info.LastWriteTimeUtc;
        }
        catch (Exception ex)
        {
            violations.Add(new GhostSocketTransferViolation(
                GhostSocketTransferViolationKind.FileUnreadable,
                path,
                $"Nie można odczytać atrybutów pliku: {path}. {ex.Message}"));
            return;
        }

        // Open for reading to confirm accessibility and detect concurrent modification (TOCTOU).
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            _ = fs.Length;
        }
        catch (Exception ex)
        {
            violations.Add(new GhostSocketTransferViolation(
                GhostSocketTransferViolationKind.FileUnreadable,
                path,
                $"Nie można otworzyć pliku do odczytu: {path}. {ex.Message}"));
            return;
        }

        try
        {
            var after = new FileInfo(path);
            if (after.Length != initialSize || after.LastWriteTimeUtc != initialWriteUtc)
            {
                violations.Add(new GhostSocketTransferViolation(
                    GhostSocketTransferViolationKind.FileChangedDuringValidation,
                    path,
                    $"Plik zmienił się podczas walidacji kolejki: {path}"));
                return;
            }
        }
        catch (Exception ex)
        {
            violations.Add(new GhostSocketTransferViolation(
                GhostSocketTransferViolationKind.FileUnreadable,
                path,
                $"Nie można zweryfikować pliku po odczycie: {path}. {ex.Message}"));
            return;
        }

        string fileName = Path.GetFileName(path);
        validFiles.Add(new GhostSocketTransferFile(path, fileName, initialSize, initialWriteUtc));
        totalBytes += initialSize;

        if (initialSize > GhostSocketTransferLimits.MaximumFileBytes)
        {
            violations.Add(new GhostSocketTransferViolation(
                GhostSocketTransferViolationKind.SingleFileTooLarge,
                path,
                $"'{fileName}' ma rozmiar {FormatBytes(initialSize)}; limit na plik to {FormatBytes(GhostSocketTransferLimits.MaximumFileBytes)}.",
                initialSize,
                GhostSocketTransferLimits.MaximumFileBytes));
        }
    }

    public static string FormatBytes(long bytes)
    {
        const double mib = 1024.0 * 1024.0;
        const double gib = 1024.0 * 1024.0 * 1024.0;
        if (bytes >= gib)
            return string.Create(CultureInfo.InvariantCulture, $"{bytes / gib:F2} GiB");
        return string.Create(CultureInfo.InvariantCulture, $"{bytes / mib:F2} MiB");
    }
}
