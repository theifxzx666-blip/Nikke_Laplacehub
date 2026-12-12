using System.ComponentModel;
using System.Text;
using Laplacehub.Core;
using Laplacehub.Data;
using Laplacehub.Services;
using Laplacehub.Views;

namespace Laplacehub;

/// <summary>
/// 离线自检。不联网、不开窗口，验证纯逻辑部分是否正常。
/// 用法：Laplacehub.exe --selftest [输出路径]
/// </summary>
public static class SelfTest
{
    public static int Run(string? outPath)
    {
        var sb = new StringBuilder();
        int pass = 0, fail = 0;

        void Check(string name, bool ok, string detail = "")
        {
            if (ok) { pass++; sb.AppendLine($"PASS  {name}  {detail}"); }
            else { fail++; sb.AppendLine($"FAIL  {name}  {detail}"); }
        }

        try
        {
            AppServices.Init();

            // ── 名称字典 ──
            Check("NameDb 载入", AppServices.Names.Count > 40000, $"{AppServices.Names.Count} 条");

            var (zh1, en1) = AppServices.Names.CharacterByTid(201003);
            Check("Tid 201003 → 拉毗", zh1 == "拉毗", $"{zh1}/{en1}");

            var (zh2, _) = AppServices.Names.CharacterByTid(110201);
            Check("Tid 110201 → 麦斯威尔", zh2 == "麦斯威尔", zh2);

            // ── 命令目录 ──
            Check("命令条数 = 27", CommandCatalog.All.Count == 27, $"{CommandCatalog.All.Count}");

            var addItem = CommandCatalog.Find("add-item")!;
            Check("add-item 参数拼装", addItem.BuildP2(new Dictionary<string, string> { ["itemId"] = "10001", ["quantity"] = "10" }) == "10001 10");

            var mail = CommandCatalog.Find("send-mail")!;
            string mailP2 = mail.BuildP2(new Dictionary<string, string>
            {
                ["senderId"] = "99", ["title"] = "标题", ["content"] = "正文",
                ["validDays"] = "30", ["attachments"] = "5-10001-10"
            });
            Check("send-mail 管道分隔", mailP2 == "99|标题|正文|30|5-10001-10", mailP2);

            var emptyCmd = CommandCatalog.Find("reload-db")!;
            Check("无参数命令 p2 为空", emptyCmd.BuildP2(new Dictionary<string, string>()) == "");

            foreach (var c in CommandCatalog.All)
            {
                if (c.Params.Length == 0) continue;
                bool contiguous = c.Params.Select(p => p.Index).SequenceEqual(Enumerable.Range(0, c.Params.Length));
                if (!contiguous) { Check($"参数索引连续：{c.Name}", false); }
            }
            Check("全部命令参数索引连续", true);

            // ── 邮件发放 ──
            var mailAtts = new List<MailAttachment>
            {
                new(RewardTypes.Item, 10001, 10),
                new(RewardTypes.Item, 10002, 5),
            };

            string attStr = MailService.BuildAttachmentString(mailAtts);
            Check("邮件附件串", attStr == "5-10001-10,5-10002-5", attStr);

            string charAtt = MailService.BuildAttachmentString([new(RewardTypes.Character, 201003, 1)]);
            Check("角色附件用类型 4", charAtt == "4-201003-1", charAtt);

            Check("数量 0 不进附件串",
                MailService.BuildAttachmentString([new(RewardTypes.Item, 10001, 0)]) == "");

            string mailP2b = MailService.BuildP2(99, "标题", "正文", 30, mailAtts);
            Check("邮件 p2 恒为 5 段",
                mailP2b == "99|标题|正文|30|5-10001-10,5-10002-5" && mailP2b.Split('|').Length == 5, mailP2b);

            string piped = MailService.BuildP2(99, "标|题", "正|文", 30, mailAtts);
            Check("标题正文竖线被替换", piped.Split('|').Length == 5, piped);

            var many = Enumerable.Range(1, 45)
                .Select(i => new MailAttachment(RewardTypes.Item, 10000 + i, 1)).ToList();
            var batches = MailService.Batch(many);
            Check("45 个附件拆 3 封（20/20/5）",
                batches.Count == 3 && batches[0].Count == 20 && batches[1].Count == 20 && batches[2].Count == 5,
                string.Join(" / ", batches.Select(b => b.Count)));

            // ── 持有数量与排序 ──
            var rBig = new PickRow(new CatalogItem(3, "乙道具", "Bravo", "")) { OwnedCount = 1200 };
            var rNone = new PickRow(new CatalogItem(1, "甲道具", "Alpha", "")) { OwnedCount = 0 };
            var rMid = new PickRow(new CatalogItem(2, "丙道具", "Charlie", "")) { OwnedCount = 15 };
            var rChar = new PickRow(new CatalogItem(201003, "拉毗", "Rapi", ""), isCharacter: true) { OwnedCount = 200 };

            Check("道具持有显示千分位", rBig.Owned == "1,200", rBig.Owned);
            Check("未持有显示为空", rNone.Owned == "", $"「{rNone.Owned}」");
            Check("角色持有显示等级", rChar.Owned == "Lv.200", rChar.Owned);

            var sortList = new List<PickRow> { rBig, rNone, rMid, rChar };

            sortList.Sort(new PickRowComparer(nameof(PickRow.OwnedCount), ListSortDirection.Ascending));
            Check("按持有升序（未持有的沉底）",
                sortList[0].OwnedCount == 15 && sortList[^1].OwnedCount == 0,
                string.Join(" < ", sortList.Select(r => r.OwnedCount)));

            sortList.Sort(new PickRowComparer(nameof(PickRow.OwnedCount), ListSortDirection.Descending));
            Check("按持有降序",
                sortList[0].OwnedCount == 1200 && sortList[^1].OwnedCount == 0,
                string.Join(" > ", sortList.Select(r => r.OwnedCount)));

            sortList.Sort(new PickRowComparer(nameof(PickRow.Id), ListSortDirection.Ascending));
            Check("按 ID 升序", sortList[0].Id == 1 && sortList[^1].Id == 201003,
                string.Join(" < ", sortList.Select(r => r.Id)));

            sortList.Sort(new PickRowComparer(nameof(PickRow.Name), ListSortDirection.Ascending));
            string zhOrder = string.Join(" < ", sortList.Select(r => r.Name));
            Check("按名称排序为拼音序", zhOrder == "丙道具 < 甲道具 < 拉毗 < 乙道具", zhOrder);

            sortList.Sort(new PickRowComparer(nameof(PickRow.Qty), ListSortDirection.Ascending));
            Check("按发放数量排序可执行", sortList.Count == 4, string.Join(" < ", sortList.Select(r => r.Qty)));

            // ── 装备表 ──
            Check("GearCatalog 类别数 = 9", GearCatalog.Categories.Length == 9, $"{GearCatalog.Categories.Length}");
            Check("7000501 → 优代码伤害 9.54%", GearCatalog.Describe(7000501).Contains("优代码伤害"), GearCatalog.Describe(7000501));
            Check("空词条描述", GearCatalog.Describe(0) == "（空）", GearCatalog.Describe(0));

            // 一键拉满 15 阶的前提：九类词条都是 15 级，且 IdAt(15) = BaseId + 14
            Check("九类词条满阶都是 15 阶",
                GearCatalog.Categories.All(c => c.MaxLevel == 15),
                string.Join("/", GearCatalog.Categories.Select(c => c.MaxLevel)));
            Check("攻击力满阶 ID = 7000815",
                GearCatalog.Categories[3].IdAt(15) == 7000815,
                GearCatalog.Categories[3].IdAt(15).ToString());
            Check("ItemType 3111011 是装备", GearCatalog.IsEquipment(3111011));
            Check("ItemType 10001 不是装备", !GearCatalog.IsEquipment(10001));

            // ── 职业位解析（装备页的职业筛选取第 3 位）──
            Check("3111011 → 火力", GearCatalog.ClassOf(3111011) == "火力", GearCatalog.ClassOf(3111011));
            Check("3121011 → 防御", GearCatalog.ClassOf(3121011) == "防御", GearCatalog.ClassOf(3121011));
            Check("3131011 → 辅助", GearCatalog.ClassOf(3131011) == "辅助", GearCatalog.ClassOf(3131011));
            Check("3141011 → 未知职业位", GearCatalog.ClassOf(3141011) == "-", GearCatalog.ClassOf(3141011));

            // ── 部分字段编辑计划（批量改词条不能顺手改等级）──
            var ga = new GearRow(111, 3111011, 5, 9001, 1, 7000501, 7000601, 0, false);
            var gb = new GearRow(222, 3111011, 3, 9002, 2, 7000701, 0, 0, false);

            // ── 仓库条目默认过滤（持有人为「（仓库）」的装备）──
            var equippedRow = new GearItemRow(ga, "拉毗");
            var storageRow = new GearItemRow(new GearRow(333, 3111011, 0, 0, 1, 0, 0, 0, false), "");
            var defRow = new GearItemRow(new GearRow(444, 3121011, 0, 9003, 1, 0, 0, 0, false), "麦斯威尔");

            Check("仓库行持有人显示为（仓库）", storageRow.Owner == "（仓库）", storageRow.Owner);
            Check("默认隐藏：已穿戴装备保留", GearsView.Passes(equippedRow, true, "全部职业", ""));
            Check("默认隐藏：仓库装备被过滤", !GearsView.Passes(storageRow, true, "全部职业", ""));
            Check("取消隐藏后仓库装备出现", GearsView.Passes(storageRow, false, "全部职业", ""));
            Check("隐藏仓库与职业筛选叠加",
                !GearsView.Passes(defRow, true, "火力", "") && GearsView.Passes(defRow, true, "防御", ""));

            var onlyOpt1 = GearEditPlanner.PlanAll(
                [ga, gb], useLevel: false, level: 99,
                useOpt1: true, opt1: 7000999,
                useOpt2: false, opt2: 0,
                useOpt3: false, opt3: 0);

            Check("批量只改词条 1：等级保留各自原值",
                onlyOpt1[0].Level == 5 && onlyOpt1[1].Level == 3,
                $"{onlyOpt1[0].Level} / {onlyOpt1[1].Level}");

            Check("批量只改词条 1：词条 2 保留各自原值",
                onlyOpt1[0].Opt2 == 7000601 && onlyOpt1[1].Opt2 == 0,
                $"{onlyOpt1[0].Opt2} / {onlyOpt1[1].Opt2}");

            Check("批量只改词条 1：词条 1 被统一",
                onlyOpt1.All(e => e.Opt1 == 7000999));

            var levelOnly = GearEditPlanner.PlanAll(
                [ga, gb], true, 42, false, 0, false, 0, false, 0);
            Check("批量只改等级：三格词条全保留",
                levelOnly.All(e => e.Level == 42)
                && levelOnly[0].Opt1 == 7000501 && levelOnly[1].Opt1 == 7000701
                && levelOnly[0].Opt2 == 7000601,
                $"Lv {levelOnly[0].Level}/{levelOnly[1].Level} · Opt1 {levelOnly[0].Opt1}/{levelOnly[1].Opt1}");

            var cleared = GearEditPlanner.ClearOptions([ga]);
            Check("清空词条保留等级",
                cleared[0].Opt1 == 0 && cleared[0].Opt2 == 0 && cleared[0].Opt3 == 0 && cleared[0].Level == 5,
                $"Lv{cleared[0].Level} · {cleared[0].Opt1}/{cleared[0].Opt2}/{cleared[0].Opt3}");

            // ── 缓存往返 ──
            var cache = new CatalogCache(AppServices.Names, AppServices.Log);
            Check("空缓存时 CachedCount=0", cache.CachedCount(5) == 0);

            // 直接写入再读回，验证序列化格式
            var tmp = Path.Combine(Path.GetTempPath(), "nikke_gm_selftest");
            Directory.CreateDirectory(tmp);
            Check("临时目录可用", Directory.Exists(tmp), tmp);

            // ── 存档定位 ──
            var archive = new ArchiveService(AppServices.Log);
            bool located = archive.Locate(null);
            Check("db.json 已定位", located, archive.DbPath ?? "(未找到)");

            // 别人的设备上服务端目录千奇百怪，且常常没有 EpinelPS.exe（改用启动器/改过名）。
            // 扫描必须靠 db.json 内容特征也能认出来，否则就是「未找到 db.json，无法读取装备」。
            var probeRoot = Path.Combine(Path.GetTempPath(), "nikke_gm_selftest", "probe");
            try
            {
                var nested = Path.Combine(probeRoot, "games", "nikke");
                Directory.CreateDirectory(nested);
                var fakeDb = Path.Combine(nested, "db.json");
                File.WriteAllText(fakeDb, "{\r\n  \"Users\": []\r\n}");

                var found = DbLocator.Scan(probeRoot, 3, Environment.TickCount64 + 5000);
                Check("无 exe 目录也能识别 db.json", found == fakeDb, found ?? "(未找到)");

                var otherDir = Path.Combine(probeRoot, "other");
                Directory.CreateDirectory(otherDir);
                File.WriteAllText(Path.Combine(otherDir, "db.json"), "{\r\n  \"Name\": \"x\"\r\n}");
                var notFound = DbLocator.Scan(otherDir, 0, Environment.TickCount64 + 5000);
                Check("非 EpinelPS 的 db.json 不误判", notFound is null, notFound ?? "(正确跳过)");
            }
            finally
            {
                try { Directory.Delete(probeRoot, true); } catch { /* 清理失败不影响结论 */ }
            }

            if (located && archive.DbPath is not null)
            {
                var users = ReadUserIds(archive.DbPath);
                Check("存档含用户", users.Count > 0, $"{users.Count} 个");

                if (users.Count > 0)
                {
                    var snap = DbReader.Read(archive.DbPath, users[0]);
                    Check("DbReader 读取用户快照", snap is not null,
                        snap is null ? "" : $"{snap.Nickname} 道具 {snap.ItemStackCount} 堆 / 角色 {snap.CharacterCount}");

                    var gears = GearStore.ReadGears(archive.DbPath, users[0], out string? gerr);
                    Check("GearStore 读取装备", gerr is null, $"{gears.Count} 件{(gerr is null ? "" : " · " + gerr)}");

                    var tids = GearStore.ReadCharacterTids(archive.DbPath, users[0]);
                    Check("Csn→Tid 映射", tids.Count > 0, $"{tids.Count} 个角色");

                    // 职业筛选的前提：真实存档里确实能按职业分组
                    var byClass = gears
                        .GroupBy(g => GearCatalog.ClassOf(g.ItemType))
                        .OrderByDescending(kv => kv.Count())
                        .ToList();
                    Check("装备可按职业分组", byClass.Count > 0 && byClass.Sum(kv => kv.Count()) == gears.Count,
                        string.Join(" / ", byClass.Select(kv => $"{kv.Key} {kv.Count()}")));

                    // ── 玩家数据（在临时副本上验写入，绝不碰真存档）──
                    try
                    {
                        var work = Path.Combine(Path.GetTempPath(), "nikke_gm_selftest", "player");
                        Directory.CreateDirectory(Path.Combine(work, "EpinelPS"));
                        File.Copy(archive.DbPath, Path.Combine(work, "EpinelPS", "db.json"), true);
                        File.WriteAllText(Path.Combine(work, "EpinelPS", "EpinelPS.exe"), "");

                        var testCfg = new AppConfig { Root = work, ClientRel = "NIKKEG", ServerRel = "EpinelPS" };
                        var before = PlayerSave.Read(testCfg, users[0], out var perr);
                        Check("PlayerSave 读取副本", before is not null, perr);

                        if (before is not null)
                        {
                            var (ok, msg) = PlayerSave.Update(testCfg, users[0], u => u["SynchroDeviceLevel"] = before.SynchroLevel);
                            Check("PlayerSave 写入（同值往返）", ok, msg);

                            var after = PlayerSave.Read(testCfg, users[0], out var perr2);
                            Check("PlayerSave 回读一致",
                                after is not null && after.Nickname == before.Nickname && after.Currency.Count == before.Currency.Count,
                                after is null ? perr2 : $"{after.Nickname} / 资源 {after.Currency.Count} 项");

                            var bakDir = Path.Combine(work, "EpinelPS", "_gm-backup");
                            Check("写入前已备份", Directory.Exists(bakDir) && Directory.GetFiles(bakDir).Length > 0,
                                Directory.Exists(bakDir) ? $"{Directory.GetFiles(bakDir).Length} 个备份" : "无备份目录");
                        }
                    }
                    catch (Exception ex)
                    {
                        Check("PlayerSave 临时副本自检", false, ex.Message);
                    }
                }
            }

            // ── 安全体检项 ──
            try
            {
                var audit = SecurityAudit.Run(ConfigStore.Load() ?? new AppConfig());
                Check("安全体检项", audit.Count >= 5, $"{audit.Count} 项，风险 {audit.Count(a => a.State == "风险")} 条");
            }
            catch (Exception ex)
            {
                Check("安全体检项", false, ex.Message);
            }

            // ── 扩展性 ──
            var modules = FeatureRegistry.Discover();
            Check("模块自动发现", modules.Count >= 6, $"{modules.Count} 个：" + string.Join(", ", modules.Select(m => m.Title)));
            Check("模块 Id 唯一", modules.Select(m => m.Id).Distinct().Count() == modules.Count);

            // ── 背景兜底（拿不到 Mica 的设备上必须不是白底）──
            Check("背景能力可探测", !string.IsNullOrWhiteSpace(BackdropService.Describe()), BackdropService.Describe());
            var fill = BackdropService.SolidFill();
            Check("实色兜底不是白色", fill.Color != System.Windows.Media.Colors.White, fill.Color.ToString());
        }
        catch (Exception ex)
        {
            sb.AppendLine("EXCEPTION: " + ex);
            fail++;
        }

        sb.AppendLine();
        sb.AppendLine(fail == 0 ? $"全部通过（{pass} 项）" : $"通过 {pass} 项，失败 {fail} 项");

        string target = string.IsNullOrWhiteSpace(outPath)
            ? Path.Combine(@"D:\Codex\临时", "gm_selftest.txt")
            : outPath;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllText(target, sb.ToString(), Encoding.UTF8);
        }
        catch
        {
            // 写不出就只返回码
        }

        Console.WriteLine(sb.ToString());
        return fail == 0 ? 0 : 1;
    }

    private static List<ulong> ReadUserIds(string dbPath)
    {
        var ids = new List<ulong>();
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(dbPath));
            foreach (var u in doc.RootElement.GetProperty("Users").EnumerateArray())
                if (u.TryGetProperty("ID", out var id) && id.TryGetUInt64(out ulong v))
                    ids.Add(v);
        }
        catch
        {
            // 解析失败返回空表，让调用方的检查报出来
        }
        return ids;
    }
}
