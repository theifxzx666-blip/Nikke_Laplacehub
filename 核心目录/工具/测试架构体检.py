"""验证主题 token 与启动对话框边界，测试材料保留在 D 盘临时车间。"""
import importlib.util
import json
from pathlib import Path
import sys
import uuid

ROOT = Path(__file__).resolve().parents[2]
spec = importlib.util.spec_from_file_location("architecture_gate", Path(__file__).with_name("架构体检.py"))
gate = importlib.util.module_from_spec(spec)
sys.modules[spec.name] = gate
spec.loader.exec_module(gate)


def main():
    scratch = ROOT / "临时车间" / "架构门禁测试" / uuid.uuid4().hex
    cases = [
        ("Theme/Tokens.xaml", '<Border Background="#FFDC47" FontSize="12" CornerRadius="6"/>', {}),
        ("Views/Example.xaml", '<Border Background="#FFDC47" FontSize="12" CornerRadius="6"/>', {"ui_hex": 1, "ui_font_size": 1, "ui_corner_radius": 1}),
        ("Services/StartupDialog.cs", "MessageBox.Show(text, title);", {}),
        ("Views/Example.cs", "MessageBox.Show(text, title);", {"messagebox": 1}),
        ("Views/Example.cs", "StartupDialog.Info(title, text);", {"layer_hits": 1}),
        ("App.xaml.cs", "StartupDialog.Info(title, text);", {}),
        ("Core/Example.cs", "try { Read(); } catch { }", {"empty_catch": 1}),
    ]
    for index, (name, text, expected) in enumerate(cases):
        root = scratch / str(index) / "src"
        path = root / name
        path.parent.mkdir(parents=True)
        path.write_text(text, encoding="utf-8")
        counts = gate.baseline_counts(gate.build(root))
        for key, value in counts.items():
            assert value == expected.get(key, 0), (name, key, counts, expected)
    result = {"passed": len(cases), "total": len(cases), "baselineChanged": False, "scratch": str(scratch)}
    (scratch / "results.json").write_text(json.dumps(result, ensure_ascii=False, indent=2)+"\n", encoding="utf-8")
    print(json.dumps(result, ensure_ascii=False))


if __name__ == "__main__":
    main()
