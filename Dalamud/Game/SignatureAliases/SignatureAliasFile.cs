using System.Collections.Generic;

namespace Dalamud.Game.SignatureAliases;

/// <summary>
/// Deserialization model for <c>UIRes/sigmap.json</c>.
/// </summary>
internal sealed class SignatureAliasFile
{
    /// <summary>Gets or sets the schema version of this file.</summary>
    public int SchemaVersion { get; set; }

    /// <summary>Gets or sets the game version this file is valid for.</summary>
    public string? GameVersion { get; set; }

    /// <summary>Gets or sets a monotonic revision number, for diagnostics.</summary>
    public int Revision { get; set; }

    /// <summary>Gets or sets the generation timestamp, for diagnostics.</summary>
    public string? GeneratedAt { get; set; }

    /// <summary>Gets or sets the source revisions, for diagnostics.</summary>
    public Dictionary<string, string>? Sources { get; set; }

    /// <summary>Gets or sets the entries in this file.</summary>
    public List<SignatureAliasFileEntry>? Entries { get; set; }
}

/// <summary>
/// Deserialization model for a single alias entry.
/// </summary>
internal sealed class SignatureAliasFileEntry
{
    /// <summary>Gets or sets the descriptive name of the entry.</summary>
    public string? Name { get; set; }

    /// <summary>Gets or sets the memory region, one of "text", "data" or "module".</summary>
    public string? Kind { get; set; }

    /// <summary>Gets or sets the signature the plugin asks for.</summary>
    public string? Global { get; set; }

    /// <summary>Gets or sets the signature that is valid in the current game binary.</summary>
    public string? Cn { get; set; }

    /// <summary>Gets or sets the origin of the entry, for diagnostics only.</summary>
    public string? Source { get; set; }

    /// <summary>Gets or sets whether exactly one match is required.</summary>
    public bool? Unique { get; set; }

    /// <summary>Gets or sets whether the entry may be used for static address resolution.</summary>
    public bool? StaticSafe { get; set; }

    /// <summary>Gets or sets the static address offset adjustment.</summary>
    public int? OffsetDelta { get; set; }

    /// <summary>Gets or sets the originating FFCS member name, for diagnostics only.</summary>
    public string? FfcsName { get; set; }

    /// <summary>Gets or sets a free-form note for maintainers.</summary>
    public string? Note { get; set; }

    /// <summary>Gets or sets the checks applied to the resolved address.</summary>
    public List<SignatureAliasFileCheck>? Checks { get; set; }
}

/// <summary>
/// Deserialization model for a single alias check.
/// </summary>
internal sealed class SignatureAliasFileCheck
{
    /// <summary>Gets or sets the offset from the resolved address.</summary>
    public int Offset { get; set; }

    /// <summary>Gets or sets the expected bytes, e.g. "0F" or "0F 84".</summary>
    public string? Bytes { get; set; }
}
