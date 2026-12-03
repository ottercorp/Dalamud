using System;
using System.Globalization;
using System.Linq;

namespace Dalamud.Game.SignatureAliases;

/// <summary>
/// Helpers for normalizing and comparing signature strings.
/// </summary>
internal static class SignatureAliasSignature
{
    /// <summary>
    /// Normalizes a signature so that it can be used as a lookup key and passed to
    /// <see cref="SigScanner.ScanText"/>.
    /// </summary>
    /// <param name="signature">The signature to normalize.</param>
    /// <returns>A single-space separated, upper case signature, or an empty string.</returns>
    public static string Normalize(string? signature)
    {
        if (string.IsNullOrWhiteSpace(signature))
            return string.Empty;

        var tokens = signature.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < tokens.Length; i++)
        {
            var token = tokens[i].ToUpperInvariant();
            tokens[i] = token switch
            {
                "**" or "?" or "??" => "??",
                _ => token,
            };
        }

        return string.Join(' ', tokens);
    }

    /// <summary>
    /// Parses a byte sequence such as "0F", "0F 84" or "0F84" used by alias checks.
    /// </summary>
    /// <param name="value">The textual byte sequence.</param>
    /// <param name="bytes">The parsed bytes.</param>
    /// <returns>Whether the value could be parsed.</returns>
    public static bool TryParseBytes(string? value, out byte[] bytes)
    {
        bytes = [];

        if (string.IsNullOrWhiteSpace(value))
            return false;

        var compact = new string(value.Where(c => !char.IsWhiteSpace(c)).ToArray());
        if (compact.Length == 0 || compact.Length % 2 != 0)
            return false;

        var result = new byte[compact.Length / 2];
        for (var i = 0; i < result.Length; i++)
        {
            if (!byte.TryParse(compact.AsSpan(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out result[i]))
                return false;
        }

        bytes = result;
        return true;
    }
}
