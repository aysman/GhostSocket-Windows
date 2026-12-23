using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace GhostSocket.App.Services;

public static class StringsFileLoader
{
    public static readonly string[] SupportedLanguageCodes =
    [
        "en", "pl", "fr", "pt-BR", "ro", "tr"
    ];

    private static readonly Regex EntryRegex = new(
        "\"((?:\\\\.|[^\"\\\\])*)\"\\s*=\\s*\"((?:\\\\.|[^\"\\\\])*)\"\\s*;",
        RegexOptions.Compiled);

    private static readonly Regex BlockCommentRegex = new(
        @"/\*[\s\S]*?\*/",
        RegexOptions.Compiled);

    public static string GetLanguageCode(AppLanguage language) => language switch
    {
        AppLanguage.Polish => "pl",
        AppLanguage.French => "fr",
        _ => "en"
    };

    public static IReadOnlyDictionary<string, string> Load(string languageCode, string? localizationDirectory = null)
    {
        var dir = localizationDirectory
            ?? Path.Combine(AppContext.BaseDirectory, "Resources", "Localization");

        var result = new Dictionary<string, string>(StringComparer.Ordinal);

        // Fallback bazowy: en.strings
        var enPath = Path.Combine(dir, "en.strings");
        if (File.Exists(enPath))
        {
            foreach (var kv in ParseFile(enPath))
                result[kv.Key] = kv.Value;
        }

        if (!string.Equals(languageCode, "en", StringComparison.OrdinalIgnoreCase))
        {
            var targetPath = Path.Combine(dir, $"{languageCode}.strings");
            if (File.Exists(targetPath))
            {
                foreach (var kv in ParseFile(targetPath))
                    result[kv.Key] = kv.Value;
            }
        }

        return result;
    }

    public static IReadOnlyDictionary<string, string> ParseContent(string content)
    {
        var dict = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(content)) return dict;

        var withoutComments = BlockCommentRegex.Replace(content, string.Empty);
        foreach (Match match in EntryRegex.Matches(withoutComments))
        {
            var key = Unescape(match.Groups[1].Value);
            var value = Unescape(match.Groups[2].Value);
            dict[key] = value;
        }

        return dict;
    }

    public static IReadOnlyDictionary<string, string> ParseFile(string filePath)
    {
        var content = File.ReadAllText(filePath, Encoding.UTF8);
        return ParseContent(content);
    }

    private static string Unescape(string value)
    {
        if (!value.Contains('\\')) return value;

        var sb = new StringBuilder(value.Length);
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c == '\\' && i + 1 < value.Length)
            {
                char next = value[++i];
                sb.Append(next switch
                {
                    'n' => '\n',
                    'r' => '\r',
                    't' => '\t',
                    '"' => '"',
                    '\\' => '\\',
                    _ => next
                });
            }
            else
            {
                sb.Append(c);
            }
        }
        return sb.ToString();
    }
}