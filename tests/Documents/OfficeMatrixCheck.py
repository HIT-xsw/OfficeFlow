"""Independent, optional readback for synthetic OfficeMatrix.cjs output.

Requires pypdf and pypdfium2 on the test host only. Does not launch Office.
"""
from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path

import pypdf
import pypdfium2 as pdfium

EXPECTED = {
    "docx": ["培训通知0007", "报到地点0008"],
    "xlsx": ["培训项目0007", "材料领取0008"],
    "pptx": ["会议通知0007", "会场安排0008"],
}


def require(condition: bool, message: str) -> None:
    if not condition:
        raise ValueError(message)


def inspect_pdf(path: Path, extension: str) -> tuple[list[str], list[str]]:
    fonts: set[str] = set()
    dimensions: list[str] = []
    reader = pypdf.PdfReader(path)
    for page in reader.pages:
        resources = page["/Resources"].get_object()
        if "/Font" in resources:
            for font in resources["/Font"].get_object().values():
                fonts.add(str(font.get_object().get("/BaseFont", "")).split("+")[-1].strip("/"))
    with pdfium.PdfDocument(path) as doc:
        require(len(doc) == 2, f"{path.name} 页数不同")
        for n, page in enumerate(doc):
            text = page.get_textpage()
            try:
                actual = "".join(text.get_text_range().split())
                require(actual == EXPECTED[extension][n], f"{path.name} 第 {n + 1} 页内容与预期不符 {actual!r}")
                w, h = page.get_size()
                dimensions.append(f"{w:.1f} × {h:.1f}")
                for pos in range(text.count_chars()):
                    if text.get_text_range(pos, 1).strip():
                        x1, y1, x2, y2 = text.get_charbox(pos)
                        require(0 <= x1 <= x2 <= w and 0 <= y1 <= y2 <= h, f"{path.name} 第 {n + 1} 页有字符越界")
            finally:
                text.close()
                page.close()
    return sorted(fonts), dimensions


def main() -> None:
    parser = argparse.ArgumentParser(description="核对双引擎、双入口的二页合成 PDF")
    parser.add_argument("runs", type=Path, nargs="+")
    args = parser.parse_args()
    cases: set[tuple[str, str, str]] = set()
    fixtures: dict[str, str] = {}
    previews: dict[tuple[str, str], tuple[str, ...]] = {}
    for root in args.runs:
        report = json.loads((root / "matrix.json").read_text("utf-8"))
        engine = report["engine"]
        require(engine in {"builtin", "word"}, "引擎标识错误")
        for item in report["records"]:
            mode, ext = item["mode"], item["ext"]
            case = (engine, mode, ext)
            require(case not in cases, f"重复记录 {case}")
            require(mode in {"standalone", "workflow"} and ext in EXPECTED and item["ok"], f"导出失败 {case}")
            fixture = fixtures.setdefault(ext, item["inputDigest"])
            require(fixture == item["inputDigest"], f"{ext} 原稿不同")
            folder = root / mode / ext
            paths = list(folder.glob("*.pdf"))
            require(len(paths) == 1, f"{case} 输出文件数错误")
            require(hashlib.sha256(paths[0].read_bytes()).hexdigest() == item["outputDigest"], f"{case} 文档已变更")
            thumbs = tuple(hashlib.sha256((folder / f"{i}.png").read_bytes()).hexdigest() for i in (1, 2))
            require(thumbs == tuple(p["digest"] for p in item["pages"]), f"{case} 缩略图已变更")
            require(thumbs == previews.setdefault((engine, ext), thumbs), f"{case} 两入口输出预览不同")
            fonts, dimensions = inspect_pdf(paths[0], ext)
            print(engine, mode, ext, item["appVersion"], f"{item['elapsedMs']} ms", fonts, dimensions)
            cases.add(case)
    require(len(cases) == 12, f"目前只有 {len(cases)} 项，需要 12 项")
    print("12 份 PDF 共 24 页通过。")


if __name__ == "__main__":
    main()
