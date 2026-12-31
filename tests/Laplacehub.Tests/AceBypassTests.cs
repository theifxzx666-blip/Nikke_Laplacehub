using Laplacehub.Core;

namespace Laplacehub.Tests;

public sealed class AceBypassTests
{
    [Fact]
    public void EmbeddedHookIsPeImage()
    {
        var bytes = AceBypass.ReadHookBytes();
        Assert.NotNull(bytes);
        Assert.True(bytes!.Length > 100_000, $"hook size={bytes.Length}");
        Assert.Equal((byte)'M', bytes[0]);
        Assert.Equal((byte)'Z', bytes[1]);
    }

    [Fact]
    public void ExtractHookWritesStableFile()
    {
        var dir = Path.Combine(Path.GetTempPath(), "lh-ace-test", Guid.NewGuid().ToString("N"));
        try
        {
            var path = AceBypass.ExtractHook(dir);
            Assert.NotNull(path);
            Assert.True(File.Exists(path));
            var once = File.ReadAllBytes(path!);
            var again = AceBypass.ExtractHook(dir);
            Assert.Equal(path, again);
            Assert.Equal(once, File.ReadAllBytes(path!));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void AceHookIsOnByDefault()
    {
        Assert.True(new AppConfig().AceHookEnabled);
    }

    [Fact]
    public void AceModuleIsDiscoveredInTools()
    {
        var mods = FeatureRegistry.Discover();
        var ace = Assert.Single(mods, m => m.Id == "ace");
        Assert.Equal("ACE 处理", ace.Title);
        Assert.False(ace.RequiresLogin);
    }

    [Fact]
    public void ProbeReportsEmbeddedHookAndAceFile()
    {
        var root = Path.Combine(Path.GetTempPath(), "lh-ace-probe", Guid.NewGuid().ToString("N"));
        var cfg = new AppConfig { Root = root, ClientRel = @"client\NIKKEG" };
        var aceDir = Path.Combine(root, @"client\NIKKEG\NIKKE\game\AntiCheatExpert");
        Directory.CreateDirectory(aceDir);
        var dll = Path.Combine(aceDir, "ACE-Base64.dll");
        try
        {
            File.WriteAllBytes(dll, [0x4D, 0x5A]);
            var st = AceBypass.Probe(cfg);
            Assert.True(st.HookEmbedded);
            Assert.True(st.AceDllExists);
            Assert.Equal(0, st.PrivateClientCount);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
