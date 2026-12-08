using System.Text;

namespace MeteoAgregat.Infrastructure.Geocoding;

// Українські назви порівнюються з обмеженою транслітерацією без вигаданих підстановок.
public static class UkrainianSearchText
{
    public static string? Alternative(string text)
    {
        if (
            text.Length < 3
            || !text.Any(c => c is >= 'А' and <= 'я' or 'Є' or 'є' or 'І' or 'і' or 'Ї' or 'ї' or 'Ґ' or 'ґ')
        )
            return null;
        // Транслітерація враховує початок слова та не підміняє результати геокодера.
        var result = new StringBuilder();
        var initial = true;
        var allUpper = text.Where(char.IsLetter).All(c => !char.IsLower(c));
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            var lower = char.ToLowerInvariant(c);
            string? value;
            if (lower == 'з' && i + 1 < text.Length && char.ToLowerInvariant(text[i + 1]) == 'г')
            {
                value = "zgh";
                i++;
            }
            else
                value = lower switch
                {
                    'а' => "a",
                    'б' => "b",
                    'в' => "v",
                    'г' => "h",
                    'ґ' => "g",
                    'д' => "d",
                    'е' => "e",
                    'є' => initial ? "ye" : "ie",
                    'ж' => "zh",
                    'з' => "z",
                    'и' => "y",
                    'і' => "i",
                    'ї' => initial ? "yi" : "i",
                    'й' => initial ? "y" : "i",
                    'к' => "k",
                    'л' => "l",
                    'м' => "m",
                    'н' => "n",
                    'о' => "o",
                    'п' => "p",
                    'р' => "r",
                    'с' => "s",
                    'т' => "t",
                    'у' => "u",
                    'ф' => "f",
                    'х' => "kh",
                    'ц' => "ts",
                    'ч' => "ch",
                    'ш' => "sh",
                    'щ' => "shch",
                    'ь' => "",
                    'ю' => initial ? "yu" : "iu",
                    'я' => initial ? "ya" : "ia",
                    _ => null,
                };
            if (value is not null)
            {
                if (char.IsUpper(c) && value.Length > 0)
                    value = allUpper ? value.ToUpperInvariant() : char.ToUpperInvariant(value[0]) + value[1..];
                result.Append(value);
                initial = false;
            }
            else if (c is '\'' or '’' or 'ʼ' or '‘')
            {
            }
            else
            {
                if (char.IsLetter(c) && !char.IsAsciiLetter(c))
                    return null;
                result.Append(c);
                initial = !char.IsLetterOrDigit(c);
            }
        }

        var alternative = result.ToString();
        return alternative == text ? null : alternative;
    }

    public static int MatchRank(string? name, string query)
    {
        var left = Key(name ?? "");
        var right = Key(query);
        if (left.Length == 0 || right.Length == 0)
            return 4;
        if (left == right)
            return 0;
        // Точний транслітерований збіг має пріоритет над частковим збігом назви.
        var latinName = Key(Alternative(name ?? "") ?? name ?? "");
        var latinQuery = Key(Alternative(query) ?? query);
        if (latinQuery.Length != 0 && latinName == latinQuery)
            return 1;
        if (left.StartsWith(right, StringComparison.Ordinal))
            return 2;
        return latinQuery.Length != 0 && latinName.StartsWith(latinQuery, StringComparison.Ordinal) ? 3 : 4;
    }

    private static string Key(string text) =>
        string.Concat(text.Normalize(NormalizationForm.FormC).Where(char.IsLetterOrDigit)).ToLowerInvariant();
}
