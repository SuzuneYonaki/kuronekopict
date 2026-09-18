# -*- coding: utf-8 -*-
"""
exporter.py - OBSテキスト出力およびDiscord Webhook連携エクスポーター

[依存ライブラリのインストール]
  pip install requests pillow
"""

import os
import io
import json
import threading
from typing import Optional, Union
from PIL import Image
import requests


class ObsSubtitleExporter:
    """
    OBS標準の「テキスト (GDI+)」ソース向けに、最新の翻訳結果を
    指定テキストファイル (デフォルト: obs_subtitle.txt) へ1行で書き出すクラス。
    Chromiumベースの重いブラウザソースを回避し、配信PCの負荷を最小化します。
    """

    def __init__(self, file_path: str = "obs_subtitle.txt", single_line: bool = True):
        self.file_path = os.path.abspath(file_path)
        self.single_line = single_line
        self._lock = threading.Lock()

        # 出力先ディレクトリが存在しない場合は作成
        os.makedirs(os.path.dirname(self.file_path), exist_ok=True)

    def export(self, text: str) -> bool:
        """
        翻訳文をテキストファイルに書き出します。
        OBS側で読み取りエラーが発生しないよう、アトミックな一時ファイル置換を行います。
        """
        if text is None:
            text = ""

        # 1行書き出し指定の場合、改行を自然な区切り文字に置換
        if self.single_line:
            output_content = " / ".join(line.strip() for line in text.splitlines() if line.strip())
        else:
            output_content = text.strip()

        with self._lock:
            temp_path = f"{self.file_path}.tmp"
            try:
                # OBS (GDI+) で文字化けしないよう UTF-8 (BOM付き または UTF-8) で書き込み
                with open(temp_path, "w", encoding="utf-8-sig") as f:
                    f.write(output_content)
                    f.flush()
                    os.fsync(f.fileno())

                # 原子的置換
                os.replace(temp_path, self.file_path)
                return True
            except Exception as e:
                print(f"[OBS Exporter] ファイル書き出し失敗: {e}")
                if os.path.exists(temp_path):
                    try:
                        os.remove(temp_path)
                    except OSError:
                        pass
                return False


class DiscordWebhookExporter:
    """
    Discord Webhook URLが設定されている場合、キャプチャ画像と
    「原文 / 訳文」のMarkdown整形メッセージを非同期でPOST送信するクラス。
    """

    def __init__(self, webhook_url: Optional[str] = None, username: str = "KuronekoPict OCR"):
        self.webhook_url = webhook_url
        self.username = username

    def send(
        self,
        original_text: str,
        translated_text: str,
        image: Optional[Union[Image.Image, bytes, str]] = None,
        async_post: bool = True,
    ) -> None:
        """
        Discordへテキストと画像を送信します。

        引数:
            original_text: OCR認識された原文
            translated_text: 日本語訳文
            image: PIL Image, 画像バイト列, またはファイルパス
            async_post: Trueの場合、バックグラウンドスレッドで送信しゲーム進行を止めない
        """
        if not self.webhook_url or not self.webhook_url.strip():
            # Webhook URL 未設定時は静かにスキップ
            return

        if async_post:
            thread = threading.Thread(
                target=self._send_payload,
                args=(original_text, translated_text, image),
                daemon=True,
            )
            thread.start()
        else:
            self._send_payload(original_text, translated_text, image)

    def _send_payload(
        self,
        original_text: str,
        translated_text: str,
        image: Optional[Union[Image.Image, bytes, str]],
    ) -> None:
        """実際のHTTP POSTリクエスト処理"""
        try:
            # Markdown 整形メッセージの作成
            content = (
                f"**【翻訳結果】**\n"
                f"> {translated_text}\n\n"
                f"**【原文 (OCR)】**\n"
                f"```text\n{original_text}\n```"
            )

            payload = {
                "username": self.username,
                "content": content,
            }

            # 画像バイナリの準備
            files = {}
            if image is not None:
                img_bytes = self._to_png_bytes(image)
                if img_bytes:
                    files["file"] = ("capture.png", img_bytes, "image/png")

            # 送信
            if files:
                response = requests.post(
                    self.webhook_url,
                    data={"payload_json": json.dumps(payload)},
                    files=files,
                    timeout=10,
                )
            else:
                response = requests.post(
                    self.webhook_url,
                    json=payload,
                    timeout=10,
                )

            if response.status_code not in (200, 204):
                print(f"[Discord Webhook] 送信エラー HTTP {response.status_code}: {response.text}")

        except Exception as e:
            print(f"[Discord Webhook] 送信例外: {e}")

    @staticmethod
    def _to_png_bytes(image: Union[Image.Image, bytes, str]) -> Optional[bytes]:
        """各種画像表現を PNG バイト列へ変換"""
        if isinstance(image, bytes):
            return image
        elif isinstance(image, str) and os.path.exists(image):
            with open(image, "rb") as f:
                return f.read()
        elif isinstance(image, Image.Image):
            buf = io.BytesIO()
            image.save(buf, format="PNG")
            return buf.getvalue()
        return None
