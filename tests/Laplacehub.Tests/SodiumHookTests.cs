using Laplacehub.Core;

namespace Laplacehub.Tests;

public sealed class SodiumHookTests
{
    [Fact]
    public void EnsureSodiumInstallsHookProxyWhenAceHookDisabled()
    {
        var root = Path.Combine(Path.GetTempPath(), "lh-sodium-test", Guid.NewGuid().ToString("N"));
        var cfg = new AppConfig { Root = root, ClientRel = @"client\NIKKEG", AceHookEnabled = false };
        var pluginDir = Path.Combine(root, @"client\NIKKEG\NIKKE\game\nikke_Data\Plugins\x86_64");
        Directory.CreateDirectory(pluginDir);
        try
        {
            var result = ClientPatcher.EnsureSodium(cfg);
            Assert.True(result.Ok, result.Message);

            var sodium = ClientPatcher.SodiumPath(cfg);
            Assert.True(ClientPatcher.IsHookSodium(sodium));
            Assert.True(ClientPatcher.IsSodiumPatched(sodium));
            Assert.True(File.Exists(Path.Combine(pluginDir, "sodium_orig.dll")));

            var gameDir = Path.GetFullPath(Path.Combine(pluginDir, "..", "..", ".."));
            Assert.True(File.Exists(Path.Combine(gameDir, "sodium_orig.dll")));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    public void EnsureSodiumUsesPlainSodiumWhenAceHookEnabled()
    {
        var root = Path.Combine(Path.GetTempPath(), "lh-sodium-test", Guid.NewGuid().ToString("N"));
        var cfg = new AppConfig { Root = root, ClientRel = @"client\NIKKEG", AceHookEnabled = true };
        var pluginDir = Path.Combine(root, @"client\NIKKEG\NIKKE\game\nikke_Data\Plugins\x86_64");
        Directory.CreateDirectory(pluginDir);
        try
        {
            // 先放一份旧的竞技场 hook 代理，确认主路径会改回普通配对版。
            var asset = typeof(ClientPatcher).Assembly.GetManifestResourceStream("Laplacehub.assets.sodium-hook-proxy.dll");
            Assert.NotNull(asset);
            using (asset!)
            using (var fs = File.Create(ClientPatcher.SodiumPath(cfg)))
                asset.CopyTo(fs);

            var result = ClientPatcher.EnsureSodium(cfg);
            Assert.True(result.Ok, result.Message);

            var sodium = ClientPatcher.SodiumPath(cfg);
            Assert.False(ClientPatcher.IsHookSodium(sodium));
            Assert.True(ClientPatcher.IsSodiumPatched(sodium));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
