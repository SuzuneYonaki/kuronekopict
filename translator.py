# -*- coding: utf-8 -*-
"""
translator.py - API経由による超軽量・低負荷翻訳モジュール

[依存ライブラリのインストール]
  pip install deep-translator requests
"""

import re
import time
from typing import Optional

try:
    from deep_translator import GoogleTranslator
except ImportError:
    GoogleTranslator = None


class TextTranslator:
    """
    ローカルGPU/CPUを消費せず、ネットワーク経由で翻訳を実行するクラス。
    OBS配信やゲーム実行時のフレームレート維持を目的とし、
    deep-translator (GoogleTranslator) をデフォルトとしつつ、
    将来的なインペイント表示に対応する最大文字数トリミング機能を備えます。
    """

    def __init__(
        self,
        source_lang: str = "auto",
        target_lang: str = "ja",
        max_chars: Optional[int] = None,
        timeout: int = 8,
    ):
        self.source_lang = source_lang
        self.target_lang = target_lang
        self.max_chars = max_chars
        self.timeout = timeout

        if GoogleTranslator is not None:
            self._translator = GoogleTranslator(
                source=self.source_lang,
                target=self.target_lang
            )
        else:
            self._translator = None

    def translate(
        self,
        text: str,
        custom_max_chars: Optional[int] = None,
    ) -> str:
        """
        英語などの原文テキストを受け取り、自然な日本語に翻訳します。

        引数:
            text: 翻訳対象のテキスト
            custom_max_chars: 今回の呼び出し専用の最大文字数制限 (Noneの場合はインスタンス設定値)

        戻り値:
            翻訳された日本語テキスト
        """
        cleaned_text = self._sanitize_input(text)
        if not cleaned_text:
            return ""

        # 翻訳実行 (フォールバック・リトライ付き)
        translated = self._execute_translation_with_retry(cleaned_text)

        # 改行・余分なスペースの正規化
        translated = self._normalize_output(translated)

        # インペイント表示時の文字あふれ防止トリミング
        limit = custom_max_chars if custom_max_chars is not None else self.max_chars
        if limit and limit > 0:
            translated = self._truncate_text(translated, limit)

        return translated

    def _execute_translation_with_retry(self, text: str, max_retries: int = 2) -> str:
        """リトライ機構付きの翻訳実行"""
        if self._translator is None:
            # deep-translator が未インストールの場合は簡易フォールバック
            return f"[翻訳ライブラリ未導入]: {text}"

        for attempt in range(max_retries + 1):
            try:
                result = self._translator.translate(text)
                if result:
                    return result
            except Exception as e:
                if attempt < max_retries:
                    time.sleep(0.5 * (attempt + 1))
                    continue
                print(f"[Translator] 翻訳リクエスト失敗 (試行 {attempt + 1}): {e}")
                # 最終失敗時は原文を返却して進行を妨げない
                return text
        return text

    @staticmethod
    def _sanitize_input(text: str) -> str:
        """OCR由来のノイズ記号や過剰な空白をクレンジング"""
        if not text:
            return ""

        # 特殊記号や装飾バーの除去
        text = re.sub(r"[◆▶►■▲▼●★☆※]+", " ", text)
        text = re.sub(r"[-_=~]{3,}", " ", text)
        text = re.sub(r"[|¦丨]{2,}", " ", text)

        # 連続空白の正規化
        text = re.sub(r"[ \t\u3000\u00A0]+", " ", text)

        # 前後の空白除去
        return text.strip()

    @staticmethod
    def _normalize_output(text: str) -> str:
        """翻訳結果の整形（末尾空白の徹底抑止など）"""
        if not text:
            return ""
        lines = [line.strip() for line in text.splitlines() if line.strip()]
        return "\n".join(lines)

    @staticmethod
    def _truncate_text(text: str, max_chars: int) -> str:
        """
        文字数上限を超える場合、句読点（。、！など）を考慮して
        自然な位置でトリミングし、末尾に「...」を付与します。
        """
        if len(text) <= max_chars:
            return text

        target_len = max(1, max_chars - 3)
        candidate = text[:target_len]

        # 可能な限り句読点・読点で区切る
        last_punct = -1
        for punct in ["。", "！", "？", "!", "?", "、", ", ", " "]:
            pos = candidate.rfind(punct)
            if pos > target_len * 0.5:
                last_punct = max(last_punct, pos + len(punct))

        if last_punct > 0:
            return text[:last_punct].rstrip() + "..."
        return candidate.rstrip() + "..."
