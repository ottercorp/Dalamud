using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Dalamud.Game.SignatureAliases;

/// <summary>
/// The memory region a signature alias applies to.
/// </summary>
internal enum SignatureAliasKind
{
    /// <summary>The .text section, used by <see cref="SigScanner.ScanText"/>.</summary>
    Text,

    /// <summary>The .data section, used by <see cref="SigScanner.ScanData"/>.</summary>
    Data,

    /// <summary>The whole module, used by <see cref="SigScanner.ScanModule"/>.</summary>
    Module,
}

/// <summary>
/// A byte check evaluated against a resolved alias address.
/// </summary>
internal readonly struct SignatureAliasCheck
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SignatureAliasCheck"/> struct.
    /// </summary>
    /// <param name="offset">Offset from the address resolved by <see cref="SigScanner.ScanText"/>.</param>
    /// <param name="bytes">The bytes expected at that offset.</param>
    public SignatureAliasCheck(int offset, byte[] bytes)
    {
        this.Offset = offset;
        this.Bytes = bytes;
    }

    /// <summary>Gets the offset from the resolved address.</summary>
    public int Offset { get; }

    /// <summary>Gets the expected bytes.</summary>
    public IReadOnlyList<byte> Bytes { get; }

    /// <summary>
    /// Checks whether the expected bytes are present at the given address.
    /// </summary>
    /// <param name="address">The address to inspect.</param>
    /// <returns>Whether all expected bytes match.</returns>
    public bool Matches(nint address)
    {
        if (this.Bytes.Count == 0)
            return true;

        try
        {
            var current = address + this.Offset;
            foreach (var expected in this.Bytes)
            {
                if (Marshal.ReadByte(current) != expected)
                    return false;

                current += 1;
            }

            return true;
        }
        catch
        {
            return false;
        }
    }
}

/// <summary>
/// A single signature translation, mapping a signature used by a plugin to the signature
/// that is valid in the current game binary.
/// </summary>
internal sealed class SignatureAliasEntry
{
    /// <summary>Gets the descriptive name of this entry, used for auditing and diagnostics.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the memory region this entry applies to.</summary>
    public SignatureAliasKind Kind { get; init; } = SignatureAliasKind.Text;

    /// <summary>Gets the normalized signature the plugin asks for.</summary>
    public string Global { get; init; } = string.Empty;

    /// <summary>Gets the normalized signature handed to the scanner.</summary>
    public string Cn { get; init; } = string.Empty;

    /// <summary>Gets the origin of this entry, for diagnostics only.</summary>
    public string Source { get; init; } = "manual";

    /// <summary>Gets a value indicating whether exactly one match is required.</summary>
    public bool Unique { get; init; } = true;

    /// <summary>Gets a value indicating whether this entry may be used for static address resolution.</summary>
    public bool StaticSafe { get; init; }

    /// <summary>Gets the offset adjustment applied to static address resolution, if known.</summary>
    public int OffsetDelta { get; init; }

    /// <summary>Gets checks applied to the resolved address.</summary>
    public IReadOnlyList<SignatureAliasCheck> Checks { get; init; } = [];

    /// <summary>Gets a free-form note for maintainers.</summary>
    public string Note { get; init; } = string.Empty;

    /// <summary>
    /// Validates all <see cref="Checks"/> against an address.
    /// </summary>
    /// <param name="address">The address resolved by the scanner.</param>
    /// <returns>Whether every check passed.</returns>
    public bool Validate(nint address)
    {
        for (var i = 0; i < this.Checks.Count; i++)
        {
            if (!this.Checks[i].Matches(address))
                return false;
        }

        return true;
    }

    /// <inheritdoc/>
    public override string ToString() => string.IsNullOrEmpty(this.Name) ? this.Global : this.Name;
}
