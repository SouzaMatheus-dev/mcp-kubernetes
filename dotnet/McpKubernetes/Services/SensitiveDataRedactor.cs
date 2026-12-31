using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace McpKubernetes.Services;

public static partial class SensitiveDataRedactor
{
    public const string Marker = "[redigido]";

    public static string Redact(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value ?? string.Empty;
        }

        var text = value;
        text = Jwt().Replace(text, Marker);
        text = Bearer().Replace(text, "$1 " + Marker);
        text = Basic().Replace(text, "$1 " + Marker);
        text = ConnectionString().Replace(text, "$1=" + Marker);
        text = SecretAssign().Replace(text, "$1=" + Marker);
        text = YamlSecretValue().Replace(text, "$1" + Marker);
        text = JsonSecretValue().Replace(text, "$1\"" + Marker + "\"");
        text = CpfPunct().Replace(text, "***.***.***-**");
        text = CnpjPunct().Replace(text, "**.***.***/****-**");
        text = Email().Replace(text, Marker);
        text = Phone().Replace(text, Marker);
        text = CardGrouped().Replace(text, Marker);
        return Digits().Replace(text, MaskDigits);
    }

    public static string RedactJson(JsonElement element)
    {
        var node = JsonNode.Parse(element.GetRawText());
        RedactNode(node, parentName: null);
        var json = node?.ToJsonString(new JsonSerializerOptions { WriteIndented = false }) ?? "{}";
        return Redact(json);
    }

    public static string RedactYaml(string yaml)
    {
        if (string.IsNullOrEmpty(yaml))
        {
            return yaml;
        }

        var withoutManaged = ManagedFieldsBlock().Replace(yaml, "");
        return Redact(withoutManaged);
    }

    private static void RedactNode(JsonNode? node, string? parentName)
    {
        switch (node)
        {
            case JsonObject obj:
                obj.Remove("managedFields");
                foreach (var property in obj.ToList())
                {
                    if (property.Value is JsonValue value && value.TryGetValue<string>(out var text))
                    {
                        if (IsSensitiveName(property.Key) || LooksLikeSecret(text))
                        {
                            obj[property.Key] = Marker;
                            continue;
                        }

                        obj[property.Key] = Redact(text);
                        continue;
                    }

                    if (property.Key.Equals("env", StringComparison.OrdinalIgnoreCase) && property.Value is JsonArray env)
                    {
                        RedactEnv(env);
                        continue;
                    }

                    RedactNode(property.Value, property.Key);
                }

                break;
            case JsonArray array:
                for (var i = 0; i < array.Count; i++)
                {
                    if (array[i] is JsonValue value && value.TryGetValue<string>(out var text))
                    {
                        array[i] = IsSensitiveName(parentName) ? Marker : Redact(text);
                        continue;
                    }

                    RedactNode(array[i], parentName);
                }

                break;
        }
    }

    private static void RedactEnv(JsonArray env)
    {
        foreach (var item in env.OfType<JsonObject>())
        {
            var name = item["name"]?.GetValue<string>() ?? "";
            if (item["value"] is JsonValue && (IsSensitiveName(name) || LooksLikeSecret(item["value"]!.ToString())))
            {
                item["value"] = Marker;
            }
            else if (item["value"] is JsonValue value && value.TryGetValue<string>(out var text))
            {
                item["value"] = Redact(text);
            }

            RedactNode(item["valueFrom"], "valueFrom");
        }
    }

    internal static bool IsSensitiveName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        var normalized = name.Replace("-", "", StringComparison.Ordinal)
            .Replace("_", "", StringComparison.Ordinal)
            .ToLowerInvariant();
        return normalized.Contains("password", StringComparison.Ordinal)
            || normalized.Contains("passwd", StringComparison.Ordinal)
            || normalized.Contains("pwd", StringComparison.Ordinal)
            || normalized.Contains("secret", StringComparison.Ordinal)
            || normalized.Contains("token", StringComparison.Ordinal)
            || normalized.Contains("apikey", StringComparison.Ordinal)
            || normalized.Contains("accesskey", StringComparison.Ordinal)
            || normalized.Contains("secretkey", StringComparison.Ordinal)
            || normalized.Contains("connectionstring", StringComparison.Ordinal)
            || normalized.Contains("credential", StringComparison.Ordinal)
            || normalized.Contains("authorization", StringComparison.Ordinal)
            || normalized is "key" or "senha";
    }

    private static bool LooksLikeSecret(string? text) =>
        !string.IsNullOrWhiteSpace(text) &&
        (Jwt().IsMatch(text) || Bearer().IsMatch(text) || ConnectionString().IsMatch(text));

    private static string MaskDigits(Match match)
    {
        var digits = match.Value;
        if (digits.Length == 11 && IsCpf(digits))
        {
            return "***.***.***-**";
        }

        if (digits.Length == 14 && IsCnpj(digits))
        {
            return "**.***.***/****-**";
        }

        if (digits.Length == 16 && IsLuhn(digits))
        {
            return Marker;
        }

        return digits;
    }

    private static bool IsCpf(string digits)
    {
        if (digits.Length != 11 || AllSame(digits))
        {
            return false;
        }

        return Check(digits, 9, 10) && Check(digits, 10, 11);
    }

    private static bool Check(string digits, int length, int weightStart)
    {
        var sum = 0;
        for (var i = 0; i < length; i++)
        {
            sum += (digits[i] - '0') * (weightStart - i);
        }

        var rest = sum % 11;
        var digit = rest < 2 ? 0 : 11 - rest;
        return digit == digits[length] - '0';
    }

    private static bool IsCnpj(string digits)
    {
        if (digits.Length != 14 || AllSame(digits))
        {
            return false;
        }

        return CheckWeights(digits, [5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2], 12)
            && CheckWeights(digits, [6, 5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2], 13);
    }

    private static bool CheckWeights(string digits, int[] weights, int length)
    {
        var sum = 0;
        for (var i = 0; i < length; i++)
        {
            sum += (digits[i] - '0') * weights[i];
        }

        var rest = sum % 11;
        var digit = rest < 2 ? 0 : 11 - rest;
        return digit == digits[length] - '0';
    }

    private static bool IsLuhn(string digits)
    {
        var sum = 0;
        var alternate = false;
        for (var i = digits.Length - 1; i >= 0; i--)
        {
            var n = digits[i] - '0';
            if (alternate)
            {
                n *= 2;
                if (n > 9)
                {
                    n -= 9;
                }
            }

            sum += n;
            alternate = !alternate;
        }

        return sum > 0 && sum % 10 == 0;
    }

    private static bool AllSame(string digits)
    {
        for (var i = 1; i < digits.Length; i++)
        {
            if (digits[i] != digits[0])
            {
                return false;
            }
        }

        return true;
    }

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\b")]
    private static partial Regex Jwt();

    [GeneratedRegex(@"(?i)\b(bearer)\s+[A-Za-z0-9\-._~+/]+=*")]
    private static partial Regex Bearer();

    [GeneratedRegex(@"(?i)\b(basic)\s+[A-Za-z0-9\-._~+/]+=*")]
    private static partial Regex Basic();

    [GeneratedRegex(@"(?i)\b(password|passwd|pwd|senha|token|secret|api[_-]?key|access[_-]?key|secret[_-]?key|connectionstring|client_secret)\b\s*[:=]\s*[^;\s,""']+")]
    private static partial Regex SecretAssign();

    [GeneratedRegex(@"(?i)((?:server|data source|host)=[^;]+;(?:[^;]*;)?(?:password|pwd)=)[^;]+")]
    private static partial Regex ConnectionString();

    [GeneratedRegex(@"(?im)^(\s*(?:password|passwd|pwd|senha|token|secret|api[_-]?key|access[_-]?key|secret[_-]?key|connectionstring)\s*:\s*)(.+)$")]
    private static partial Regex YamlSecretValue();

    [GeneratedRegex(@"(?i)(""(?:password|passwd|pwd|senha|token|secret|api[_-]?key|access[_-]?key|secret[_-]?key|connectionstring)""\s*:\s*)""[^""]*""")]
    private static partial Regex JsonSecretValue();

    [GeneratedRegex(@"\b\d{3}\.\d{3}\.\d{3}-\d{2}\b")]
    private static partial Regex CpfPunct();

    [GeneratedRegex(@"\b\d{2}\.\d{3}\.\d{3}/\d{4}-\d{2}\b")]
    private static partial Regex CnpjPunct();

    [GeneratedRegex(@"(?i)\b[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}\b")]
    private static partial Regex Email();

    [GeneratedRegex(@"(?:\+55\s?)?\([1-9]{2}\)\s*9?\d{4}-?\d{4}\b|(?:\+55\s)[1-9]{2}\s?9\d{8}\b|\b[1-9]{2}\s9\d{4}-\d{4}\b")]
    private static partial Regex Phone();

    [GeneratedRegex(@"\b(?:\d{4}[ -]){3}\d{4}\b")]
    private static partial Regex CardGrouped();

    [GeneratedRegex(@"\b(?:\d{16}|\d{14}|\d{11})\b")]
    private static partial Regex Digits();

    [GeneratedRegex(@"(?ms)^\s*managedFields:\s*\n(?:\s+.*\n?)*")]
    private static partial Regex ManagedFieldsBlock();
}
