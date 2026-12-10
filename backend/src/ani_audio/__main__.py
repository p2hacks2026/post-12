"""``python -m ani_audio`` でも CLI を起動できるようにする。"""

from ani_audio.cli import main

if __name__ == "__main__":
    raise SystemExit(main())
