# -*- coding: utf-8 -*-
"""测试包打包（正式入库版，源头在 src\\scripts\\pack-release.py）。

同一份 publish 输出出两种产物，用于「换机器双击起不来」这类排查：

A) 单文件自包含（自解压）        → Laplacehub-v<VER>-win-x64-r2.zip
B) 多文件自包含（解压即用，不做自解压）→ Laplacehub-v<VER>-win-x64-folder.zip

两种都断言：无 pdb / 补丁齐全 / manifest 回读一致 / 包内 diag.retry 与源一致。

前置：先跑 publish 出两个目录（见 src\\scripts\\打包客户端.ps1 与本文件顶部注释）：
  single: 临时车间\\publish\\<VER>          PublishSingleFile=true
  folder: 临时车间\\publish-folder\\<VER>   PublishSingleFile=false
用法：python src\\scripts\\pack-release.py [版本号]
不传版本号则用 DEFAULT_VER。补丁数、docs、diag/retry 全部从仓库取，不读临时目录。
"""
import hashlib, json, os, re, shutil, sys, zipfile
from datetime import datetime, timezone

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
PATCH_SRC = os.path.join(os.path.dirname(ROOT),
                         r"双服切换\补丁")
DOCS_SRC = os.path.join(ROOT, r"src\docs")
SCRIPTS = os.path.join(ROOT, r"src\scripts")
DIAG_SRC = os.path.join(SCRIPTS, "diag.bat")
RETRY_SRC = os.path.join(SCRIPTS, "retry.bat")
RUNTRACE_SRC = os.path.join(SCRIPTS, "run-trace.bat")
def _csproj_version() -> str:
    """版本号只从 csproj 出 —— 手写常量必然有一天和 <Version> 对不上
    （2026-12-14 就是这样：csproj 已 1.40.16，包名还叫 1.40.15，manifest 也跟着错）。"""
    try:
        text = open(os.path.join(ROOT, r"src\Laplacehub.csproj"), encoding="utf-8-sig").read()
        m = re.search(r"<Version>\s*([0-9][0-9.]*)\s*</Version>", text)
        return m.group(1) if m else "0.0.0"
    except Exception:
        return "0.0.0"


DEFAULT_VER, MINVER = _csproj_version(), "1.16.0"
VER = (sys.argv[1].strip() if len(sys.argv) > 1 else DEFAULT_VER)
REL = os.path.join(ROOT, "临时车间", "release", VER)
os.makedirs(REL, exist_ok=True)   # 新版本号首次打包时目录还不存在，缺这行会 FileNotFoundError

VARIANTS = [
    # (标签, 发布目录, 产物名, 布局)
    # CHG-85：**只发单文件**。多文件自包含（PublishSingleFile=false）在本机实测会卡死在
    # `VelopackApp.Build()`（进程活着、CPU 0、无窗口、无异常）—— 2026-12-14 17:00 用计划任务
    # 在 F://LH-nor2r 复现（有/无 R2R 都一样），而同一份代码的单文件包正常起界面。
    ("single", os.path.join(ROOT, "临时车间", "publish", VER),
     f"Laplacehub-v{VER}-win-x64.zip", "single-file"),
]


def sha256(p):
    h = hashlib.sha256()
    with open(p, "rb") as f:
        for b in iter(lambda: f.read(1 << 20), b""):
            h.update(b)
    return h.hexdigest()


def notes_from_changelog():
    lines = open(os.path.join(ROOT, r"src\CHANGELOG.md"), encoding="utf-8").read().splitlines()
    start = next(i for i, l in enumerate(lines) if re.match(r"^##\s+" + re.escape(VER), l))
    heads = []
    for l in lines[start + 1:]:
        t = l.strip()
        if t.startswith("## "):
            break
        if t.startswith("### "):
            heads.append(t[4:])
    heads = [h for h in heads if not re.match(r"^(验证|测试|回归|备注)", h)]
    text = "；".join(heads)
    text = re.sub(r"（CHG-[^）]*）|\(CHG-[^)]*\)", "", text)
    text = re.sub(r"\*\*|`", "", text)
    text = re.sub(r"\s+", " ", text).strip()
    if len(text) > 400:
        text = text[:400] + "…"
    return f"Laplacehub {VER}：{text}"


notes = notes_from_changelog()
now = datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
patches = sorted(f for f in os.listdir(PATCH_SRC) if f.endswith(".patch"))

results = []
for tag, pub, zip_name, layout in VARIANTS:
    assert os.path.isdir(pub), f"{tag}: 发布目录不存在 {pub}"

    # ── 清掉调试符号（发布脚本硬约束）──
    pdbs = [os.path.join(r, f) for r, _, fs in os.walk(pub) for f in fs if f.lower().endswith(".pdb")]
    for p in pdbs:
        os.remove(p)

    # ── 补丁集 / docs / diag.bat ──
    pdir = os.path.join(pub, "补丁")
    shutil.rmtree(pdir, ignore_errors=True)
    shutil.copytree(PATCH_SRC, pdir)
    ddir = os.path.join(pub, "docs")
    shutil.rmtree(ddir, ignore_errors=True)
    shutil.copytree(DOCS_SRC, ddir)
    shutil.copy2(DIAG_SRC, os.path.join(pub, "diag.bat"))
    shutil.copy2(RETRY_SRC, os.path.join(pub, "retry.bat"))
    shutil.copy2(RUNTRACE_SRC, os.path.join(pub, "run-trace.bat"))

    got_patches = sorted(f for f in os.listdir(pdir) if f.endswith(".patch"))
    assert got_patches == patches, f"{tag}: 补丁不一致 {len(got_patches)}/{len(patches)}"
    assert os.path.isfile(os.path.join(pdir, "apply-patches.ps1"))
    assert os.path.isfile(os.path.join(pdir, "build-server.ps1"))

    # ── 包内 manifest.json ──
    exe = os.path.join(pub, "Laplacehub.exe")
    exe_sha = sha256(exe)
    asset_url = (f"https://github.com/theifxzx666-blip/Nikke_Laplacehub/releases/download/"
                 f"v{VER}/{zip_name}")
    gitee_url = (f"https://gitee.com/kabosu666/nikke_laplacehub/releases/download/"
                 f"v{VER}/{zip_name}")
    pkg = {"schema": 1, "product": "laplacehub", "channel": "stable", "purpose": "package",
           "version": VER, "minVersion": MINVER, "publishedAt": now, "notes": notes,
           "layout": layout, "patches": len(patches),
           "assets": [{"os": "win-x64", "url": asset_url, "size": os.path.getsize(exe),
                       "sha256": exe_sha, "entry": "Laplacehub.exe"}]}
    with open(os.path.join(pub, "manifest.json"), "w", encoding="utf-8") as f:
        json.dump(pkg, f, ensure_ascii=False, indent=2)

    # ── zip（条目分隔符用反斜杠，与 Compress-Archive 一致）──
    zip_path = os.path.join(REL, zip_name)
    if os.path.exists(zip_path):
        os.remove(zip_path)
    n = 0
    with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED, compresslevel=6) as z:
        for r, _, fs in os.walk(pub):
            for f in fs:
                full = os.path.join(r, f)
                relp = os.path.relpath(full, pub).replace("/", "\\")
                # 每台机的运行痕迹不该进包
                if relp.startswith("logs\\"):
                    continue
                z.write(full, relp)
                n += 1

    # ── 回读断言 ──
    with zipfile.ZipFile(zip_path) as z:
        names = z.namelist()
        in_patch = [x for x in names if x.startswith("补丁\\") or x.startswith("补丁/")]
        zp = sum(1 for x in in_patch if x.lower().endswith(".patch"))
        assert zp == len(patches), f"{tag}: 包内补丁 {zp}/{len(patches)}"
        assert any(x.lower().endswith("apply-patches.ps1") for x in in_patch), f"{tag}: 缺 apply"
        assert all(k in names for k in ("manifest.json", "diag.bat", "retry.bat", "run-trace.bat")), f"{tag}: 缺 manifest/diag/retry/run-trace"
        assert "Laplacehub.exe" in names, f"{tag}: 缺 exe"
        got = z.read("manifest.json").decode("utf-8-sig").replace("\r\n", "\n")
        assert got == json.dumps(pkg, ensure_ascii=False, indent=2), f"{tag}: manifest 回读不一致"
        bad = [x for x in names if x.lower().endswith(".pdb")]
        assert not bad, f"{tag}: 包内仍有 pdb {bad}"
        # 包内诊断脚本必须与仓库源逐字节一致（CHG-83 曾把改坏的版本打进包）
        for nm, src in (("diag.bat", DIAG_SRC), ("retry.bat", RETRY_SRC), ("run-trace.bat", RUNTRACE_SRC)):
            assert z.read(nm) == open(src, "rb").read(), f"{tag}: 包内 {nm} 与源不一致"

    results.append((tag, zip_path, os.path.getsize(zip_path), n,
                    sha256(zip_path), exe_sha, len(patches)))

for tag, zp, size, n, zs, es, pc in results:
    print(f"[{tag}] {os.path.basename(zp)}")
    print(f"  size={size:,} B  entries={n}  patches={pc}+2")
    print(f"  zip  sha256={zs}")
    print(f"  exe  sha256={es}")
print("notes:", notes[:100])
