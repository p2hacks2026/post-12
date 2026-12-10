#!/usr/bin/env python3
"""Lightweight guardrail checks for the ANi repository.

Checks:
1. Secret / API key leaks (including non-empty `apiKey:` in Unity scenes).
2. Unity `.meta` file pairing under `frontend/Assets/` (missing or orphaned `.meta`).
3. Oversized files (> 50 MB) and forbidden tracked paths (`Library/`, `raw/`, etc.).
"""

from __future__ import annotations

import os
import re
import subprocess
import sys
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
MAX_FILE_SIZE_BYTES = 50 * 1024 * 1024  # 50 MB

SECRET_PATTERNS: list[tuple[str, re.Pattern[str]]] = [
    ("Google API key (AIza...)", re.compile(r"AIza[0-9A-Za-z_-]{35}")),
    ("OpenAI-style key (sk-...)", re.compile(r"\bsk-[A-Za-z0-9_-]{20,}\b")),
    ("GitHub PAT (ghp_/gho_...)", re.compile(r"\bgh[po]_[A-Za-z0-9]{30,}\b")),
    ("Gemini/OAuth-style key (AQ....)", re.compile(r"\bAQ\.[A-Za-z0-9_-]{20,}\b")),
]

UNITY_API_KEY_PATTERN = re.compile(r"^[ \t]*apiKey:[ \t]*(\S+)", re.MULTILINE)

FORBIDDEN_PATH_PREFIXES = (
    "frontend/Library/",
    "frontend/Logs/",
    "frontend/Temp/",
    "frontend/Obj/",
    "frontend/Build_Unity/",
    "frontend/UserSettings/",
    "backend/recordings/raw/",
)

SECRET_SCAN_EXCLUDE = {
    ".github/scripts/check_repo.py",
}

TEXT_EXTENSIONS = {
    ".cs",
    ".py",
    ".json",
    ".yml",
    ".yaml",
    ".md",
    ".txt",
    ".unity",
    ".prefab",
    ".asset",
    ".env",
    ".toml",
    ".cfg",
    ".ini",
    ".xml",
    ".csv",
}


def get_candidate_files() -> list[str]:
    """Return tracked + untracked-non-ignored files so local pre-commit checks work too."""
    cmd = ["git", "-C", str(REPO_ROOT), "ls-files", "--cached", "--others", "--exclude-standard"]
    result = subprocess.run(cmd, capture_output=True, text=True, check=True)
    return [line for line in result.stdout.splitlines() if line]


def check_forbidden_and_size(files: list[str]) -> list[str]:
    errors: list[str] = []
    for rel in files:
        for prefix in FORBIDDEN_PATH_PREFIXES:
            if rel.startswith(prefix):
                errors.append(f"[FORBIDDEN PATH] {rel} (matches {prefix})")
                break

        full = REPO_ROOT / rel
        if full.is_file():
            size = full.stat().st_size
            if size > MAX_FILE_SIZE_BYTES:
                mb = size / (1024 * 1024)
                errors.append(f"[FILE TOO LARGE] {rel} ({mb:.1f} MB > 50 MB)")
    return errors


def check_secrets(files: list[str]) -> list[str]:
    errors: list[str] = []
    for rel in files:
        if rel in SECRET_SCAN_EXCLUDE:
            continue
        full = REPO_ROOT / rel
        if not full.is_file():
            continue
        if full.suffix.lower() not in TEXT_EXTENSIONS:
            continue
        if full.stat().st_size > 15 * 1024 * 1024:
            continue

        try:
            text = full.read_text(encoding="utf-8", errors="ignore")
        except OSError:
            continue

        for label, pattern in SECRET_PATTERNS:
            if pattern.search(text):
                errors.append(f"[SECRET DETECTED] {rel}: matched {label}")

        if rel.endswith(".unity"):
            if UNITY_API_KEY_PATTERN.search(text):
                errors.append(f"[UNITY API KEY] {rel}: non-empty `apiKey:` field found")

    return errors


def is_hidden_or_ignored_unity_entry(parts: tuple[str, ...]) -> bool:
    for part in parts:
        if part.startswith(".") or part.endswith("~"):
            return True
    return False


def check_unity_meta(files: list[str]) -> list[str]:
    errors: list[str] = []
    assets_prefix = "frontend/Assets/"
    file_set = set(files)

    # Collect all non-meta directories that contain tracked/candidate files under frontend/Assets/
    asset_dirs: set[str] = set()
    asset_files: set[str] = set()
    meta_files: set[str] = set()

    for rel in files:
        if not rel.startswith(assets_prefix):
            continue
        sub = rel[len(assets_prefix) :]
        parts = Path(sub).parts
        if is_hidden_or_ignored_unity_entry(parts):
            continue

        if rel.endswith(".meta"):
            meta_files.add(rel)
        else:
            asset_files.add(rel)

        # Register parent directories inside frontend/Assets/
        cur = Path(rel).parent
        while cur.as_posix().startswith("frontend/Assets/"):
            d_rel = cur.as_posix()
            if not is_hidden_or_ignored_unity_entry(Path(d_rel[len(assets_prefix) :]).parts):
                asset_dirs.add(d_rel)
            cur = cur.parent

    # Every asset file and directory must have a paired .meta
    for target in sorted(asset_files | asset_dirs):
        expected_meta = f"{target}.meta"
        if expected_meta not in meta_files:
            errors.append(f"[MISSING .META] {expected_meta} (for {target})")

    # Every .meta must have a matching asset file or directory
    for meta in sorted(meta_files):
        target = meta[: -len(".meta")]
        target_path = REPO_ROOT / target
        if target not in asset_files and target not in asset_dirs and not target_path.exists():
            errors.append(f"[ORPHAN .META] {meta} (target missing: {target})")

    return errors


def main() -> int:
    files = get_candidate_files()
    errors: list[str] = []
    errors.extend(check_forbidden_and_size(files))
    errors.extend(check_secrets(files))
    errors.extend(check_unity_meta(files))

    if errors:
        print("Guardrail check FAILED:")
        for err in errors:
            print(f"  - {err}")
        return 1

    print(f"Guardrail check PASSED ({len(files)} files checked).")
    return 0


if __name__ == "__main__":
    sys.exit(main())
