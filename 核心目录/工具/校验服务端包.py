"""校验服务端包（server-<版本>.zip）能不能让一台全新机器把服务起起来。

为什么需要这个断言：12-13 一台新设备第一次点「玩私服」就崩，服务端日志是
`SQLite Error 1: 'no such table: Triggers'`。原因是包内只有 db.json（JSON 存档），
没有 epinelps.db（EF 迁移建出来的 SQLite 库）；而 EpinelPS 的启动顺序是
「先给每个用户补信使触发器，再建库」，全新机器没库 → 查 Triggers 表 → 致命退出。
包能解开、exe 能跑，不代表能起得来。

用法：
    python 核心目录/工具/校验服务端包.py                 # 默认查 20_交付/server
    python 核心目录/工具/校验服务端包.py <zip> [manifest]

判据全部是「缺了就会在新机上炸」的硬条件，不看体积不看条数。
"""
import io
import json
import os
import sqlite3
import sys
import tempfile
import zipfile

REQUIRED = [
    "EpinelPS.exe",
    "db.json",
    "epinelps.db",           # ← 12-13 的崩点
    "gamecommon.json",
    "appsettings.json",
    "site.pfx",
    "myCA.pem",
]


def fail(msg):
    print(f"FAIL {msg}")
    return 1


def check_zip(path):
    print(f"包：{path}")
    if not os.path.isfile(path):
        return fail("文件不存在")
    size = os.path.getsize(path)
    try:
        z = zipfile.ZipFile(path)
    except zipfile.BadZipFile as e:
        return fail(f"不是合法 zip（{e}）")

    names = set(z.namelist())
    missing = [n for n in REQUIRED if n not in names]
    print(f"  条目 {len(names)} 个，{size:,} 字节")
    if missing:
        return fail("包内缺：" + "、".join(missing))

    # db.json 必须是合法 JSON，并且带 DbVersion（否则 JsonDb 直接躺平）
    try:
        db = json.loads(z.read("db.json").decode("utf-8-sig"))
    except Exception as e:
        return fail(f"db.json 解析失败：{e}")
    if "DbVersion" not in db:
        return fail("db.json 缺 DbVersion 字段")
    users = db.get("Users") or []
    print(f"  db.json：DbVersion={db.get('DbVersion')}，Users={len(users)}")

    # epinelps.db：EF 迁移建出来的库。表缺了服务端启动阶段就会 fatal
    with tempfile.TemporaryDirectory() as td:
        p = os.path.join(td, "epinelps.db")
        with open(p, "wb") as f:
            f.write(z.read("epinelps.db"))
        try:
            c = sqlite3.connect(p)
            tables = {r[0] for r in c.execute(
                "select name from sqlite_master where type='table'")}
            need = {"Users", "SdkUsers", "Triggers", "__EFMigrationsHistory"}
            lack = need - tables
            if lack:
                return fail("epinelps.db 缺表：" + "、".join(sorted(lack)))
            hist = [r[0] for r in c.execute(
                'select MigrationId from "__EFMigrationsHistory" order by MigrationId')]
            if not any("Triggers" in h for h in hist):
                return fail("epinelps.db 的迁移历史里没有 Triggers —— 建库后没跑到那条迁移")
            rows = {t: c.execute(f'select count(*) from "{t}"').fetchone()[0]
                    for t in ("Users", "SdkUsers", "Triggers")}
            # 允许有数据（从别的机器拷来的存档），但全新包应当是空的
            print(f"  epinelps.db：{len(hist)} 条迁移，行数 {rows}")
            # 崩过的那条查询，原样跑一遍
            c.execute('SELECT "Id" FROM "Triggers" WHERE "UserId" = ? AND "Type" = ? '
                      'AND "ConditionId" = ? AND "Value" >= ?', (1, 1, 1, 0)).fetchall()
            c.close()
        except sqlite3.Error as e:
            return fail(f"epinelps.db 查询失败：{e}")

    # 与清单对账：sha256 不一致 = 用户下到的不是这个包
    man = sys.argv[2] if len(sys.argv) > 2 else os.path.join(
        os.path.dirname(path) or ".", "server-manifest.json")
    if os.path.isfile(man):
        import hashlib
        m = json.loads(io.open(man, encoding="utf-8-sig").read())
        h = hashlib.sha256(open(path, "rb").read()).hexdigest()
        if m.get("totalSize") != size:
            return fail(f"清单 totalSize={m.get('totalSize')} 与包 {size} 不一致")
        if (m.get("sha256") or "").lower() != h:
            return fail(f"清单 sha256={str(m.get('sha256'))[:16]}… 与实际 {h[:16]}… 不一致")
        parts = m.get("parts") or []
        blue = sum(int(p.get("size") or 0) for p in parts)
        if parts and blue != size:
            return fail(f"分卷合计 {blue:,} 与整包 {size:,} 不一致（下载回拼会校验失败）")
        print(f"  清单：{len(parts)} 卷，totalSize/sha256 与包一致")
    else:
        print(f"  清单：未找到 {os.path.basename(man)}，跳过对账")

    print("OK 服务端包可用于全新安装")
    return 0


if __name__ == "__main__":
    arg = sys.argv[1] if len(sys.argv) > 1 else os.path.join(
        "20_交付", "server", "server-154.8.6.zip")
    sys.exit(check_zip(arg))
