using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Markup;
using Mystral.Configuration;

namespace Mystral;

public sealed class TranslateExtension(string key) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) => Loc.Get(key);
}

internal static class Loc
{
    internal sealed record Language(string Code, string Name);

    private static readonly Dictionary<string, string> English = ReadEnglish();
    private static readonly Dictionary<string, Pack> Packs = new(StringComparer.OrdinalIgnoreCase);
    private static IReadOnlyDictionary<string, string> _current = English;

    private sealed record Pack(string Name, Dictionary<string, string> Strings);

    public static string UserDirectory => Path.Combine(AppMetadata.LocalApplicationDataDirectory, "Languages");

    public static IEnumerable<Language> Languages => Packs
        .Select(pair => new Language(pair.Key, pair.Value.Name))
        .OrderBy(language => language.Code != "en")
        .ThenBy(language => language.Code, StringComparer.Ordinal);

    public static string Resolve(string? code) =>
        Packs.Keys.FirstOrDefault(key => string.Equals(code, key, StringComparison.OrdinalIgnoreCase)) ?? "en";

    // Load once, before any windows or playback services initialize their text.
    public static void Initialize(string? code, string? directory = null, string? overrides = null)
    {
        directory ??= Path.Combine(AppContext.BaseDirectory, "Languages");
        Packs.Clear();
        Packs["en"] = new("English", new(English));
        LoadDirectory(directory);
        if (overrides is not null)
        {
            LoadDirectory(overrides);
        }

        var strings = new Dictionary<string, string>(Packs["en"].Strings);
        foreach (var (key, text) in Packs[Resolve(code)].Strings)
        {
            strings[key] = text;
        }
        _current = strings;
    }

    private static void LoadDirectory(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }

        try
        {
            foreach (var file in Directory.EnumerateFiles(directory, "*.json"))
            {
                try
                {
                    var pack = JsonSerializer.Deserialize<Pack>(File.ReadAllText(file));
                    if (pack?.Strings is null || string.IsNullOrWhiteSpace(pack.Name))
                    {
                        continue;
                    }

                    var id = Path.GetFileNameWithoutExtension(file);
                    var strings = Packs.TryGetValue(id, out var existing) ? existing.Strings : new Dictionary<string, string>();
                    Apply(strings, pack.Strings);
                    Packs[id] = new(pack.Name, strings);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
                {
                    // One unreadable translation must not hide the other languages.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The built-in English copy also works without the Languages directory.
        }
    }

    private static Stream OpenEnglish() => typeof(Loc).Assembly.GetManifestResourceStream("Mystral.English.json")!;

    private static Dictionary<string, string> ReadEnglish()
    {
        using var stream = OpenEnglish();
        return JsonSerializer.Deserialize<Pack>(stream)!.Strings;
    }

    public static void PrepareUserDirectory()
    {
        Directory.CreateDirectory(UserDirectory);
        var template = Path.Combine(UserDirectory, "en.json.example");
        if (!File.Exists(template))
        {
            using var source = OpenEnglish();
            using var output = new FileStream(template, FileMode.CreateNew, FileAccess.Write);
            source.CopyTo(output);
        }
    }

    private static void Apply(Dictionary<string, string> target, Dictionary<string, string> source)
    {
        foreach (var (key, value) in source)
        {
            if (English.TryGetValue(key, out var original) && !string.IsNullOrWhiteSpace(value)
                && HasMatchingPlaceholders(original, value))
            {
                target[key] = value;
            }
        }
    }

    // Translators may reorder arguments, but cannot introduce format specifiers or change indices.
    internal static bool HasMatchingPlaceholders(string original, string translation)
    {
        if (!original.Contains('{'))
        {
            return !translation.Contains('{') && !translation.Contains('}');
        }

        static IEnumerable<string> Tokens(string text) =>
            Regex.Matches(text, @"\{\d+(?::[^{}]+)?\}|[{}]").Select(m => m.Value).Order(StringComparer.Ordinal);

        return Tokens(original).SequenceEqual(Tokens(translation));
    }

    public static string Get(string key) => _current.TryGetValue(key, out var text) ? text : key;

    public static string Get(string key, params object?[] args) => string.Format(Get(key), args);
}
