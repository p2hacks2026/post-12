"""既定の入出力先（SPEC 2 節・3.4 節）。"""

from __future__ import annotations

from pathlib import Path


def backend_root() -> Path:
    """``backend/`` ディレクトリ。

    uv はこのプロジェクトを編集可能インストールするので、通常はソースの位置から求まる。
    求まらない場合（通常インストールなど）はカレントディレクトリを使う。
    """
    candidate = Path(__file__).resolve().parents[2]
    if (candidate / "pyproject.toml").is_file():
        return candidate
    return Path.cwd()


def default_raw_dir() -> Path:
    """生録音と ``metadata.csv`` の保存先（Git 管理外）。"""
    return backend_root() / "recordings" / "raw"


def default_results_dir() -> Path:
    """グラフ・レポートの出力先。"""
    return backend_root() / "results"
