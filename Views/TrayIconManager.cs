using System;
using System.Drawing;
using System.Windows.Forms;
using KuronekoPict.Services;

namespace KuronekoPict.Views
{
    public class TrayIconManager : IDisposable
    {
        private NotifyIcon? _notifyIcon;
        private readonly Action _openSettingsAction;
        private readonly Action _triggerModeAAction;
        private readonly Action _triggerModeBAction;
        private readonly Action _triggerModeCAction;
        private readonly Action _toggleFrameAction;
        private readonly Action _toggleOverlayAction;
        private readonly Action _toggleClickThroughAction;
        private readonly Action _toggleLensAction;
        private readonly Action _resetPositionsAction;
        private readonly Action _exitAction;

        public TrayIconManager(
            Action openSettings,
            Action triggerModeA,
            Action triggerModeB,
            Action triggerModeC,
            Action toggleFrame,
            Action toggleOverlay,
            Action toggleClickThrough,
            Action toggleLens,
            Action resetPositions,
            Action exit)
        {
            _openSettingsAction = openSettings;
            _triggerModeAAction = triggerModeA;
            _triggerModeBAction = triggerModeB;
            _triggerModeCAction = triggerModeC;
            _toggleFrameAction = toggleFrame;
            _toggleOverlayAction = toggleOverlay;
            _toggleClickThroughAction = toggleClickThrough;
            _toggleLensAction = toggleLens;
            _resetPositionsAction = resetPositions;
            _exitAction = exit;

            InitializeTray();
        }

        public void InitializeTray()
        {
            var config = AppStateManager.Instance.Config;
            var contextMenu = new ContextMenuStrip();

            var itemTitle = new ToolStripMenuItem("KuronekoPict (画面OCR翻訳)") { Enabled = false };
            contextMenu.Items.Add(itemTitle);
            contextMenu.Items.Add(new ToolStripSeparator());

            // 1. 全画面キャプチャ (主力・最上位)
            var itemFullscreen = new ToolStripMenuItem($"🖥 全画面キャプチャ / クリア ({config.HotkeyModeB})", null, (s, e) => _triggerModeBAction())
            {
                Enabled = config.EnableModeB
            };
            contextMenu.Items.Add(itemFullscreen);

            // 2. 任意矩形キャプチャ
            var itemSelection = new ToolStripMenuItem(config.EnableModeA ? $"🎯 任意矩形キャプチャ ({config.HotkeyModeA})" : "🎯 任意矩形キャプチャ (無効)", null, (s, e) => _triggerModeAAction())
            {
                Enabled = config.EnableModeA
            };
            contextMenu.Items.Add(itemSelection);

            // 3. 固定枠キャプチャ
            var itemFixedFrame = new ToolStripMenuItem(config.EnableModeC ? $"🔲 固定枠キャプチャ ({config.HotkeyModeC})" : "🔲 固定枠キャプチャ (無効)", null, (s, e) => _triggerModeCAction())
            {
                Enabled = config.EnableModeC
            };
            contextMenu.Items.Add(itemFixedFrame);
            contextMenu.Items.Add(new ToolStripSeparator());

            contextMenu.Items.Add(new ToolStripMenuItem($"✨ Google Lens風インプレース上書き [標準: ON] ({config.HotkeyToggleLens})", null, (s, e) => _toggleLensAction()));
            if (config.EnableModeC)
            {
                contextMenu.Items.Add(new ToolStripMenuItem($"🪟 固定枠ガイド 表示/非表示 ({config.HotkeyToggleFrame})", null, (s, e) => _toggleFrameAction()));
            }
            contextMenu.Items.Add(new ToolStripMenuItem($"💬 カード型 翻訳オーバーレイ 表示/非表示 ({config.HotkeyToggleOverlay})", null, (s, e) => _toggleOverlayAction()));
            contextMenu.Items.Add(new ToolStripMenuItem($"🔒 クリックスルー ON / OFF ({config.HotkeyToggleClickThrough})", null, (s, e) => _toggleClickThroughAction()));
            contextMenu.Items.Add(new ToolStripMenuItem("🔄 画面外座標リセット", null, (s, e) => _resetPositionsAction()));
            contextMenu.Items.Add(new ToolStripSeparator());

            contextMenu.Items.Add(new ToolStripMenuItem("⚙ 設定...", null, (s, e) => _openSettingsAction()));
            contextMenu.Items.Add(new ToolStripSeparator());
            contextMenu.Items.Add(new ToolStripMenuItem("❌ 終了", null, (s, e) => _exitAction()));

            if (_notifyIcon == null)
            {
                _notifyIcon = new NotifyIcon
                {
                    Icon = SystemIcons.Application,
                    Text = "KuronekoPict - 画面OCR翻訳",
                    ContextMenuStrip = contextMenu,
                    Visible = true
                };
                _notifyIcon.DoubleClick += (s, e) => _openSettingsAction();
            }
            else
            {
                _notifyIcon.ContextMenuStrip = contextMenu;
            }
        }

        public void ShowNotification(string title, string text, ToolTipIcon icon = ToolTipIcon.Info)
        {
            _notifyIcon?.ShowBalloonTip(3000, title, text, icon);
        }

        public void Dispose()
        {
            if (_notifyIcon != null)
            {
                _notifyIcon.Visible = false;
                _notifyIcon.Dispose();
                _notifyIcon = null;
            }
        }
    }
}
