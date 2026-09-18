# -*- coding: utf-8 -*-
"""
ocr_engine.py - PaddleOCR (PP-OCRv4) を用いた超軽量・高精度OCRエンジンラッパー

[依存ライブラリのインストール]
GPU版 (CUDA 11.8 / 12.x に対応した paddlepaddle-gpu を推奨):
  pip install paddlepaddle-gpu paddleocr numpy pillow
CPUフォールバック環境:
  pip install paddlepaddle paddleocr numpy pillow
"""

import os
import gc
from typing import List, Dict, Any, Tuple, Optional
import numpy as np
from PIL import Image

try:
    from paddleocr import PaddleOCR
except ImportError:
    PaddleOCR = None


class PaddleOcrEngine:
    """
    PaddleOCR (PP-OCRv4) を使用したシングルトン構成の軽量OCRラッパー。
    RTX 2080 Super (VRAM 8GB) などの環境で、OBSやゲームと共存できるよう
    VRAM消費を最小限 (約300MB〜500MB以内) に抑えつつ、
    テキスト方向分類器 (use_angle_cls=True) により斜め・傾き文字を高精度に検出します。
    """

    _instance: Optional["PaddleOcrEngine"] = None

    def __new__(cls, *args, **kwargs):
        if cls._instance is None:
            cls._instance = super(PaddleOcrEngine, cls).__new__(cls)
            cls._instance._initialized = False
        return cls._instance

    def __init__(
        self,
        lang: str = "en",
        use_gpu: bool = True,
        gpu_mem: int = 500,
        use_angle_cls: bool = True,
    ):
        if self._initialized:
            return

        if PaddleOCR is None:
            raise ImportError(
                "PaddleOCR がインストールされていません。\n"
                "'pip install paddleocr paddlepaddle-gpu' を実行してください。"
            )

        self.lang = lang
        self.use_gpu = use_gpu
        self.gpu_mem = gpu_mem
        self.use_angle_cls = use_angle_cls

        # PaddleOCR の初期化パラメータ設定
        # - use_angle_cls=True: 斜め・回転文字の判定 (テキスト方向分類器を適用)
        # - gpu_mem: 割り当てVRAM上限 (MB) を設定し、他アプリ (ゲーム/OBS/Live2D) との共存を保証
        # - show_log=False: ログ出力を抑制して処理を軽量化
        try:
            self.ocr = PaddleOCR(
                use_angle_cls=self.use_angle_cls,
                lang=self.lang,
                use_gpu=self.use_gpu,
                gpu_mem=self.gpu_mem,
                show_log=False,
                enable_mkldnn=True if not self.use_gpu else False,
            )
        except Exception as e:
            # GPU初期化失敗時のCPU自動フォールバック
            print(f"[OCR] GPUでの初期化に失敗しました。CPUへフォールバックします: {e}")
            self.ocr = PaddleOCR(
                use_angle_cls=self.use_angle_cls,
                lang=self.lang,
                use_gpu=False,
                show_log=False,
                enable_mkldnn=True,
            )

        self._initialized = True

    def recognize(
        self, image: Any
    ) -> Tuple[str, List[Dict[str, Any]]]:
        """
        画像を受け取り、テキスト認識とソート・行結合を実行します。

        引数:
            image: PIL.Image.Image, np.ndarray, または画像ファイルパス(str)

        戻り値:
            (全文テキスト(str), 検出行情報のリスト[dict])
            行情報: {
                "text": 認識テキスト,
                "confidence": 確信度(0.0-1.0),
                "box": 4頂点座標 [[x1,y1],[x2,y2],[x3,y3],[x4,y4]],
                "center_x": 中心X座標,
                "center_y": 中心Y座標,
                "height": 行の高さ
            }
        """
        # 入力画像の numpy.ndarray 形式への正規化
        img_arr = self._normalize_image(image)
        if img_arr is None or img_arr.size == 0:
            return "", []

        # PaddleOCR による推論
        # 戻り値形式: [ [ [ [x1,y1],[x2,y2],[x3,y3],[x4,y4] ], (text, confidence) ], ... ]
        raw_results = self.ocr.ocr(img_arr, cls=self.use_angle_cls)

        # メモリリーク防止のため推論後に明示的なガベージコレクション
        gc.collect()

        if not raw_results or raw_results[0] is None:
            return "", []

        # パースと行アイテムの抽出
        items: List[Dict[str, Any]] = []
        for line in raw_results[0]:
            box = line[0]  # 4頂点座標
            text_conf = line[1]
            text = text_conf[0].strip()
            conf = float(text_conf[1])

            if not text:
                continue

            xs = [pt[0] for pt in box]
            ys = [pt[1] for pt in box]
            min_x, max_x = min(xs), max(xs)
            min_y, max_y = min(ys), max(ys)
            center_x = (min_x + max_x) / 2.0
            center_y = (min_y + max_y) / 2.0
            height = max_y - min_y

            items.append({
                "text": text,
                "confidence": conf,
                "box": box,
                "min_x": min_x,
                "max_x": max_x,
                "min_y": min_y,
                "max_y": max_y,
                "center_x": center_x,
                "center_y": center_y,
                "height": height,
            })

        if not items:
            return "", []

        # 階段状・斜め文字配置を考慮した座標ソートおよび行結合
        sorted_lines, full_text = self._sort_and_group_lines(items)
        return full_text, sorted_lines

    def _sort_and_group_lines(
        self, items: List[Dict[str, Any]]
    ) -> Tuple[List[Dict[str, Any]], str]:
        """
        検出されたバウンディングボックスを自然な読み順（上から下、左から右）
        および階段状・斜めの行配置を考慮してグループ化・ソートします。
        """
        # 平均行高さを算出
        avg_height = sum(item["height"] for item in items) / len(items)
        # 行判定の垂直許容閾値 (平均高さの60%)
        y_threshold = max(8.0, avg_height * 0.6)

        # まずY座標の中心点で大まかにソート
        items_sorted_y = sorted(items, key=lambda it: it["center_y"])

        lines: List[List[Dict[str, Any]]] = []
        for item in items_sorted_y:
            placed = False
            # 既存の行グループの垂直範囲と重なるか照合
            for group in lines:
                group_avg_y = sum(el["center_y"] for el in group) / len(group)
                if abs(item["center_y"] - group_avg_y) <= y_threshold:
                    group.append(item)
                    placed = True
                    break
            if not placed:
                lines.append([item])

        # 各行グループ内を水平方向（左から右）にソート
        ordered_items: List[Dict[str, Any]] = []
        line_texts: List[str] = []

        # 各行グループを行全体のY位置でソート
        lines.sort(key=lambda grp: sum(it["center_y"] for it in grp) / len(grp))

        for grp in lines:
            grp.sort(key=lambda it: it["min_x"])
            line_str = " ".join(it["text"] for it in grp)
            line_texts.append(line_str)
            ordered_items.extend(grp)

        full_text = "\n".join(line_texts)
        return ordered_items, full_text

    @staticmethod
    def _normalize_image(image: Any) -> Optional[np.ndarray]:
        """各種画像入力形式を RGB numpy.ndarray に変換"""
        if isinstance(image, str):
            if not os.path.exists(image):
                return None
            pil_img = Image.open(image).convert("RGB")
            return np.array(pil_img)
        elif isinstance(image, Image.Image):
            return np.array(image.convert("RGB"))
        elif isinstance(image, np.ndarray):
            if image.ndim == 2:  # グレースケール
                return np.stack([image] * 3, axis=-1)
            elif image.ndim == 3:
                if image.shape[2] == 4:  # RGBA -> RGB
                    return image[:, :, :3]
                return image
            return image
        return None
