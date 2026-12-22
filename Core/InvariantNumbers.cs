using System;
using System.Globalization;
using Newtonsoft.Json.Linq;

namespace MTTextClient.Core;

/// <summary>
/// Culture-proof number text for values that go to the core. Under a decimal-comma
/// culture (ru-RU, de-DE, …) <c>JValue.ToString()</c> turns 1.4 into "1,4", which the
/// core then reads as 14 (PR #69 review point 5).
/// </summary>
public static class InvariantNumbers
{
    /// <summary>
    /// A JSON value as invariant text: numbers with '.', booleans as true/false, strings
    /// unchanged. Objects and arrays keep their JSON form.
    /// </summary>
    public static string Text(JToken? token)
    {
        if (token == null || token.Type == JTokenType.Null)
        {
            return string.Empty;
        }
        if (token is JValue value)
        {
            return value.Value switch
            {
                null => string.Empty,
                string s => s,
                IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
                _ => value.Value.ToString() ?? string.Empty,
            };
        }
        return token.ToString();
    }

    /// <summary>A sign, digits and one '.'; no thousands separator, no exponent.</summary>
    public const NumberStyles PLAIN_DECIMAL =
        NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite |
        NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;

    /// <summary>True when <paramref name="text"/> is a plain decimal number with '.' as separator.</summary>
    public static bool IsDecimal(string? text)
    {
        return !string.IsNullOrWhiteSpace(text)
            && decimal.TryParse(text, PLAIN_DECIMAL, CultureInfo.InvariantCulture, out _);
    }
}
