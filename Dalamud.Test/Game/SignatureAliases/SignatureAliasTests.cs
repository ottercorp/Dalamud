using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

using Dalamud.Game;
using Dalamud.Game.SignatureAliases;

using Xunit;

namespace Dalamud.Test.Game.SignatureAliases;

public class SignatureAliasTests : IDisposable
{
    private const string GameVersion = "2026.11.25.0000.0000";

    private readonly string root = Path.Combine(Path.GetTempPath(), "dalamud-sigalias-" + Guid.NewGuid().ToString("N"));

    public SignatureAliasTests()
    {
        Directory.CreateDirectory(this.root);
    }

    [Theory]
    [InlineData("48 8d 73 70 bb ?? 00 00 00", "48 8D 73 70 BB ?? 00 00 00")]
    [InlineData("  48   8D 73 70  ", "48 8D 73 70")]
    [InlineData("48 8D 73 70 ** 00", "48 8D 73 70 ?? 00")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void NormalizesSignatures(string? input, string expected) =>
        Assert.Equal(expected, SignatureAliasSignature.Normalize(input));

    [Theory]
    [InlineData("0F", new byte[] { 0x0F })]
    [InlineData("0f 84", new byte[] { 0x0F, 0x84 })]
    [InlineData("0F84", new byte[] { 0x0F, 0x84 })]
    public void ParsesCheckBytes(string input, byte[] expected)
    {
        Assert.True(SignatureAliasSignature.TryParseBytes(input, out var bytes));
        Assert.Equal(expected, bytes);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("0G")]
    [InlineData("0F 8")]
    public void RejectsInvalidCheckBytes(string input) =>
        Assert.False(SignatureAliasSignature.TryParseBytes(input, out _));

    [Fact]
    public void LoadsAndResolvesEntries()
    {
        var map = SignatureAliasMap.LoadFromJson(this.CreateFile(), GameVersion, out var error);

        Assert.Null(error);
        Assert.NotNull(map);
        Assert.Equal(2, map!.Count);

        Assert.True(map.TryResolve("48 8d 73 70 bb ?? 00 00 00", SignatureAliasKind.Text, out var qolbar));
        Assert.Equal("48 8D 77 70 BF ?? 00 00 00", qolbar.Cn);
        Assert.Equal("manual-raw", qolbar.Source);
        Assert.True(qolbar.Unique);
        Assert.Single(qolbar.Checks);

        Assert.False(map.TryResolve("E9 ?? ?? ?? ?? 48 8B 41 ?? C3", SignatureAliasKind.Data, out _));
    }

    [Fact]
    public void RejectsMismatchedGameVersion()
    {
        var map = SignatureAliasMap.LoadFromJson(this.CreateFile(), "2026.10.01.0000.0000", out var error);

        Assert.Null(map);
        Assert.Contains("game version", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RejectsUnknownSchemaVersion()
    {
        var json = this.CreateFile().Replace("\"schemaVersion\": 1", "\"schemaVersion\": 99");
        var map = SignatureAliasMap.LoadFromJson(json, GameVersion, out var error);

        Assert.Null(map);
        Assert.Contains("schemaVersion", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void KeepsFirstDuplicate()
    {
        var json = """
                   {
                     "schemaVersion": 1,
                     "gameVersion": "2026.11.25.0000.0000",
                     "entries": [
                       { "name": "first", "global": "AA BB", "cn": "CC DD" },
                       { "name": "second", "global": "AA BB", "cn": "EE FF" }
                     ]
                   }
                   """;

        var map = SignatureAliasMap.LoadFromJson(json, GameVersion, out _);

        Assert.NotNull(map);
        Assert.Single(map!.Entries);
        Assert.True(map.TryResolve("AA BB", SignatureAliasKind.Text, out var entry));
        Assert.Equal("first", entry.Name);
        Assert.Equal("CC DD", entry.Cn);
    }

    [Fact]
    public void SkipsEntriesWithUnparsableChecks()
    {
        var json = """
                   {
                     "schemaVersion": 1,
                     "entries": [
                       { "global": "AA BB", "cn": "CC DD", "checks": [ { "offset": 1, "bytes": "ZZ" } ] },
                       { "global": "11 22", "cn": "33 44" }
                     ]
                   }
                   """;

        var map = SignatureAliasMap.LoadFromJson(json, GameVersion, out _);

        Assert.NotNull(map);
        Assert.Single(map!.Entries);
        Assert.False(map.TryResolve("AA BB", SignatureAliasKind.Text, out _));
        Assert.True(map.TryResolve("11 22", SignatureAliasKind.Text, out _));
    }

    [Fact]
    public void ValidatesChecksAgainstMemory()
    {
        var entry = new SignatureAliasEntry
        {
            Global = "AA",
            Cn = "BB",
            Checks = [new SignatureAliasCheck(2, [0x0F])],
        };

        var memory = Marshal.AllocHGlobal(16);
        try
        {
            Marshal.WriteByte(memory, 0, 0x90);
            Marshal.WriteByte(memory, 2, 0x0F);

            Assert.True(entry.Validate(memory));

            Marshal.WriteByte(memory, 2, 0x10);
            Assert.False(entry.Validate(memory));
        }
        finally
        {
            Marshal.FreeHGlobal(memory);
        }
    }

    [Fact]
    public void ProviderIsNoOpBeforeInitialization()
    {
        SignatureAliasProvider.ResetForTests();

        Assert.False(SignatureAliasProvider.IsInitialized);
        Assert.Null(SignatureAliasProvider.Resolve("48 8D 73 70 BB ?? 00 00 00"));
    }

    [Fact]
    public void ProviderLoadsFromAssetDirectory()
    {
        SignatureAliasProvider.ResetForTests();
        var assets = Path.Combine(this.root, "assets");
        Write(Path.Combine(assets, "UIRes", "sigmap.json"), this.CreateFile());

        SignatureAliasProvider.Initialize(assets, GameVersion);

        var entry = SignatureAliasProvider.Resolve("48 8d 73 70 bb ?? 00 00 00");
        Assert.NotNull(entry);
        Assert.Equal("48 8D 77 70 BF ?? 00 00 00", entry!.Cn);
    }

    [Fact]
    public void ProviderPrefersLocalOverride()
    {
        SignatureAliasProvider.ResetForTests();
        var assets = Path.Combine(this.root, "assets");
        Write(Path.Combine(assets, "UIRes", "sigmap.json"), this.CreateFile());
        Write(
            Path.Combine(assets, "UIRes", "sigmap.local.json"),
            """
            {
              "schemaVersion": 1,
              "gameVersion": "2026.11.25.0000.0000",
              "entries": [
                { "global": "48 8D 73 70 BB ?? 00 00 00", "cn": "48 8D 77 70 BF ?? 00 00 00" }
              ]
            }
            """);

        SignatureAliasProvider.Initialize(assets, GameVersion);

        Assert.EndsWith("sigmap.local.json", SignatureAliasProvider.LoadedPath);
        Assert.Single(SignatureAliasProvider.Map.Entries);
    }

    [Fact]
    public void ProviderPrefersWorkingDirectoryOverride()
    {
        SignatureAliasProvider.ResetForTests();
        var assets = Path.Combine(this.root, "assets");
        var working = Path.Combine(this.root, "work");
        Write(Path.Combine(assets, "UIRes", "sigmap.json"), this.CreateFile());
        Write(
            Path.Combine(working, "sigmap.json"),
            """
            {
              "schemaVersion": 1,
              "gameVersion": "2026.11.25.0000.0000",
              "entries": [
                { "global": "48 8D 73 70 BB ?? 00 00 00", "cn": "48 8D 77 70 BF ?? 00 00 00" }
              ]
            }
            """);

        SignatureAliasProvider.Initialize(assets, GameVersion, working);

        Assert.Equal(Path.Combine(working, "sigmap.json"), SignatureAliasProvider.LoadedPath);
        Assert.Single(SignatureAliasProvider.Map.Entries);
    }

    [Fact]
    public void ProviderIgnoresFileForAnotherGameVersion()
    {
        SignatureAliasProvider.ResetForTests();
        var assets = Path.Combine(this.root, "assets");
        Write(Path.Combine(assets, "UIRes", "sigmap.json"), this.CreateFile());

        SignatureAliasProvider.Initialize(assets, "2026.10.01.0000.0000");

        Assert.True(SignatureAliasProvider.IsInitialized);
        Assert.Equal(0, SignatureAliasProvider.Map.Count);
        Assert.Null(SignatureAliasProvider.Resolve("48 8D 73 70 BB ?? 00 00 00"));
    }

    [Fact]
    public void RecordsFailures()
    {
        SignatureAliasProvider.ResetForTests();
        SignatureAliasProvider.ReportFailure(
            SignatureAliasFailureKind.UnmappedNotFound,
            "48 8D 73 70 BB ?? 00 00 00",
            "48 8D 73 70 BB ?? 00 00 00");
        SignatureAliasProvider.ReportFailure(
            SignatureAliasFailureKind.UnmappedNotFound,
            "48 8d 73 70 bb ?? 00 00 00",
            "48 8d 73 70 bb ?? 00 00 00");

        var failures = SignatureAliasProvider.GetFailures();
        Assert.Single(failures);
        Assert.Equal(2, failures[0].Count);
        Assert.Equal("48 8D 73 70 BB ?? 00 00 00", failures[0].RequestedSignature);
    }

    [Fact]
    public void ScannerAppliesAliasAndCachesTranslatedSignature()
    {
        SignatureAliasProvider.ResetForTests();

        var module = System.Diagnostics.Process.GetCurrentProcess().MainModule!;
        var cacheFile = new FileInfo(Path.Combine(this.root, "cache.json"));

        string targetSignature;
        nint expected;
        using (var scanner = new SigScanner(module, false, cacheFile))
        {
            // Use a real byte sequence from the host module as the replacement signature.
            var bytes = new byte[16];
            Marshal.Copy(scanner.TextSectionBase, bytes, 0, bytes.Length);
            if (bytes[0] is 0xE8 or 0xE9)
                bytes[0] = 0x90;

            targetSignature = string.Join(' ', bytes.Select(b => b.ToString("X2")));
            expected = scanner.ScanText(targetSignature);
        }

        var assets = Path.Combine(this.root, "assets-scan");
        Write(
            Path.Combine(assets, "UIRes", "sigmap.json"),
            $$"""
              {
                "schemaVersion": 1,
                "entries": [
                  {
                    "name": "test",
                    "global": "FE ED FA CE FE ED FA CE FE ED FA CE FE ED FA CE FE ED FA CE FE ED FA CE",
                    "cn": "{{targetSignature}}",
                    "unique": false
                  }
                ]
              }
              """);

        SignatureAliasProvider.Initialize(assets, null);

        using (var scanner = new SigScanner(module, false, cacheFile))
        {
            Assert.Equal(expected, scanner.ScanText("FE ED FA CE FE ED FA CE FE ED FA CE FE ED FA CE FE ED FA CE FE ED FA CE"));
        }

        // The translated signature must have been cached, and a fresh scanner must still resolve it.
        Assert.True(File.Exists(cacheFile.FullName));
        var cache = File.ReadAllText(cacheFile.FullName);
        Assert.Contains(targetSignature.Replace(" ", string.Empty), cache.Replace(" ", string.Empty), StringComparison.OrdinalIgnoreCase);

        using var reloaded = new SigScanner(module, false, new FileInfo(cacheFile.FullName));
        Assert.Equal(expected, reloaded.ScanText("FE ED FA CE FE ED FA CE FE ED FA CE FE ED FA CE FE ED FA CE FE ED FA CE"));
    }

    public void Dispose()
    {
        SignatureAliasProvider.ResetForTests();

        try
        {
            Directory.Delete(this.root, true);
        }
        catch
        {
            // Best effort cleanup.
        }

        GC.SuppressFinalize(this);
    }

    private static void Write(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private string CreateFile() =>
        """
        {
          "schemaVersion": 1,
          "gameVersion": "2026.11.25.0000.0000",
          "revision": 1,
          "entries": [
            {
              "name": "QoLBar.RaptureShellModule.ExecuteMacro.NumCopiedMacroLines",
              "kind": "text",
              "global": "48 8D 73 70 BB ?? 00 00 00",
              "cn": "48 8D 77 70 BF ?? 00 00 00",
              "source": "manual-raw",
              "unique": true,
              "checks": [ { "offset": 5, "bytes": "0F" } ],
              "verifiedOn": "cn",
              "note": "mid-function"
            },
            {
              "name": "Client::UI::Misc::ItemOrderModule.GetActiveRetainerSorter",
              "kind": "text",
              "global": "E9 ?? ?? ?? ?? 48 8B 41 ?? C3",
              "cn": "4C 8B 81 ?? ?? ?? ?? 4D 85 C0 74 ?? 48 8B 91 ?? ?? ?? ?? 4C 8B D2",
              "source": "ffcs-offline"
            }
          ]
        }
        """;
}
