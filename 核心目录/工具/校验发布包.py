# -*- coding: utf-8 -*-
r"""校验发布包（Laplacehub-v*.zip）的三件套：exe / docs / 补丁集。

为什么要有这个工具：2026-12-13 之前 发布.ps1 只 New-Item 一个空的 补丁\ 目录，
Compress-Archive 又把空目录静默丢掉，于是包内一个补丁都没有 ——
「版更管理 · EpinelPS」的补丁集在任何机器上都显示「未找到」，
T2 一键更新在 UPD-2002「找不到 补丁\\apply-patches.ps1」处直接失败。
发版后跑一遍这个脚本，比翻 zip 可靠。

用法：
    python 核心目录/工具/校验发布包.py                 # 校验 20_交付 下最新的 zip
    python 核心目录/工具/校验发布包.py <zip 路径>
    python 核心目录/工具/校验发布包.py <zip 路径> --patch-src <补丁源目录>
"""
import glob
import hashlib
import io
import json
import os
import sys
import zipfile

PATCH_DIR_NAMES = ("补丁/", "补丁\\")


def decode_name(info):
    """Compress-Archive 对非 ASCII 名可能不写 UTF-8 标志，zipfile 会按 cp437 解。"""
    name = info.filename
    if any(c in name for c in PATCH_DIR_NAMES):
        return name
    try:
        raw = name.encode("cp437")
    except UnicodeEncodeError:
        return name
    for enc in ("utf-8", "gbk"):
        try:
            fixed = raw.decode(enc)
        except UnicodeDecodeError:
            continue
        if "补丁" in fixed:
            return fixed
    return name


def main():
    args = [a for a in sys.argv[1:]]
    check_src = None
    if "--patch-src" in args:
        i = args.index("--patch-src")
        check_src = args[i + 1]
        del args[i:i + 2]

    root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))   # 工位根
    if args:
        zp = args[0]
    else:
        hits = sorted(glob.glob(os.path.join(root, "20_交付", "Laplacehub-v*-win-x64.zip")),
                      key=os.path.getmtime)
        if not hits:
            print("FAIL 找不到发布包：20_交付/Laplacehub-v*-win-x64.zip")
            return 2
        zp = hits[-1]

    print("包：%s（%.1f MB）" % (os.path.basename(zp), os.path.getsize(zp) / 1048576.0))
    fails, warns = [], []

    with zipfile.ZipFile(zp) as z:
        entries = [(decode_name(i), i) for i in z.infolist()]
        names = [n for n, _ in entries]

        patches = sorted(n for n in names
                         if any(n.startswith(p) for p in PATCH_DIR_NAMES) and n.lower().endswith(".patch"))
        has_apply = any(n.lower().endswith("apply-patches.ps1") for n in names)
        has_exe = "Laplacehub.exe" in names
        has_docs = any(n.startswith("docs/") for n in names)
        has_manifest = "manifest.json" in names

        print("  exe=%s docs=%s 包内 manifest=%s 补丁 %d 个 apply-patches.ps1=%s"
              % ("有" if has_exe else "无", "有" if has_docs else "无",
                 "有" if has_manifest else "无", len(patches), "有" if has_apply else "无"))

        if not has_exe:
            fails.append("包内没有 Laplacehub.exe")
        if not patches:
            fails.append("包内没有 补丁/*.patch —— 版更管理会显示「补丁集 未找到」，一键更新会 UPD-2002 失败")
        if not has_apply:
            fails.append("包内缺 补丁/apply-patches.ps1 —— 一键更新找不到入口脚本")
        for p in patches[:12]:
            print("    · " + p)
        if len(patches) > 12:
            print("    · …（共 %d 个）" % len(patches))

        # 包内清单记的是 exe 的 sha256
        if has_manifest:
            try:
                pm = json.loads(z.read("manifest.json").decode("utf-8-sig"))
                asset = (pm.get("assets") or [{}])[0]
                exe_sha = hashlib.sha256(z.read("Laplacehub.exe")).hexdigest()
                if asset.get("sha256") and asset["sha256"] != exe_sha:
                    fails.append("包内 manifest 的 exe sha256 与包内 exe 不一致")
                if pm.get("patches") is None:
                    warns.append("包内 manifest 没有 patches 字段（新版发布脚本会写）")
                elif pm["patches"] != len(patches):
                    fails.append("包内 manifest 记 patches=%s，实际 %d 个" % (pm["patches"], len(patches)))
                print("  包内清单 version=%s patches=%s" % (pm.get("version"), pm.get("patches")))
            except Exception as e:
                fails.append("包内 manifest.json 解析失败：%s" % e)

        if check_src:
            src = sorted(f for f in os.listdir(check_src) if f.lower().endswith(".patch"))
            got = {n.rsplit("/", 1)[-1] for n in patches}
            missing = [f for f in src if f not in got]
            extra = sorted(got - set(src))
            if missing:
                fails.append("补丁源里有 %d 个没进包：%s" % (len(missing), "、".join(missing[:5])))
            if extra:
                warns.append("包里有补丁源没有的文件：%s" % "、".join(extra[:5]))
            print("  与补丁源对账：源 %d 个 / 包 %d 个" % (len(src), len(got)))

    for w in warns:
        print("WARN " + w)
    if fails:
        for f in fails:
            print("FAIL " + f)
        return 1
    print("OK 发布包校验通过：exe + docs + %d 个补丁 + apply-patches.ps1" % len(patches))
    return 0


if __name__ == "__main__":
    sys.exit(main())
