#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""Laplacehub 架构体检（可复跑门禁）。

用法：
  python 架构体检.py                       # 人读报告（stdout markdown）
  python 架构体检.py --md 报告.md           # 存盘 + 打印
  python 架构体检.py --json 指标.json       # 机器读
  python 架构体检.py --gate                 # 门禁模式：有硬违规时退出码 1

硬违规（--gate 下 exit 1）：
  1. src 里出现整份旧版副本（bootstrap-*）——禁止在旧副本上继续开发
  2. 同一份源码内容出现两份（活代码内重复文件）
  3. 活代码字符串里写死盘符绝对路径
  4. 活代码里 System.Windows.* 相关引用出现在 Domain/Platform/Infrastructure（分层越界，目录存在时检查）

软提示（只报不拦）：
  空 catch、MessageBox 数、静态 HttpClient / JsonSerializerOptions 数、
  死类候选（类名在其它文件 0 引用）、超大文件、缺 sln/tests、未使用的包依赖。

只读脚本：不修改任何文件。
"""
from __future__ import annotations

import sys as _sys

# CI（Windows runner）默认 stdout 是 cp1252，打印中文会 UnicodeEncodeError；统一改 UTF-8
for _stream in (_sys.stdout, _sys.stderr):
    try:
        if _stream and (_stream.encoding or "").lower() not in ("utf-8", "utf8"):
            _stream.reconfigure(encoding="utf-8")
    except Exception:
        pass

import argparse
import hashlib
import json
import os
import re
import sys
from dataclasses import dataclass, field
from pathlib import Path

EXCLUDE_DIRS = {"obj", "bin", "release", "publish", "临时车间", ".vs", ".git"}
SOURCE_EXT = {".cs", ".xaml"}

# 分层越界检查用（P0 重构后目录存在才生效）
DOMAIN_DIRS = {"Domain", "Platform", "Infrastructure"}
UI_NAMESPACES = ("System.Windows", "System.Windows.Controls", "Wpf.Ui")

# 允许出现原始色值/字号的文件（设计 token 的唯一出处）
TOKEN_FILES = {"App.xaml", "Theme/Tokens.xaml", "Services/ThemeService.cs"}
# 启动期没有主题与依赖容器，原生提示集中在这一处。页面仍禁止直接调用。
NATIVE_DIALOG_FILES = {"Services/StartupDialog.cs"}
# 非桌面 UI 的颜色常量（新闻页注入的 CSS），不计入 ui_hex 漂移
EXEMPT_UI_FILES = {"Core/NewsRepair.cs"}

PATTERNS = {
    "empty_catch": re.compile(r"catch\s*(\([^)]*\))?\s*\{\s*\}"),
    "messagebox": re.compile(r"MessageBox\.Show\("),
    "http_client": re.compile(r"static\s+readonly\s+HttpClient|new\s+HttpClient\("),
    "json_options": re.compile(r"JsonSerializerOptions\s+\w+\s*="),
    "ct_none": re.compile(r"CancellationToken\.None"),
    "dispatcher": re.compile(r"Dispatcher\.(BeginInvoke|Invoke)\("),
    "task_run": re.compile(r"Task\.Run\("),
    "path_combine_cfg": re.compile(r"Path\.Combine\(cfg\.(Root|ClientRoot|ServerDir)"),
    "drive_literal": re.compile(r'"[A-Za-z]:\\\\'),
    "sha256_def": re.compile(r"static\s+.*\bSha256File\("),
    "version_parse": re.compile(r"static\s+.*\b(ParseVersion|ExtractVersion)\("),
    # UI 设计语言漂移（新增即违规）：色值/字号写死在页面里，而不是走 tokens
    "ui_hex": re.compile(r"#[0-9A-Fa-f]{6,8}\b"),
    "ui_font_size": re.compile(r"FontSize\s*=\s*\"?[0-9.]+"),
    "ui_corner_radius": re.compile(r"CornerRadius\s*=\s*\"?[0-9.,]+"),
}

CLASS_RE = re.compile(r"^\s*(?:public|internal|private|protected)?\s*(?:sealed\s+|static\s+|abstract\s+|partial\s+)*(class|record|enum|struct)\s+(\w+)")
CSPROJ_PKG_RE = re.compile(r'<PackageReference\s+Include="([^"]+)"')


@dataclass
class FileInfo:
    rel: str
    area: str
    loc: int
    rel_path: Path
    sha: str


@dataclass
class Report:
    files: list[FileInfo] = field(default_factory=list)
    duplicates: list[list[str]] = field(default_factory=list)
    counts: dict = field(default_factory=dict)
    dead_candidates: list[tuple[str, str, int]] = field(default_factory=list)
    drive_hits: list[tuple[str, int, str]] = field(default_factory=list)
    layer_hits: list[tuple[str, int, str]] = field(default_factory=list)
    legacy_dirs: list[tuple[str, int, int]] = field(default_factory=list)
    packages: list[str] = field(default_factory=list)
    has_sln: bool = False
    has_tests: bool = False


def iter_source(root: Path):
    for path in root.rglob("*"):
        if not path.is_file() or path.suffix.lower() not in SOURCE_EXT:
            continue
        if any(part in EXCLUDE_DIRS or part.startswith("bootstrap-") for part in path.relative_to(root).parts):
            continue
        yield path


def count_loc(path: Path) -> int:
    try:
        return sum(1 for _ in path.open("r", encoding="utf-8", errors="ignore"))
    except OSError:
        return 0


def build(root: Path) -> Report:
    rep = Report()
    texts: dict[str, str] = {}

    for path in iter_source(root):
        rel = path.relative_to(root).as_posix()
        area = rel.split("/")[0] if "/" in rel else "(root)"
        data = path.read_bytes()
        rep.files.append(FileInfo(rel, area, count_loc(path), path, hashlib.sha1(data).hexdigest()))
        texts[rel] = data.decode("utf-8", errors="ignore")

    by_sha: dict[str, list[str]] = {}
    for fi in rep.files:
        by_sha.setdefault(fi.sha, []).append(fi.rel)
    rep.duplicates = [sorted(v) for v in by_sha.values() if len(v) > 1]

    for key, rx in PATTERNS.items():
        total = 0
        for rel, t in texts.items():
            # 色值/字号/圆角的「唯一定义处」：主题字典与 ThemeService 允许出现原始值
            if key.startswith("ui_") and (rel in TOKEN_FILES or rel in EXEMPT_UI_FILES):
                continue
            if key == "messagebox" and rel in NATIVE_DIALOG_FILES:
                continue
            total += len(rx.findall(t))
        rep.counts[key] = total

    # 死类候选：类名在其它文件出现 0 次
    all_text = "\n".join(texts.values())
    for rel, text in texts.items():
        for m in CLASS_RE.finditer(text):
            name = m.group(2)
            if len(name) <= 3:
                continue
            others = sum(len(re.findall(r"\b" + re.escape(name) + r"\b", t))
                         for r, t in texts.items() if r != rel)
            if others == 0:
                rep.dead_candidates.append((name, rel, count_loc(Path(root, rel))))

    # 硬编码盘符
    for rel, text in texts.items():
        for i, line in enumerate(text.splitlines(), 1):
            for m in PATTERNS["drive_literal"].finditer(line):
                rep.drive_hits.append((rel, i, line.strip()[:120]))

    # 分层越界（目录存在才检查）
    for rel, text in texts.items():
        first = rel.split("/")[0]
        if first not in DOMAIN_DIRS:
            continue
        for ns in UI_NAMESPACES:
            if f"using {ns}" in text:
                rep.layer_hits.append((rel, 0, f"using {ns}"))
                break

    # 原生对话框只供启动入口使用，页面不可借包装类绕开门禁。
    for rel, text in texts.items():
        if "StartupDialog." in text and rel not in {"App.xaml.cs", "Program.cs", "Services/StartupDialog.cs"}:
            rep.layer_hits.append((rel, 0, "启动期原生对话框被非启动页面调用"))

    # 旧副本
    for d in root.iterdir():
        if d.is_dir() and d.name.startswith("bootstrap-"):
            files = [p for p in d.rglob("*") if p.is_file()]
            size = sum(p.stat().st_size for p in files if p.exists())
            rep.legacy_dirs.append((d.name, len(files), size))
    for d in root.iterdir():
        if d.is_dir() and d.name in {"release", "publish"}:
            files = [p for p in d.rglob("*") if p.is_file()]
            size = sum(p.stat().st_size for p in files if p.exists())
            rep.legacy_dirs.append((d.name + "（源码树内的构建产物）", len(files), size))

    csproj = next(root.glob("*.csproj"), None)
    if csproj is not None:
        rep.packages = sorted(set(CSPROJ_PKG_RE.findall(csproj.read_text(encoding="utf-8", errors="ignore"))))

    rep.has_sln = any(root.glob("*.sln")) or any(root.parent.glob("*.sln"))
    rep.has_tests = any(p.is_dir() and "test" in p.name.lower() for p in root.parent.iterdir())
    return rep


def fmt_size(n: int) -> str:
    for unit in ("B", "KB", "MB", "GB"):
        if n < 1024 or unit == "GB":
            return f"{n:.0f}{unit}" if unit == "B" else f"{n:.1f}{unit}"
        n /= 1024
    return f"{n:.1f}GB"


def to_markdown(rep: Report) -> str:
    out: list[str] = []
    total_loc = sum(f.loc for f in rep.files)
    out.append(f"# Laplacehub 架构体检\n")
    out.append(f"- 源文件：**{len(rep.files)}** 个，代码行：**{total_loc:,}**\n")

    areas: dict[str, list[FileInfo]] = {}
    for f in rep.files:
        areas.setdefault(f.area, []).append(f)
    out.append("## 分区规模\n")
    out.append("| 区域 | 文件 | 代码行 | 占比 |")
    out.append("| :--- | ---: | ---: | ---: |")
    for area, files in sorted(areas.items(), key=lambda kv: -sum(f.loc for f in kv[1])):
        loc = sum(f.loc for f in files)
        out.append(f"| `{area}` | {len(files)} | {loc:,} | {loc / total_loc * 100:.0f}% |")

    out.append("\n## 最大文件（重构优先级参考）\n")
    out.append("| 文件 | 代码行 |")
    out.append("| :--- | ---: |")
    for f in sorted(rep.files, key=lambda x: -x.loc)[:12]:
        out.append(f"| `{f.rel}` | {f.loc:,} |")

    out.append("\n## 重复与耦合\n")
    c = rep.counts
    out.append(f"- 活代码内重复文件：**{len(rep.duplicates)}** 组")
    for group in rep.duplicates[:10]:
        out.append(f"  - {' ｜ '.join(group)}")
    out.append(f"- 空 catch：**{c['empty_catch']}** ｜ MessageBox：**{c['messagebox']}** ｜ `CancellationToken.None`：**{c['ct_none']}**")
    out.append(f"- 静态/新建 HttpClient：**{c['http_client']}** ｜ JsonSerializerOptions：**{c['json_options']}**")
    out.append(f"- 版本解析实现：**{c['version_parse']}** ｜ Sha256File 实现：**{c['sha256_def']}**")
    out.append(f"- `Path.Combine(cfg.Root…` 直拼：**{c['path_combine_cfg']}** ｜ Dispatcher：**{c['dispatcher']}** ｜ Task.Run：**{c['task_run']}**")

    out.append("\n## UI 设计语言漂移（存量为基线，新增即拦）\n")
    out.append(f"- 页面里写死色值：**{c.get('ui_hex', 0)}** 处（只允许 `App.xaml` / `ThemeService` 定义 token）")
    out.append(f"- 页面里写死字号：**{c.get('ui_font_size', 0)}** 处 ｜ 写死圆角：**{c.get('ui_corner_radius', 0)}** 处")
    out.append(f"- 系统 MessageBox：**{c.get('messagebox', 0)}** 处（统一走 AppDialog / IDialogService）")

    if rep.dead_candidates:
        out.append("\n## 死代码候选（类名在其它文件 0 引用，需人工确认 XAML/反射）\n")
        out.append("| 类 | 文件 | 行数 |")
        out.append("| :--- | :--- | ---: |")
        for name, rel, loc in sorted(rep.dead_candidates, key=lambda x: -x[2])[:15]:
            out.append(f"| `{name}` | `{rel}` | {loc} |")

    if rep.legacy_dirs:
        out.append("\n## 源码树里的旧副本 / 构建产物\n")
        out.append("| 目录 | 文件 | 体积 |")
        out.append("| :--- | ---: | ---: |")
        for name, n, size in rep.legacy_dirs:
            out.append(f"| `{name}` | {n:,} | {fmt_size(size)} |")

    if rep.drive_hits:
        out.append("\n## 硬编码绝对路径（跨环境风险）\n")
        for rel, line, text in rep.drive_hits[:20]:
            out.append(f"- `{rel}:{line}` {text}")

    if rep.layer_hits:
        out.append("\n## 分层越界\n")
        for rel, _, detail in rep.layer_hits:
            out.append(f"- `{rel}`：{detail}")

    out.append("\n## 工程基线\n")
    out.append(f"- 解决方案文件（.sln）：{'有' if rep.has_sln else '**缺**'}")
    out.append(f"- 测试工程：{'有' if rep.has_tests else '**缺**'}")
    out.append(f"- NuGet 依赖：{', '.join(rep.packages) if rep.packages else '（无）'}")
    out.append("\n> 本报告由 `核心目录\\工具\\架构体检.py` 生成，可复跑。")
    return "\n".join(out) + "\n"


def to_json(rep: Report) -> str:
    return json.dumps({
        "files": len(rep.files),
        "loc": sum(f.loc for f in rep.files),
        "duplicates": rep.duplicates,
        "counts": rep.counts,
        "dead_candidates": [{"name": n, "file": r, "loc": l} for n, r, l in rep.dead_candidates],
        "drive_hits": [{"file": r, "line": l, "text": t} for r, l, t in rep.drive_hits],
        "layer_hits": [{"file": r, "detail": d} for r, _, d in rep.layer_hits],
        "legacy_dirs": [{"name": n, "files": c, "bytes": s} for n, c, s in rep.legacy_dirs],
        "packages": rep.packages,
        "has_sln": rep.has_sln,
        "has_tests": rep.has_tests,
    }, ensure_ascii=False, indent=2)


def gate_violations(rep: Report) -> list[str]:
    bad: list[str] = []
    if rep.legacy_dirs:
        bad.append("源码树里还有旧副本/构建产物：" + "、".join(n for n, _, _ in rep.legacy_dirs))
    if rep.duplicates:
        bad.append(f"活代码内有 {len(rep.duplicates)} 组重复文件")
    if rep.drive_hits:
        bad.append(f"有 {len(rep.drive_hits)} 处写死盘符绝对路径")
    if rep.layer_hits:
        bad.append(f"有 {len(rep.layer_hits)} 处分层越界（Domain 引用了 WPF）")
    return bad


def baseline_counts(rep: Report) -> dict:
    """把当前违规折算成可比较的计数，用于『存量债 + 零新增』门禁。"""
    return {
        "legacy_dirs": len(rep.legacy_dirs),
        "duplicates": len(rep.duplicates),
        "drive_hits": len(rep.drive_hits),
        "layer_hits": len(rep.layer_hits),
        # UI 漂移：页面里写死色值/字号/圆角、用 MessageBox 替代统一弹窗
        "ui_hex": rep.counts.get("ui_hex", 0),
        "ui_font_size": rep.counts.get("ui_font_size", 0),
        "ui_corner_radius": rep.counts.get("ui_corner_radius", 0),
        "messagebox": rep.counts.get("messagebox", 0),
        "empty_catch": rep.counts.get("empty_catch", 0),
    }


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--root", default=str(Path(__file__).resolve().parents[2] / "src"))
    ap.add_argument("--md")
    ap.add_argument("--json")
    ap.add_argument("--gate", action="store_true")
    ap.add_argument("--baseline", help="存量基线 JSON；给了之后只拦『新增』违规")
    ap.add_argument("--write-baseline", help="把当前违规写成基线文件（登记存量债用）")
    args = ap.parse_args()

    root = Path(args.root).resolve()
    if not root.is_dir():
        print(f"找不到源码目录：{root}", file=sys.stderr)
        return 2

    rep = build(root)
    text = to_markdown(rep)
    print(text)
    if args.md:
        Path(args.md).write_text(text, encoding="utf-8")
    if args.json:
        Path(args.json).write_text(to_json(rep), encoding="utf-8")

    if args.write_baseline:
        Path(args.write_baseline).write_text(
            json.dumps(baseline_counts(rep), ensure_ascii=False, indent=2), encoding="utf-8")
        print(f"\n[baseline] 已写入 {args.write_baseline}：{baseline_counts(rep)}")

    if args.gate:
        current = baseline_counts(rep)
        if args.baseline and Path(args.baseline).exists():
            base = json.loads(Path(args.baseline).read_text(encoding="utf-8"))
            added = {k: v - int(base.get(k, 0)) for k, v in current.items()}
            grew = {k: v for k, v in added.items() if v > 0}
            if grew:
                print("\n[GATE] 未通过：出现新增违规（存量债另计）", file=sys.stderr)
                for k, v in grew.items():
                    print(f"  - {k}：新增 {v}（基线 {base.get(k, 0)} → 现在 {current[k]}）", file=sys.stderr)
                return 1
            print(f"\n[GATE] 通过（存量债 {current}，本次零新增）")
            return 0

        bad = gate_violations(rep)
        if bad:
            print("\n[GATE] 未通过：", file=sys.stderr)
            for b in bad:
                print("  - " + b, file=sys.stderr)
            print("  （存量债可先用 --write-baseline 登记，再以 --baseline 跑『零新增』门禁）", file=sys.stderr)
            return 1
        print("\n[GATE] 通过")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
