"""用标准库生成可离线打开、可发布到 GitHub Pages 的 HTML 文库。"""

import argparse
import json
import re
import shutil
import uuid
from datetime import datetime, timezone
from html.parser import HTMLParser
from pathlib import Path


ROOT = Path(__file__).resolve().parent


class PageText(HTMLParser):
    def __init__(self):
        super().__init__(convert_charrefs=True)
        self.hidden = []
        self.in_title = False
        self.title = []
        self.text = []

    def handle_starttag(self, tag, attrs):
        if tag == "title":
            self.in_title = True
        if tag in {"head", "script", "style", "template"}:
            self.hidden.append(tag)
        elif not self.hidden:
            self.text.append(" ")

    def handle_endtag(self, tag):
        if tag == "title":
            self.in_title = False
        if tag in self.hidden:
            self.hidden = self.hidden[: self.hidden.index(tag)]
        if not self.hidden:
            self.text.append(" ")

    def handle_data(self, data):
        if self.in_title:
            self.title.append(data)
        if not self.hidden:
            self.text.append(data)


def compact(value):
    return " ".join(value.split())


def decode_html(data):
    if data.startswith((b"\xff\xfe", b"\xfe\xff")):
        return data.decode("utf-16")
    declared = re.search(rb"charset\s*=\s*[\"']?\s*([\w.-]+)", data[:4096], re.I)
    encodings = ["utf-8-sig", "gb18030"]
    if declared:
        encoding = declared[1].decode("ascii")
        if encoding.lower() in {"gb2312", "gbk"}:
            encoding = "gb18030"
        encodings.insert(0, encoding)
    for encoding in encodings:
        try:
            return data.decode(encoding)
        except (UnicodeError, LookupError):
            pass
    raise ValueError("无法识别 HTML 编码，请另存为 UTF-8 后上传。")


def metadata():
    path = ROOT / "metadata.json"
    return json.loads(path.read_text(encoding="utf-8")) if path.exists() else {}


def safe_name(name):
    return re.sub(r'[<>:"/\\|?*\x00-\x1f]', "_", name).strip(" .") or "未分类"


def import_library(source):
    """读取旧版文库副本，保留已有文档 ID、标题、分类及原始字节。"""
    source = source.resolve()
    info = metadata()
    imported = 0
    for folder in sorted(source.iterdir()):
        try:
            uuid.UUID(hex=folder.name)
        except ValueError:
            continue
        if not folder.is_dir():
            continue
        doc = json.loads((folder / "info.json").read_text(encoding="utf-8-sig"))
        category = safe_name(doc["Category"])
        filename = safe_name(doc["FileName"])
        relative = Path(category) / filename
        if (ROOT / "documents" / relative).exists() and info.get(relative.as_posix(), {}).get("id") != doc["Id"]:
            relative = Path(category) / (Path(filename).stem + "-" + doc["Id"][:8] + Path(filename).suffix)
        target = ROOT / "documents" / relative
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(folder / "page.html", target)
        info[relative.as_posix()] = {
            "id": doc["Id"], "title": doc["Title"], "fileName": doc["FileName"],
            "updated": doc["Updated"],
        }
        imported += 1
    (ROOT / "metadata.json").write_text(json.dumps(info, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"已导入 {imported} 份文档，原文库保留在 {source}")


def build(output):
    output = output.resolve()
    documents_root = ROOT / "documents"
    if output == ROOT or output in ROOT.parents or output == documents_root or documents_root in output.parents or output.is_symlink():
        raise ValueError("输出目录不能覆盖项目源码或 documents 目录。")
    # 输出目录只清理上一次构建生成的内容，避免覆盖用户选择的文件夹。
    marker = output / ".html-library-output"
    if output.exists() and any(output.iterdir()) and not marker.is_file():
        raise ValueError(f"输出目录非空且不是文库构建目录：{output}")
    if output.exists():
        shutil.rmtree(output)
    output.mkdir(parents=True)
    marker.touch()
    (output / ".nojekyll").touch()
    files = sorted(p for p in documents_root.rglob("*") if p.suffix.lower() in {".html", ".htm"} and p.is_file())
    overrides = metadata()
    documents = []
    used_ids = set()
    for source in files:
        relative = source.relative_to(documents_root)
        extra = overrides.get(relative.as_posix(), {})
        doc_id = str(uuid.UUID(extra["id"])) if "id" in extra else str(uuid.uuid5(uuid.NAMESPACE_URL, "html-library/" + relative.as_posix()))
        if doc_id in used_ids:
            raise ValueError(f"文档 ID 重复，请检查 metadata.json：{relative}")
        used_ids.add(doc_id)
        data = source.read_bytes()
        text = PageText()
        text.feed(decode_html(data))
        title = extra.get("title") or compact("".join(text.title)) or source.stem
        category = relative.parts[0] if len(relative.parts) > 1 else "未分类"
        target = Path("documents") / (doc_id + source.suffix.lower())
        (output / target).parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(source, output / target)
        documents.append({
            "id": doc_id, "title": title, "fileName": extra.get("fileName", source.name),
            "category": category, "size": len(data), "path": target.as_posix(),
            "updated": extra.get("updated", datetime.fromtimestamp(source.stat().st_mtime, timezone.utc).isoformat()),
            "text": compact("".join(text.text)),
        })
    documents.sort(key=lambda d: d["updated"], reverse=True)
    # JavaScript 数据文件可直接从 file:// 加载，离线阅读无需本地服务器。
    catalog = json.dumps({"documents": documents}, ensure_ascii=False, separators=(",", ":"))
    (output / "catalog.js").write_text("window.LIBRARY_CATALOG=" + catalog + ";\n", encoding="utf-8")
    for path in (ROOT / "web").iterdir():
        if path.is_file():
            shutil.copyfile(path, output / path.name)
    shutil.copyfile(ROOT / "assets" / "logo.png", output / "logo.png")
    shutil.copyfile(ROOT / "assets" / "logo.ico", output / "favicon.ico")
    total = sum(path.stat().st_size for path in output.rglob("*") if path.is_file())
    print(f"已生成 {len(documents)} 份文档，静态站点共 {total:,} 字节。\n打开 {output / 'index.html'} 可离线阅读。")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--import-library", type=Path, help="导入旧版 EXE 的数据目录")
    parser.add_argument("--output", type=Path, default=ROOT / "public")
    args = parser.parse_args()
    if args.import_library:
        import_library(args.import_library)
    build(args.output)
