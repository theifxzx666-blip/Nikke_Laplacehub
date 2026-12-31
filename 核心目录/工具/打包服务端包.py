"""打 155 服务端发布包（server-<ver>.zip）并生成分卷 + server-manifest.json。

为什么不能直接拿 build_155 的发布 zip 当官方包：那是 `dotnet publish` 输出
（只有 EpinelPS.exe / wwwroot / 154 基线的 gameconfig.json），缺种子文件
（db.json / epinelps.db / gamecommon.json / myCA.pem / sodium.dll）、155 配置
和本地化缓存。工作台安装时会用包内 gameconfig.json 覆盖现有配置，所以
base 配置文件必须是 155。

拼装来源：
  --publish    155 publish 目录（EpinelPS.exe / wwwroot / appsettings / log4net / site.pfx / web.config）
  --seed-zip   154 服务端 zip（取种子：db.json / epinelps.db / gamecommon.json / myCA.pem / sodium.dll
               以及未变更的 Locale_Monster / Locale_Outpost / Locale_Trigger）
  --runtime    本机运行目录（取 155/935 的 gameconfig.json、gameversion.json）
  --locale155  155 Locale_*.sqlite 目录（文件名 155_<hash>.sqlite，表名即目标 .lsc 名）
  --pack       155 StaticData.pack（放到 cache/prdenv/<tag>/... 路径，首启免下载）

用法：
    python 打包服务端包.py \
        --publish <publish> --seed-zip <server-154.8.6.zip> --runtime <EpinelPS运行目录> \
        --locale155 <lsc_sqlite> --pack <StaticData.pack路径> \
        --out-dir <输出目录> --old-manifest <旧 server-manifest.json>
"""
import argparse
import hashlib
import io
import json
import os
import sqlite3
import sys
import tempfile
import zipfile
from datetime import datetime, timezone

PART_SIZE = 50 * 1024 * 1024  # 单分卷 50MiB：Gitee 单附件 < 100MB，且两卷均衡
SEED_FROM_154 = ["db.json", "epinelps.db", "gamecommon.json", "myCA.pem", "sodium.dll"]
LOCALE_154_KEEP = ["Locale_Monster.lsc", "Locale_Outpost.lsc", "Locale_Trigger.lsc"]


def sha256_bytes(data):
    return hashlib.sha256(data).hexdigest()


def sha256_file(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1024 * 1024), b""):
            h.update(chunk)
    return h.hexdigest()


def read_locale_sqlite_names(locale155_dir):
    out = {}
    for name in sorted(os.listdir(locale155_dir)):
        if not name.startswith("155_") or not name.endswith(".sqlite"):
            continue
        p = os.path.join(locale155_dir, name)
        try:
            con = sqlite3.connect("file:" + p.replace("\\", "/") + "?mode=ro", uri=True)
            table = con.execute(
                "SELECT name FROM sqlite_schema WHERE type='table' AND name LIKE '%Locale_%' AND name NOT LIKE 'sqlite_%'"
            ).fetchone()
            con.close()
        except sqlite3.Error as e:
            print(f"SKIP {name}: {e}")
            continue
        if table:
            out[table[0]] = p
    return out


def build(args):
    os.makedirs(args.out_dir, exist_ok=True)
    version = args.version
    zip_path = os.path.join(args.out_dir, f"server-{version}.zip")

    seed = zipfile.ZipFile(args.seed_zip)
    old_manifest = json.loads(io.open(args.old_manifest, encoding="utf-8-sig").read())
    locales = read_locale_sqlite_names(args.locale155)
    print(f"locale tables 155: {len(locales)} -> {', '.join(sorted(locales))}")

    # 1) 收集 (归档路径 -> 字节/文件路径)
    entries = {}  # arcname -> ("file", path) | ("bytes", data)

    for root, dirs, files in os.walk(args.publish):
        dirs.sort()
        for f in sorted(files):
            full = os.path.join(root, f)
            rel = os.path.relpath(full, args.publish).replace("\\", "/")
            entries[rel] = ("file", full)

    for name in SEED_FROM_154:
        if name not in seed.namelist():
            raise SystemExit(f"seed zip 缺 {name}")
        entries[name] = ("bytes", seed.read(name))

    for name in ("gameconfig.json", "gameversion.json"):
        p = os.path.join(args.runtime, name)
        if not os.path.isfile(p):
            raise SystemExit(f"runtime 缺 {name}: {p}")
        entries[name] = ("file", p)

    # 本地化：155 替换 + 154 未变更的 3 张
    for table, path in locales.items():
        entries[f"cache/local-locale/{table}.lsc"] = ("file", path)
    for name in LOCALE_154_KEEP:
        if f"cache/local-locale/{name}" in seed.namelist():
            entries[f"cache/local-locale/{name}"] = ("bytes", seed.read(f"cache/local-locale/{name}"))

    pack_rel = args.pack_rel.replace("\\", "/")
    entries[f"cache/prdenv/{pack_rel}"] = ("file", args.pack)

    print(f"entries: {len(entries)}")

    # 2) 写 zip（deflate，按路径排序，无目录项）
    with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED) as z:
        for arc in sorted(entries):
            kind, val = entries[arc]
            if kind == "file":
                z.write(val, arc)
            else:
                z.writestr(arc, val)

    total = os.path.getsize(zip_path)
    whole = sha256_file(zip_path)
    print(f"zip: {zip_path} {total:,} B sha256={whole}")

    # 3) 分卷
    parts = []
    idx = 1
    with open(zip_path, "rb") as f:
        while True:
            chunk = f.read(PART_SIZE)
            if not chunk:
                break
            pname = f"server-{version}.zip.{idx:03d}"
            ppath = os.path.join(args.out_dir, pname)
            with open(ppath, "wb") as o:
                o.write(chunk)
            parts.append({
                "url": f"{args.url_prefix}{pname}",
                "size": len(chunk),
                "sha256": sha256_bytes(chunk),
            })
            idx += 1
        if not parts:
            raise SystemExit("empty zip")

    released = datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
    manifest = {
        "schema": old_manifest.get("schema", 1),
        "product": old_manifest.get("product", "laplacehub-server"),
        "version": version,
        "totalSize": total,
        "sha256": whole,
        "extractTo": old_manifest.get("extractTo", "server\\EpinelPS"),
        "defaultAccount": old_manifest.get("defaultAccount", ""),
        "defaultPassword": old_manifest.get("defaultPassword", ""),
        "keepExisting": old_manifest.get("keepExisting", ["db.json"]),
        "parts": parts,
        "mirrors": old_manifest.get("mirrors", ["https://ghfast.top/", "https://gh-proxy.com/"]),
        "mirrorRules": args.mirror_rule,
        "releasedAt": released,
        "notes": args.notes,
    }
    man_path = os.path.join(args.out_dir, "server-manifest.json")
    with open(man_path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(manifest, f, ensure_ascii=False, indent=2)
        f.write("\n")
    print(f"manifest: {man_path} parts={len(parts)} sizes={[p['size'] for p in parts]}")
    return zip_path, man_path


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--publish", required=True)
    ap.add_argument("--seed-zip", required=True)
    ap.add_argument("--runtime", required=True)
    ap.add_argument("--locale155", required=True)
    ap.add_argument("--pack", required=True)
    ap.add_argument("--pack-rel", required=True,
                    help="相对 cache/prdenv 的路径，如 155-c959a47a8f/staticdata/data/qa-261231-12c/596648/mpk/StaticData.pack")
    ap.add_argument("--out-dir", required=True)
    ap.add_argument("--old-manifest", required=True)
    ap.add_argument("--version", default="155.6.11")
    ap.add_argument("--url-prefix", default="https://gitee.com/kabosu666/nikke_-epine-ips/releases/download/155.6.11/")
    ap.add_argument("--mirror-from", default="https://gitee.com/kabosu666/nikke_-epine-ips/releases/download/155.6.11/")
    ap.add_argument("--mirror-to", default="https://github.com/theifxzx666-blip/Nikke_Laplacehub/releases/download/server-155.6.11/")
    ap.add_argument("--notes", default="155.6.11: 上游 56ffec9 + 补丁 01–16 构建；155/935 配置；155 本地化表（12 新 + 3 沿用）；155 StaticData pack；种子 epinelps.db/db.json 沿用 154")
    args = ap.parse_args()
    args.mirror_rule = [{"from": args.mirror_from, "to": args.mirror_to}]
    build(args)


if __name__ == "__main__":
    sys.exit(main())
