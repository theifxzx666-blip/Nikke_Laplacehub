# -*- coding: utf-8 -*-
"""
发版后自检：逐条 HEAD 三份清单里的下载直链，确认「能下、且大小与清单一致」。

为什么需要这个：清单里的 tag / 文件名写错一个字，Gitee 那边就是整批 404，
而客户端看到的只是「下载失败」，分不清是网络问题还是清单写错。
这个脚本把判据收敛成一条命令：状态码不是 200/206，或 Content-Length ≠ 清单 size，就算不过。

用法：
    python 核心目录\\工具\\校验Gitee直链.py
    python 核心目录\\工具\\校验Gitee直链.py --skip-self      # 还没发版时跳过自更新那份

只读，不发任何写请求；Gitee 走直连（国内镜像套代理只会更慢）。
"""

import argparse
import json
import os
import ssl
import sys
import urllib.error
import urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
WS = os.path.dirname(os.path.dirname(HERE))          # 核心目录 -> 工位根
CLIENT_MANIFEST = os.path.join(WS, "20_交付", "client", "client-manifest.json")
SERVER_MANIFEST = os.path.join(WS, "20_交付", "server", "server-manifest.json")
RELEASE_DIR = os.path.join(WS, "临时车间", "release")


def _opener():
    ctx = ssl.create_default_context()
    ctx.check_hostname = False
    ctx.verify_mode = ssl.CERT_NONE
    return urllib.request.build_opener(
        urllib.request.ProxyHandler({}),             # Gitee 直连
        urllib.request.HTTPSHandler(context=ctx),
    )


OPENER = _opener()


def head(url):
    req = urllib.request.Request(url, method="HEAD", headers={"User-Agent": "Laplacehub-check"})
    try:
        with OPENER.open(req, timeout=60) as r:
            return r.status, int(r.headers.get("Content-Length") or 0)
    except urllib.error.HTTPError as e:
        return e.code, 0
    except Exception as e:                            # 超时 / DNS / 连接被重置
        return type(e).__name__, 0


def load(path):
    if not os.path.exists(path):
        return None
    with open(path, encoding="utf-8-sig") as f:
        return json.load(f)


def newest_release_manifest():
    """临时车间\\release\\<版本>\\manifest.json 里取最新的那份。"""
    if not os.path.isdir(RELEASE_DIR):
        return None
    cands = []
    for ver in os.listdir(RELEASE_DIR):
        p = os.path.join(RELEASE_DIR, ver, "manifest.json")
        if os.path.exists(p):
            cands.append((os.path.getmtime(p), p))
    return load(max(cands)[1]) if cands else None


def check(title, items):
    """items: [(标签, url, 期望字节数 or None)]"""
    print(f"\n=== {title}：{len(items)} 条")
    bad = 0
    for label, url, expect in items:
        status, size = head(url)
        ok = status in (200, 206) and (expect is None or size == expect)
        if not ok:
            bad += 1
        size_note = "" if expect is None else f"  清单={expect:,}"
        print(f"  [{'OK ' if ok else 'FAIL'}] {status} {size:,}B{size_note}  {label}")
        if not ok:
            print(f"         {url}")
    return bad


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--skip-self", action="store_true", help="跳过自更新清单（尚未发版时用）")
    args = ap.parse_args()

    total_bad = 0

    cm = load(CLIENT_MANIFEST)
    if cm:
        items = [(f"base.part{i:02d}", p["url"], p.get("size"))
                 for i, p in enumerate(cm.get("base", {}).get("parts") or [], 1)]
        if cm.get("files", {}).get("url"):
            items.append(("files", cm["files"]["url"], None))
        if cm.get("patches", {}).get("url"):
            items.append(("patches", cm["patches"]["url"], cm["patches"].get("size")))
        total_bad += check(f"客户端 {cm.get('version')}", items)
    else:
        print(f"跳过客户端：没有 {CLIENT_MANIFEST}")

    sm = load(SERVER_MANIFEST)
    if sm:
        items = [(f"part{i:02d}", p["url"], p.get("size"))
                 for i, p in enumerate(sm.get("parts") or [], 1)]
        total_bad += check(f"服务端 {sm.get('version')}", items)
    else:
        print(f"跳过服务端：没有 {SERVER_MANIFEST}")

    if not args.skip_self:
        lm = newest_release_manifest()
        if lm:
            items = []
            for a in lm.get("assets") or []:
                # 自更新的 Gitee 直链在 mirrors 里（第一位），assets[].url 是 GitHub
                for u in (a.get("mirrors") or []):
                    if "gitee.com" in u:
                        items.append((f"self {lm.get('version')} {a.get('os')}", u, a.get("size")))
                        break
            if items:
                total_bad += check(f"工作台 {lm.get('version')}", items)
            else:
                print(f"\n跳过工作台：{lm.get('version')} 的清单里没有 Gitee 直链"
                      "（1.40.8 之前的清单没有，1.40.9 起发布脚本会写）")
        else:
            print(f"跳过工作台：{RELEASE_DIR} 下没有 manifest.json")

    print(f"\n合计失败 {total_bad} 条")
    return 1 if total_bad else 0


if __name__ == "__main__":
    sys.exit(main())
