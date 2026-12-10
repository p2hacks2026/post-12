"""ANi 音響解析ツールキット（docs/SPEC.md 5 節）。

- ``dsp``       : フロント ⇔ バックエンド共通の特徴量定義（SPEC 3.1）
- ``audio_io``  : WAV の読み書き（モノラル float32）
- ``metadata``  : 録音メタデータ CSV の規約（SPEC 3.4）
- ``recorder``  : マイク録音
- ``plotting``  : 波形・FFT グラフ
- ``cli``       : ``ani-audio`` コマンド
"""

__version__ = "0.1.0"
