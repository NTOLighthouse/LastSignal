#!/usr/bin/env python3
"""
Сборщик PDF-презентаций для проекта «Последняя линия» (НТО 2026/2027).
Впишите свои ссылки в GITHUB_URL и VIDEO_URL ниже и запустите:
    python Presentations/build_pdfs.py
"""

from pathlib import Path
import re
import shutil
import subprocess
import sys

# ==============================================================================
# ВПИШИТЕ СВОИ ССЫЛКИ ЗДЕСЬ И ПЕРЕЗАПУСТИТЕ СКРИПТ (5 секунд)
# ==============================================================================
GITHUB_URL = "https://github.com/YOUR_USERNAME/LastSignal"
VIDEO_URL = "https://youtu.be/YOUR_VIDEO_ID"
# ==============================================================================

BASE_DIR = Path(__file__).resolve().parent

TARGETS = [
    ("prog.html", "LastLine_Programming.pdf"),
    ("art.html", "LastLine_Art.pdf"),
]

BROWSER_CANDIDATES = [
    r"C:\Program Files\Google\Chrome\Application\chrome.exe",
    r"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
    r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
    r"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
]


def find_browser() -> str:
    for path in BROWSER_CANDIDATES:
        if Path(path).is_file():
            return path
    for cmd in ("chrome", "msedge", "google-chrome", "chromium"):
        found = shutil.which(cmd)
        if found:
            return found
    raise FileNotFoundError(
        "Не найден Chrome или Microsoft Edge для headless-экспорта в PDF."
    )


def count_pdf_pages(pdf_path: Path) -> int:
    data = pdf_path.read_bytes()
    # Надёжный подсчёт объектов /Type /Page (исключая /Pages)
    matches = re.findall(rb"/Type\s*/Page\b", data)
    return len(matches)


def build_one(browser: str, html_name: str, pdf_name: str) -> None:
    src_html = BASE_DIR / html_name
    if not src_html.is_file():
        print(f"[SKIP] {html_name} не найден — пропускаю.")
        return

    out_pdf = BASE_DIR / pdf_name
    tmp_html = BASE_DIR / f"_build_{html_name}"

    content = src_html.read_text(encoding="utf-8")
    content = content.replace("{{GITHUB_URL}}", GITHUB_URL)
    content = content.replace("{{VIDEO_URL}}", VIDEO_URL)
    tmp_html.write_text(content, encoding="utf-8")

    try:
        file_url = tmp_html.as_uri()
        cmd = [
            browser,
            "--headless=new",
            "--disable-gpu",
            "--no-sandbox",
            "--allow-file-access-from-files",
            "--no-pdf-header-footer",
            "--print-to-pdf-no-header",
            f"--print-to-pdf={out_pdf}",
            file_url,
        ]
        res = subprocess.run(cmd, capture_output=True, text=True, timeout=60)
        if res.returncode != 0 or not out_pdf.is_file():
            print(f"[ERROR] Сбой сборки {pdf_name}: {res.stderr.strip()}")
            sys.exit(1)

        pages = count_pdf_pages(out_pdf)
        size_kb = out_pdf.stat().st_size / 1024.0
        print(f"[OK] {out_pdf.name}: {pages} стр. ({size_kb:.1f} КБ) -> {out_pdf}")
    finally:
        if tmp_html.exists():
            tmp_html.unlink()


def main() -> None:
    browser = find_browser()
    print(f"Используется браузер: {browser}")
    print(f"GITHUB_URL = {GITHUB_URL}")
    print(f"VIDEO_URL  = {VIDEO_URL}")
    print("-" * 60)

    built_any = False
    for html_name, pdf_name in TARGETS:
        if (BASE_DIR / html_name).is_file():
            build_one(browser, html_name, pdf_name)
            built_any = True
        else:
            print(f"[SKIP] {html_name} отсутствует.")

    if not built_any:
        print("Не найдено ни одного исходного HTML-файла.")
        sys.exit(1)


if __name__ == "__main__":
    main()
