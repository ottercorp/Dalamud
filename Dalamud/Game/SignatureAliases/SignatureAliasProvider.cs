using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

using Serilog;

namespace Dalamud.Game.SignatureAliases;

/// <summary>
/// Loads and applies signature translations from <c>UIRes/sigmap.json</c>.
/// </summary>
/// <remarks>
/// This is deliberately independent from FFXIVClientStructs: the mapping data contains plain
/// signature strings, and lookups are exact string matches followed by a regular
/// <see cref="SigScanner"/> scan. FFCS only takes part in generating the data offline.
/// </remarks>
internal static class SignatureAliasProvider
{
    private const string AssetFolder = "UIRes";
    private const string AssetFileName = "sigmap.json";
    private const string LocalAssetFileName = "sigmap.local.json";

    private static readonly object SyncRoot = new();
    private static readonly ConcurrentDictionary<string, SignatureAliasFailure> Failures = new();

    private static volatile SignatureAliasMap map = SignatureAliasMap.Empty;
    private static volatile bool initialized;
    private static string? loadedPath;
    private static string? assetDirectory;
    private static string? workingDirectory;
    private static string? gameVersion;

    /// <summary>Gets a value indicating whether <see cref="Initialize"/> has been called.</summary>
    public static bool IsInitialized => initialized;

    /// <summary>Gets the currently loaded map.</summary>
    public static SignatureAliasMap Map => map;

    /// <summary>Gets the path the current map was loaded from.</summary>
    public static string? LoadedPath
    {
        get
        {
            lock (SyncRoot)
                return loadedPath;
        }
    }

    /// <summary>
    /// Initializes the provider. This must be called before any signature is scanned.
    /// </summary>
    /// <param name="assetDirectory">The Dalamud asset directory, may be null.</param>
    /// <param name="gameVersion">The game version of the running process.</param>
    /// <param name="workingDirectory">
    /// The Dalamud working directory, may be null. Files here take precedence over assets so that a
    /// local build can be tested without republishing assets.
    /// </param>
    public static void Initialize(string? assetDirectory, string? gameVersion, string? workingDirectory = null)
    {
        lock (SyncRoot)
        {
            initialized = true;
            SignatureAliasProvider.assetDirectory = assetDirectory;
            SignatureAliasProvider.workingDirectory = workingDirectory;
            SignatureAliasProvider.gameVersion = gameVersion;
            map = SignatureAliasMap.Empty;
            loadedPath = null;
            Failures.Clear();

            var path = FindAliasFile(workingDirectory, assetDirectory);
            if (path is null)
            {
                Log.Information(
                    "No signature alias file found (working: {Working}, assets: {Directory})",
                    workingDirectory ?? "<null>",
                    assetDirectory ?? "<null>");
#if DEBUG
                WriteDebugStatus(workingDirectory, assetDirectory, gameVersion, null, 0);
#endif
                return;
            }

            var loaded = SignatureAliasMap.LoadFromFile(path, gameVersion, out var error);
            if (loaded is null)
            {
                Log.Warning("Signature aliases at {Path} were ignored: {Error}", path, error);
#if DEBUG
                WriteDebugStatus(workingDirectory, assetDirectory, gameVersion, path, 0);
#endif
                return;
            }

            map = loaded;
            loadedPath = path;
            Log.Information(
                "Loaded {Count} signature aliases from {Path} for game version {Version}",
                loaded.Count,
                path,
                gameVersion);
#if DEBUG
            WriteDebugStatus(workingDirectory, assetDirectory, gameVersion, path, loaded.Count);
#endif
        }
    }

    /// <summary>
    /// Applies a manual reload. Only intended for Developer Mode diagnostics.
    /// </summary>
    public static void Reload()
    {
        string? directory;
        string? working;
        string? version;
        lock (SyncRoot)
        {
            if (!initialized)
                return;

            directory = assetDirectory;
            working = workingDirectory;
            version = gameVersion;
        }

        Initialize(directory, version, working);
    }

    /// <summary>
    /// Resolves the translation for a signature.
    /// </summary>
    /// <param name="signature">The signature a plugin asked for.</param>
    /// <param name="kind">The memory region the signature is used in.</param>
    /// <returns>The matching entry, or <see langword="null"/> when there is none.</returns>
    public static SignatureAliasEntry? Resolve(string? signature, SignatureAliasKind kind = SignatureAliasKind.Text)
    {
        var current = Map;
        if (current.Count == 0)
            return null;

        return current.TryResolve(signature, kind, out var entry) ? entry : null;
    }

    /// <summary>
    /// Records a signature alias failure. The first occurrence is logged with the requesting assembly.
    /// </summary>
    /// <param name="kind">The failure category.</param>
    /// <param name="requestedSignature">The signature a plugin asked for.</param>
    /// <param name="scannedSignature">The signature handed to the scanner.</param>
    /// <param name="entry">The alias entry, if an alias was used.</param>
    public static void ReportFailure(
        SignatureAliasFailureKind kind,
        string requestedSignature,
        string scannedSignature,
        SignatureAliasEntry? entry = null)
    {
        var requested = SignatureAliasSignature.Normalize(requestedSignature);
        var scanned = SignatureAliasSignature.Normalize(scannedSignature);
        var key = $"{kind}|{requested}|{scanned}|{entry?.Name}";

        var failure = Failures.GetOrAdd(
            key,
            _ => new SignatureAliasFailure
            {
                Kind = kind,
                RequestedSignature = requested,
                ScannedSignature = scanned,
                EntryName = entry?.Name,
                Caller = GetCallerAssemblyName(),
            });

        if (failure.Increment() != 1)
            return;

        if (entry is null)
        {
            Log.Warning(
                "Signature alias needed ({Kind}) for \"{Signature}\" from {Caller}; the signature was not found",
                kind,
                requested,
                failure.Caller ?? "unknown");
        }
        else
        {
            Log.Warning(
                "Signature alias failed ({Kind}) for {Entry}: \"{Requested}\" -> \"{Scanned}\" from {Caller}",
                kind,
                entry,
                requested,
                scanned,
                failure.Caller ?? "unknown");
        }
    }

    /// <summary>
    /// Gets a snapshot of all recorded failures.
    /// </summary>
    /// <returns>The failures, ordered by occurrence count.</returns>
    public static IReadOnlyList<SignatureAliasFailure> GetFailures() =>
        Failures.Values.OrderByDescending(x => x.Count).ToArray();

    /// <summary>
    /// Clears all state. Only intended for tests.
    /// </summary>
    internal static void ResetForTests()
    {
        lock (SyncRoot)
        {
            initialized = false;
            map = SignatureAliasMap.Empty;
            loadedPath = null;
            Failures.Clear();
        }
    }

    private static string? FindAliasFile(string? workingDirectory, string? assetDirectory)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(workingDirectory))
            {
                var workDir = new DirectoryInfo(workingDirectory).FullName;

                var local = Path.Combine(workDir, AssetFileName);
                if (File.Exists(local))
                    return local;

                var localUiRes = Path.Combine(workDir, AssetFolder, AssetFileName);
                if (File.Exists(localUiRes))
                    return localUiRes;
            }

            if (string.IsNullOrWhiteSpace(assetDirectory))
                return null;

            var directory = new DirectoryInfo(assetDirectory);

            // A local override next to the downloaded file, for debugging without republishing assets.
            var overrideFile = Path.Combine(directory.FullName, AssetFolder, LocalAssetFileName);
            if (File.Exists(overrideFile))
                return overrideFile;

            var normal = Path.Combine(directory.FullName, AssetFolder, AssetFileName);
            if (File.Exists(normal))
                return normal;
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Failed to look up signature alias file");
        }

        return null;
    }

    private static string? GetCallerAssemblyName()
    {
        try
        {
            var dalamudAssembly = typeof(SignatureAliasProvider).Assembly;
            var trace = new StackTrace(false);
            foreach (var frame in trace.GetFrames())
            {
                var assembly = frame.GetMethod()?.DeclaringType?.Assembly;
                if (assembly is null || assembly == dalamudAssembly)
                    continue;

                return assembly.GetName().Name;
            }
        }
        catch
        {
            // Diagnostics must never break scanning.
        }

        return null;
    }

#if DEBUG
    /// <summary>
    /// Writes the outcome of the last <see cref="Initialize"/> next to the Dalamud working directory,
    /// because log rotation can drop lines logged this early in startup.
    /// </summary>
    private static void WriteDebugStatus(
        string? workingDirectory,
        string? assetDirectory,
        string? gameVersion,
        string? loadedFrom,
        int count)
    {
        if (string.IsNullOrWhiteSpace(workingDirectory))
            return;

        try
        {
            File.WriteAllText(
                Path.Combine(workingDirectory, "sigalias.status.txt"),
                $"time: {DateTimeOffset.Now:O}{Environment.NewLine}" +
                $"working: {workingDirectory}{Environment.NewLine}" +
                $"assets: {assetDirectory ?? "<null>"}{Environment.NewLine}" +
                $"version: {gameVersion ?? "<null>"}{Environment.NewLine}" +
                $"loaded: {loadedFrom ?? "<none>"}{Environment.NewLine}" +
                $"entries: {count}{Environment.NewLine}");
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Failed to write signature alias debug status");
        }
    }
#endif
}
