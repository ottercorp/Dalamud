using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Newtonsoft.Json;

using Serilog;

namespace Dalamud.Game.SignatureAliases;

/// <summary>
/// An immutable set of signature translations, indexed by the signature a plugin asks for.
/// </summary>
internal sealed class SignatureAliasMap
{
    /// <summary>The schema version this build understands.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>The maximum accepted size of a signature alias file.</summary>
    public const long MaxFileSize = 8 * 1024 * 1024;

    private readonly Dictionary<(SignatureAliasKind Kind, string Signature), SignatureAliasEntry> entries;

    private SignatureAliasMap(Dictionary<(SignatureAliasKind Kind, string Signature), SignatureAliasEntry> entries)
    {
        this.entries = entries;
    }

    /// <summary>Gets an empty map.</summary>
    public static SignatureAliasMap Empty { get; } = new([]);

    /// <summary>Gets the number of entries in this map.</summary>
    public int Count => this.entries.Count;

    /// <summary>Gets all entries in this map.</summary>
    public IReadOnlyCollection<SignatureAliasEntry> Entries => this.entries.Values;

    /// <summary>
    /// Loads a map from a signature alias file.
    /// </summary>
    /// <param name="json">The raw JSON content.</param>
    /// <param name="currentGameVersion">The game version of the running process.</param>
    /// <param name="error">The reason the file was rejected, if any.</param>
    /// <returns>The loaded map, or <see langword="null"/> when the file must not be used.</returns>
    public static SignatureAliasMap? LoadFromJson(string json, string? currentGameVersion, out string? error)
    {
        error = null;

        SignatureAliasFile? file;
        try
        {
            file = JsonConvert.DeserializeObject<SignatureAliasFile>(json);
        }
        catch (Exception ex)
        {
            error = $"invalid JSON: {ex.Message}";
            return null;
        }

        if (file is null)
        {
            error = "file is empty";
            return null;
        }

        if (file.SchemaVersion != CurrentSchemaVersion)
        {
            error = $"unsupported schemaVersion {file.SchemaVersion}, expected {CurrentSchemaVersion}";
            return null;
        }

        if (!string.IsNullOrWhiteSpace(file.GameVersion) &&
            !string.IsNullOrWhiteSpace(currentGameVersion) &&
            !string.Equals(file.GameVersion.Trim(), currentGameVersion.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            error = $"file targets game version {file.GameVersion}, running {currentGameVersion}";
            return null;
        }

        var dict = new Dictionary<(SignatureAliasKind Kind, string Signature), SignatureAliasEntry>();
        foreach (var dto in file.Entries ?? [])
        {
            var global = SignatureAliasSignature.Normalize(dto.Global);
            var cn = SignatureAliasSignature.Normalize(dto.Cn);
            if (global.Length == 0 || cn.Length == 0)
            {
                Log.Warning("Signature alias entry {Name} is missing a global or replacement signature", dto.Name);
                continue;
            }

            if (!TryParseKind(dto.Kind, out var kind))
            {
                Log.Warning("Signature alias entry {Name} has an unknown kind {Kind}", dto.Name, dto.Kind);
                continue;
            }

            var checks = new List<SignatureAliasCheck>();
            var checksValid = true;
            foreach (var checkDto in dto.Checks ?? [])
            {
                if (!SignatureAliasSignature.TryParseBytes(checkDto.Bytes, out var bytes))
                {
                    Log.Warning(
                        "Signature alias entry {Name} has an unparsable check {Bytes}; dropping the entry",
                        dto.Name,
                        checkDto.Bytes);
                    checksValid = false;
                    break;
                }

                checks.Add(new SignatureAliasCheck(checkDto.Offset, bytes));
            }

            if (!checksValid)
                continue;

            var entry = new SignatureAliasEntry
            {
                Name = string.IsNullOrWhiteSpace(dto.Name) ? string.Empty : dto.Name.Trim(),
                Kind = kind,
                Global = global,
                Cn = cn,
                Source = string.IsNullOrWhiteSpace(dto.Source) ? "manual" : dto.Source.Trim(),
                Unique = dto.Unique ?? true,
                StaticSafe = dto.StaticSafe ?? false,
                OffsetDelta = dto.OffsetDelta ?? 0,
                Checks = checks,
                Note = dto.Note ?? string.Empty,
            };

            if (!dict.TryAdd((kind, global), entry))
            {
                Log.Warning(
                    "Duplicate signature alias for \"{Signature}\" ({Kind}); keeping the first entry",
                    global,
                    kind);
            }
        }

        return new SignatureAliasMap(dict);
    }

    /// <summary>
    /// Loads a map from a file on disk.
    /// </summary>
    /// <param name="path">The file to load.</param>
    /// <param name="currentGameVersion">The game version of the running process.</param>
    /// <param name="error">The reason the file was rejected, if any.</param>
    /// <returns>The loaded map, or <see langword="null"/> when the file must not be used.</returns>
    public static SignatureAliasMap? LoadFromFile(string path, string? currentGameVersion, out string? error)
    {
        error = null;

        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                error = "file does not exist";
                return null;
            }

            if (info.Length > MaxFileSize)
            {
                error = $"file is too large ({info.Length} bytes)";
                return null;
            }

            return LoadFromJson(File.ReadAllText(path), currentGameVersion, out error);
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return null;
        }
    }

    /// <summary>
    /// Looks up the translation for a signature.
    /// </summary>
    /// <param name="signature">The signature a plugin asked for.</param>
    /// <param name="kind">The memory region the signature is used in.</param>
    /// <param name="entry">The matching entry, if any.</param>
    /// <returns>Whether a translation exists.</returns>
    public bool TryResolve(string? signature, SignatureAliasKind kind, out SignatureAliasEntry entry)
    {
        entry = null!;

        if (this.entries.Count == 0)
            return false;

        var normalized = SignatureAliasSignature.Normalize(signature);
        if (normalized.Length == 0)
            return false;

        if (!this.entries.TryGetValue((kind, normalized), out var found))
            return false;

        entry = found;
        return true;
    }

    /// <summary>
    /// Gets all entries for diagnostics.
    /// </summary>
    /// <returns>A snapshot of the entries.</returns>
    public IReadOnlyList<SignatureAliasEntry> Snapshot() => this.entries.Values.OrderBy(x => x.Name).ToArray();

    private static bool TryParseKind(string? value, out SignatureAliasKind kind)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            kind = SignatureAliasKind.Text;
            return true;
        }

        return Enum.TryParse(value.Trim(), true, out kind);
    }
}
