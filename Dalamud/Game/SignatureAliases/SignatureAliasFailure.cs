using System;
using System.Threading;

namespace Dalamud.Game.SignatureAliases;

/// <summary>
/// The category of a signature alias failure, used to decide how the mapping data should be fixed.
/// </summary>
internal enum SignatureAliasFailureKind
{
    /// <summary>No alias exists and the signature could not be found; consider adding an entry.</summary>
    UnmappedNotFound,

    /// <summary>An alias exists but its replacement signature could not be found; the entry is stale.</summary>
    MappedNotFound,

    /// <summary>An alias resolved an address but its checks failed; the entry needs manual review.</summary>
    MappedCheckFailed,

    /// <summary>An alias expected a single match but found several; the entry needs manual review.</summary>
    MappedAmbiguous,
}

/// <summary>
/// A recorded signature alias failure.
/// </summary>
internal sealed class SignatureAliasFailure
{
    private int count;

    /// <summary>Gets the failure category.</summary>
    public required SignatureAliasFailureKind Kind { get; init; }

    /// <summary>Gets the signature a plugin asked for.</summary>
    public required string RequestedSignature { get; init; }

    /// <summary>Gets the signature handed to the scanner.</summary>
    public required string ScannedSignature { get; init; }

    /// <summary>Gets the alias entry name, if an alias was used.</summary>
    public string? EntryName { get; init; }

    /// <summary>Gets the assembly that requested the signature.</summary>
    public string? Caller { get; init; }

    /// <summary>Gets the time this failure was first seen.</summary>
    public DateTimeOffset FirstSeen { get; } = DateTimeOffset.Now;

    /// <summary>Gets how many times this failure occurred.</summary>
    public int Count => Volatile.Read(ref this.count);

    /// <summary>Increments the occurrence counter.</summary>
    /// <returns>The new count.</returns>
    public int Increment() => Interlocked.Increment(ref this.count);
}
