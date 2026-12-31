using System.Text.Json.Nodes;
using Laplacehub.Core;

namespace Laplacehub.Tests;

/// <summary>
/// 单角色养成（<see cref="CharacterBook"/> / <see cref="CharacterProgression"/> / <see cref="PlayerSave"/>）测试。
/// 锁三件事：
///   ① 155 表里的突破变体映射正确（桃乐丝：女神 447401..447411；SR 201001..201003 跳过隐藏 Tid）；
///   ② 规则与服务端一致（等级 1–999、技能 1–10、突破档位必须存在、好感上限随星级与阵营）；
///   ③ 直接改 db.json 只动目标角色字段、其余节点原样保留，且先备份。
/// </summary>
public class CharacterProgressionTests
{
    static CharacterSnapshot Snap(int tid, int level = 999, int ult = 10, int s1 = 10, int s2 = 10, int grade = 11, int? bond = 30)
        => new(1, tid, CharacterBook.BaseFor(tid)?.NameCode ?? 0, level, ult, s1, s2, grade, bond);

    // ---------------------------------------------------------------- 155 表映射

    [Fact]
    public void CharacterBook_桃乐丝女神的11档突破Tid()
    {
        var b = CharacterBook.BaseFor(447401);
        Assert.NotNull(b);
        Assert.Equal(5191, b!.NameCode);
        Assert.Equal(3, b.OriginalRare);

        var profile = CharacterBook.ProfileForNameCode(5191);
        Assert.NotNull(profile);
        Assert.Equal(11, profile!.Variants.Count);
        Assert.Equal(new CharacterVariant(1, 447401), profile.Variants[0]);
        Assert.Equal(new CharacterVariant(11, 447411), profile.Variants[^1]);
        Assert.True(profile.IsPilgrimOrOverspec);   // 超规格 → 好感上限 40
    }

    [Fact]
    public void CharacterBook_SR三档优先可见Tid_隐藏变体不混进来()
    {
        var profile = CharacterBook.ProfileForTid(201003);
        Assert.NotNull(profile);
        Assert.Equal(new[] { 101, 102, 103 }, profile!.Variants.Select(v => v.GradeCoreId).ToArray());
        Assert.Equal(201001, profile.Variants[0].Tid);
        Assert.Equal(201003, profile.Variants[2].Tid);

        // 隐藏 Tid 也能查到登记信息（读档时不会变成未登记）
        Assert.Equal(3001, CharacterBook.BaseFor(300198)?.NameCode);
    }

    [Fact]
    public void CharacterBook_变体文案()
    {
        var ssr = new CharacterVariant(11, 447411);
        Assert.Equal("突破 10（Grade 11）", CharacterBook.VariantLabel(ssr, 11));
        var sr = new CharacterVariant(103, 201003);
        Assert.Equal("突破 2（Grade 103）", CharacterBook.VariantLabel(sr, 3));
        Assert.Equal("Grade 201", CharacterBook.VariantLabel(new CharacterVariant(201, 110201), 1));
        Assert.Equal("SSR", CharacterBook.RarityLabel(3));
        Assert.Equal("SR", CharacterBook.RarityLabel(2));
        Assert.Equal("R", CharacterBook.RarityLabel(1));
    }

    // ---------------------------------------------------------------- 规则

    [Fact]
    public void Resolve_单角色改等级技能与核心突破_联动Tid与Grade()
    {
        var cur = Snap(447411, grade: 11, bond: 30);

        var (ok, err, edit) = CharacterProgression.Resolve(cur, 500, 8, 7, 6, 3, 30);

        Assert.True(ok, err);
        Assert.NotNull(edit);
        Assert.Equal(447403, edit!.Tid);
        Assert.Equal(3, edit.Grade);
        Assert.Equal(500, edit.Level);
        Assert.Equal(8, edit.UltimateLevel);
        Assert.Equal(7, edit.Skill1Lvl);
        Assert.Equal(6, edit.Skill2Lvl);
        Assert.Equal(30, edit.BondLv);
    }

    [Theory]
    [InlineData(0, 10, 10, 10, 11, 30)]
    [InlineData(1000, 10, 10, 10, 11, 30)]
    [InlineData(999, 11, 10, 10, 11, 30)]
    [InlineData(999, 0, 10, 10, 11, 30)]
    [InlineData(999, 10, 11, 10, 11, 30)]
    [InlineData(999, 10, 10, 0, 11, 30)]
    public void Resolve_越界一律拒绝(int level, int ult, int s1, int s2, int grade, int bond)
    {
        var (ok, err, edit) = CharacterProgression.Resolve(Snap(447411), level, ult, s1, s2, grade, bond);
        Assert.False(ok);
        Assert.Null(edit);
        Assert.NotEmpty(err);
    }

    [Fact]
    public void Resolve_不存在的突破档位拒绝而不是造Tid()
    {
        var (ok, err, _) = CharacterProgression.Resolve(Snap(447411), 999, 10, 10, 10, 12, 30);
        Assert.False(ok);
        Assert.Contains("12", err);
    }

    [Fact]
    public void Resolve_朝圣者超规格满星好感可到40_普通SSR封顶30()
    {
        // 桃乐丝：女神（超规格）Grade 11 → 上限 40
        Assert.True(CharacterProgression.Resolve(Snap(447411), 999, 10, 10, 10, 11, 40).Ok);
        Assert.False(CharacterProgression.Resolve(Snap(447411), 999, 10, 10, 10, 11, 41).Ok);

        // 麦斯威尔（MISSILIS，普通 SSR）Grade 11 → 上限 30
        var m = Snap(110201, grade: 11);
        Assert.Equal(30, CharacterProgression.BondCap(m, 11));
        Assert.True(CharacterProgression.Resolve(m, 999, 10, 10, 10, 11, 30).Ok);
        var over = CharacterProgression.Resolve(m, 999, 10, 10, 10, 11, 31);
        Assert.False(over.Ok);
        Assert.Contains("30", over.Error);
    }

    [Fact]
    public void Resolve_好感上限随突破档变化_低突破星级低()
    {
        var m = Snap(110201, grade: 11);
        // SSR GradeCoreId 1 → 1 星 → cap = 10 + 10 = 20
        Assert.Equal(20, CharacterProgression.BondCap(m, 1));
        var r = CharacterProgression.Resolve(m, 999, 10, 10, 10, 1, 30);
        Assert.False(r.Ok);
    }

    [Fact]
    public void Resolve_SR三档突破联动Tid()
    {
        var cur = Snap(201003, grade: 103, bond: 30);
        var (ok, err, edit) = CharacterProgression.Resolve(cur, 700, 9, 9, 9, 101, 20);
        Assert.True(ok, err);
        Assert.Equal(201001, edit!.Tid);
        Assert.Equal(101, edit.Grade);
        Assert.Equal(20, edit.BondLv);
    }

    [Fact]
    public void Resolve_SameAs判断改动()
    {
        var cur = Snap(447411);
        var (_, _, same) = CharacterProgression.Resolve(cur, 999, 10, 10, 10, 11, 30);
        Assert.True(same!.SameAs(cur));

        var (_, _, diff) = CharacterProgression.Resolve(cur, 998, 10, 10, 10, 11, 30);
        Assert.False(diff!.SameAs(cur));
    }

    // ---------------------------------------------------------------- 存档读写

    [Fact]
    public void 单角色写档_只改目标角色且先备份()
    {
        var dir = Path.Combine(Path.GetTempPath(), "lh-char-" + Guid.NewGuid().ToString("N"));
        var serverDir = Path.Combine(dir, "EpinelPS");
        Directory.CreateDirectory(serverDir);
        try
        {
            var db = Path.Combine(serverDir, "db.json");
            var root = new JsonObject
            {
                ["Users"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["ID"] = 966409623L,
                        ["Nickname"] = "Tester",
                        ["Currency"] = new JsonObject { ["Gold"] = 123L },
                        ["Characters"] = new JsonArray
                        {
                            new JsonObject
                            {
                                ["Csn"] = 47263455L, ["Tid"] = 447411, ["CostumeId"] = 0, ["Level"] = 999,
                                ["UltimateLevel"] = 10, ["Skill1Lvl"] = 10, ["Skill2Lvl"] = 10,
                                ["Grade"] = 11, ["IsMainForce"] = true
                            },
                            new JsonObject
                            {
                                ["Csn"] = 47273456L, ["Tid"] = 201003, ["CostumeId"] = 0, ["Level"] = 1,
                                ["UltimateLevel"] = 1, ["Skill1Lvl"] = 1, ["Skill2Lvl"] = 1,
                                ["Grade"] = 103, ["IsMainForce"] = false
                            }
                        },
                        ["BondInfo"] = new JsonArray
                        {
                            new JsonObject { ["NameCode"] = 5191, ["Lv"] = 30, ["Exp"] = 123, ["CanCounselToday"] = true },
                            new JsonObject { ["NameCode"] = 3001, ["Lv"] = 10, ["Exp"] = 0, ["CanCounselToday"] = true }
                        }
                    }
                }
            };
            File.WriteAllText(db, root.ToJsonString());

            var cfg = new AppConfig { Root = dir, ServerRel = "EpinelPS" };
            Assert.Equal(db, cfg.DbPath);

            var list = PlayerSave.ReadCharacters(cfg, 966409623UL, out var readErr);
            Assert.Equal("", readErr);
            Assert.Equal(2, list.Count);
            var dorothy = list.First(x => x.Csn == 47263455L);
            Assert.Equal(5191, dorothy.NameCode);
            Assert.Equal(30, dorothy.BondLv);
            Assert.Equal("SSR", dorothy.Rarity);

            var edit = new CharacterEdit(447403, 3, 500, 8, 7, 6, 35);
            var (ok, msg) = PlayerSave.UpdateCharacter(cfg, 966409623UL, 47263455L, edit);
            Assert.True(ok, msg);
            Assert.Single(Directory.GetFiles(Path.Combine(serverDir, "_gm-backup"), "db-*.json"));

            var after = JsonNode.Parse(File.ReadAllText(db))!;
            var chars = after["Users"]![0]!["Characters"]!.AsArray();
            var target = chars.First(c => (long)c!["Csn"]! == 47263455L)!;
            Assert.Equal(447403, target["Tid"]!.GetValue<int>());
            Assert.Equal(3, target["Grade"]!.GetValue<int>());
            Assert.Equal(500, target["Level"]!.GetValue<int>());
            Assert.Equal(8, target["UltimateLevel"]!.GetValue<int>());
            Assert.Equal(7, target["Skill1Lvl"]!.GetValue<int>());
            Assert.Equal(6, target["Skill2Lvl"]!.GetValue<int>());
            Assert.Equal(0, target["CostumeId"]!.GetValue<int>());        // 未触碰的字段原样保留
            Assert.True(target["IsMainForce"]!.GetValue<bool>());

            var bond = after["Users"]![0]!["BondInfo"]!.AsArray().First(b => (int)b!["NameCode"]! == 5191)!;
            Assert.Equal(35, bond["Lv"]!.GetValue<int>());
            Assert.Equal(0, bond["Exp"]!.GetValue<int>());

            // 第二个角色与好感条目不受影响
            var other = chars.First(c => (long)c!["Csn"]! == 47273456L)!;
            Assert.Equal(1, other["Level"]!.GetValue<int>());
            Assert.Equal(10, after["Users"]![0]!["BondInfo"]!.AsArray().First(b => (int)b!["NameCode"]! == 3001)!["Lv"]!.GetValue<int>());

            // 读回确认
            var reloaded = PlayerSave.ReadCharacters(cfg, 966409623UL, out _).First(x => x.Csn == 47263455L);
            Assert.Equal(447403, reloaded.Tid);
            Assert.Equal(35, reloaded.BondLv);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* 测试清理失败无所谓 */ }
        }
    }

    [Fact]
    public void 单角色写档_找不到角色返回失败不写文件()
    {
        var dir = Path.Combine(Path.GetTempPath(), "lh-char-" + Guid.NewGuid().ToString("N"));
        var serverDir = Path.Combine(dir, "EpinelPS");
        Directory.CreateDirectory(serverDir);
        try
        {
            var db = Path.Combine(serverDir, "db.json");
            File.WriteAllText(db, "{\"Users\":[{\"ID\":1,\"Characters\":[],\"BondInfo\":[]}]}");
            var before = File.ReadAllText(db);
            var cfg = new AppConfig { Root = dir, ServerRel = "EpinelPS" };

            var (ok, msg) = PlayerSave.UpdateCharacter(cfg, 1UL, 999L, new CharacterEdit(447401, 1, 100, 1, 1, 1, null));

            Assert.False(ok);
            Assert.Contains("Csn", msg);
            Assert.Equal(before, File.ReadAllText(db));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* 测试清理失败无所谓 */ }
        }
    }
}
