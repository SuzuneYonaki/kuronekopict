# -*- coding: utf-8 -*-
"""
main.py - OCR・翻訳・OBS字幕・Discord連携 統合軽量パイプライン

[依存ライブラリのインストール]
GPU環境 (RTX 2080 Super / CUDA対応推奨):
  pip install paddlepaddle-gpu paddleocr deep-translator requests pillow numpy
CPU環境:
  pip install paddlepaddle paddleocr deep-translator requests pillow numpy

[使用方法]
1. Python スクリプトからの呼び出し:
   from main import PipelineCoordinator
   coordinator = PipelineCoordinator(discord_webhook_url="https://...")
   coordinator.process_async(captured_image)

2. コマンドラインからのテスト実行:
   python main.py path/to/sample.png
"""

import os
import sys
import time
import argparse
import threading
from typing import Any, Optional, Dict
from PIL import Image

from ocr_engine import PaddleOcrEngine
from translator import TextTranslator
from exporter import ObsSubtitleExporter, DiscordWebhookExporter


class PipelineCoordinator:
    """
    OCR -> 翻訳 -> OBSテキスト書き出し -> Discord送信 を一貫して統合制御するクラス。
    ゲームやOBS配信のフレームレート低下（プチフリ）を回避するため、
    推論およびネットワークI/Oを含むパイプライン処理はバックグラウンドスレッドで非同期実行します。
    """

    def __init__(
        self,
        obs_file_path: str = "obs_subtitle.txt",
        discord_webhook_url: Optional[str] = None,
        source_lang: str = "en",
        target_lang: str = "ja",
        max_chars: Optional[int] = 120,
        use_gpu: bool = True,
        gpu_mem: int = 500,
    ):
        # 1. 各モジュールの初期化
        print("[Pipeline] OCRエンジン (PaddleOCR PP-OCRv4) を初期化中...")
        self.ocr_engine = PaddleOcrEngine(
            lang=source_lang,
            use_gpu=use_gpu,
            gpu_mem=gpu_mem,
            use_angle_cls=True,
        )

        print("[Pipeline] 翻訳エンジン (API経由 / 軽量フォールバック付) を初期化中...")
        self.translator = TextTranslator(
            source_lang=source_lang,
            target_lang=target_lang,
            max_chars=max_chars,
        )

        print(f"[Pipeline] OBS字幕出力先: {os.path.abspath(obs_file_path)}")
        self.obs_exporter = ObsSubtitleExporter(
            file_path=obs_file_path,
            single_line=True,
        )

        webhook = discord_webhook_url or os.getenv("DISCORD_WEBHOOK_URL")
        self.discord_exporter = DiscordWebhookExporter(webhook_url=webhook)
        if webhook:
            print("[Pipeline] Discord Webhook連携: 有効")
        else:
            print("[Pipeline] Discord Webhook連携: 無効 (未設定)")

        self._lock = threading.Lock()

    def process_sync(self, image: Any) -> Dict[str, Any]:
        """
        同期パイプライン処理:
        画像入力 -> OCR抽出 -> 翻訳 -> OBSテキスト書き出し -> Discord送信
        """
        start_time = time.time()

        # 1. OCRテキスト認識
        ocr_text, line_items = self.ocr_engine.recognize(image)
        if not ocr_text or not ocr_text.strip():
            print("[Pipeline] 有効なテキストが検出されませんでした。")
            return {
                "original_text": "",
                "translated_text": "",
                "lines": [],
                "elapsed_sec": time.time() - start_time,
            }

        print(f"[Pipeline] OCR認識テキスト:\n---\n{ocr_text}\n---")

        # 2. 翻訳 (API経由)
        translated_text = self.translator.translate(ocr_text)
        print(f"[Pipeline] 翻訳結果:\n---\n{translated_text}\n---")

        # 3. OBS字幕ファイルへ書き出し
        self.obs_exporter.export(translated_text)

        # 4. Discord Webhookへ送信 (非同期POST)
        self.discord_exporter.send(
            original_text=ocr_text,
            translated_text=translated_text,
            image=image,
            async_post=True,
        )

        elapsed = time.time() - start_time
        print(f"[Pipeline] 完了 (所要時間: {elapsed:.2f}秒)")

        return {
            "original_text": ocr_text,
            "translated_text": translated_text,
            "lines": line_items,
            "elapsed_sec": elapsed,
        }

    def process_async(self, image: Any) -> threading.Thread:
        """
        非同期パイプライン処理:
        別スレッドを生成して実行することで、ゲームやUIのメインスレッドをブロックしません。
        """
        thread = threading.Thread(
            target=self.process_sync,
            args=(image,),
            daemon=True,
        )
        thread.start()
        return thread


def create_dummy_test_image() -> Image.Image:
    """テスト用のダミー画像を生成（PIL Drawを使用）"""
    from PIL import ImageDraw
    img = Image.new("RGB", (640, 160), color=(25, 28, 36))
    draw = ImageDraw.Draw(img)
    draw.text((30, 40), "Warning: System temperature is rising rapidly.", fill=(255, 255, 255))
    draw.text((30, 85), "Please reduce engine output to avoid critical failure.", fill=(200, 220, 255))
    return img


def main():
    parser = argparse.ArgumentParser(
        description="KuronekoPict Lightweight OCR & Translation Pipeline (PaddleOCR + API Translation)"
    )
    parser.add_argument("image_path", nargs="?", default=None, help="解析対象の画像ファイルパス (省略時はテスト画像を生成)")
    parser.add_argument("--obs-file", default="obs_subtitle.txt", help="OBS字幕出力ファイルパス (デフォルト: obs_subtitle.txt)")
    parser.add_argument("--webhook", default=None, help="Discord Webhook URL (環境変数 DISCORD_WEBHOOK_URL も利用可)")
    parser.add_argument("--cpu", action="store_true", help="強制的にCPU推論を使用する")
    parser.add_argument("--max-chars", type=int, default=120, help="翻訳文の最大文字数 (デフォルト: 120)")

    args = parser.parse_args()

    # コーディネーターの構築
    coordinator = PipelineCoordinator(
        obs_file_path=args.obs_file,
        discord_webhook_url=args.webhook,
        max_chars=args.max_chars,
        use_gpu=not args.cpu,
    )

    # 入力画像の読み込みまたは生成
    if args.image_path:
        if not os.path.exists(args.image_path):
            print(f"[Error] 指定された画像ファイルが存在しません: {args.image_path}")
            sys.exit(1)
        print(f"[Main] 画像ファイルを読み込み中: {args.image_path}")
        target_img = Image.open(args.image_path)
    else:
        print("[Main] 画像パスが指定されていないため、テスト用合成画像を生成して実行します。")
        target_img = create_dummy_test_image()

    # 非同期実行のテスト
    print("[Main] パイプラインを非同期スレッドで起動します...")
    thread = coordinator.process_async(target_img)
    thread.join()
    print("[Main] 全処理が正常に終了しました。")


if __name__ == "__main__":
    main()
