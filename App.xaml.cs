using System;
using System.Threading;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Interop;
using KuronekoPict.Native;
using KuronekoPict.Services;
using KuronekoPict.Views;
using MessageBox = System.Windows.MessageBox;

namespace KuronekoPict
{
    public partial class App : System.Windows.Application
    {
        private static Mutex? _mutex;
        private const string MutexName = "KuronekoPict_SingleInstance_Mutex";

        private HwndSource? _messageHwndSource;
        private TrayIconManager? _trayManager;
        private FixedFrameGuideWindow? _fixedFrameGuide;
        private ResultDisplayOverlay? _resultOverlay;
        private InPlaceLensOverlayWindow? _lensOverlay;
        private SettingsWindow? _settingsWindow;
        private GlobalMouseHookService? _mouseHookService;
        private bool _isModeBActive = false;

        private void Application_Startup(object sender, StartupEventArgs e)
        {
            _mutex = new Mutex(true, MutexName, out bool isNewInstance);
            if (!isNewInstance)
            {
                MessageBox.Show("KuronekoPict は既に起動しています。タスクトレイをご確認ください。", "KuronekoPict", MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown();
                return;
            }

            ShutdownMode = ShutdownMode.OnExplicitShutdown;

            // 各UIウィンドウの生成
            _resultOverlay = new ResultDisplayOverlay();
            if (AppStateManager.Instance.Config.EnableOverlay)
            {
                _resultOverlay.Show();
            }

            _fixedFrameGuide = new FixedFrameGuideWindow();
            if (AppStateManager.Instance.Config.EnableModeC && AppStateManager.Instance.Config.IsFixedFrameVisible)
            {
                _fixedFrameGuide.Show();
            }

            // インプレース上書きオーバーレイ
            _lensOverlay = new InPlaceLensOverlayWindow();
            AppStateManager.Instance.CurrentResultChanged += (s, item) =>
            {
                if (item != null && AppStateManager.Instance.Config.EnableInPlaceLens)
                {
                    _lensOverlay?.RenderLensBlocks(item);
                }
            };

            // Ctrl + Shift + マウスホイールでのリアルタイム拡大縮小フック
            _mouseHookService = new GlobalMouseHookService();
            _mouseHookService.CtrlMouseWheelScrolled += (direction) =>
            {
                if (_lensOverlay != null && _lensOverlay.IsVisible)
                {
                    _lensOverlay.ChangeScale(direction * 0.1);
                }
            };
            _mouseHookService.Start();

            // メッセージ受信用の不可視HwndSource作成
            CreateMessageWindow();

            // ホットキー登録
            RegisterHotkeys();

            // タスクトレイ初期化
            _trayManager = new TrayIconManager(
                openSettings: OpenSettings,
                triggerModeA: TriggerModeA,
                triggerModeB: TriggerModeB,
                triggerModeC: TriggerModeC,
                toggleFrame: ToggleFixedFrame,
                toggleOverlay: ToggleResultOverlay,
                toggleClickThrough: ToggleClickThrough,
                toggleLens: ToggleLensOverlay,
                resetPositions: ResetAllPositions,
                exit: ExitApplication
            );

            _trayManager.ShowNotification("KuronekoPict 起動完了", "画面OCR翻訳アプリが常駐しました。[Ctrl+Shift+S] で全画面翻訳/クリアをトグルできます。");
        }

        private void CreateMessageWindow()
        {
            var parameters = new HwndSourceParameters("KuronekoPict_MessageWindow")
            {
                WindowStyle = 0,
                ExtendedWindowStyle = NativeMethods.WS_EX_TOOLWINDOW,
                Width = 0,
                Height = 0,
                PositionX = -1000,
                PositionY = -1000
            };
            _messageHwndSource = new HwndSource(parameters);
            AppStateManager.Instance.HotkeyService.Initialize(_messageHwndSource);
        }

        public void RegisterHotkeys()
        {
            var service = AppStateManager.Instance.HotkeyService;
            var config = AppStateManager.Instance.Config;

            service.UnregisterAll();

            // Mode A (任意矩形) - 有効時のみ
            if (config.EnableModeA)
            {
                service.Register(config.HotkeyModeA, TriggerModeA);
            }

            // Mode B (全画面 - トグル) - 有効時のみ
            if (config.EnableModeB)
            {
                service.Register(config.HotkeyModeB, TriggerModeB);
            }

            // Mode C (固定枠) - 有効時のみ
            if (config.EnableModeC)
            {
                service.Register(config.HotkeyModeC, TriggerModeC);
                service.Register(config.HotkeyToggleFrame, ToggleFixedFrame);
            }

            // インプレース上書きオーバーレイ 表示/非表示
            service.Register(config.HotkeyToggleLens, ToggleLensOverlay);

            // カード型翻訳オーバーレイ 表示/非表示
            service.Register(config.HotkeyToggleOverlay, ToggleResultOverlay);

            // クリックスルー ON / OFF
            service.Register(config.HotkeyToggleClickThrough, ToggleClickThrough);

            // 履歴 前/次
            service.Register(config.HotkeyPrev, () => AppStateManager.Instance.ShowPreviousResult());
            service.Register(config.HotkeyNext, () => AppStateManager.Instance.ShowNextResult());

            // TTS停止
            service.Register(config.HotkeyStopTts, () => AppStateManager.Instance.StopTts());
        }

        private bool IsAnyOverlayVisible()
        {
            return (_lensOverlay != null && _lensOverlay.IsVisible) ||
                   (_resultOverlay != null && _resultOverlay.IsVisible);
        }

        private void ClearAllOverlays()
        {
            _lensOverlay?.ClearOverlay();
            _resultOverlay?.ClearResult();
            AppStateManager.Instance.StopTts();
            _isModeBActive = false;
        }

        public void TriggerModeA()
        {
            if (!AppStateManager.Instance.Config.EnableModeA) return;

            Dispatcher.Invoke(() =>
            {
                // オーバーレイ表示中の1回目は消去（クリア）を挟む
                if (IsAnyOverlayVisible())
                {
                    ClearAllOverlays();
                    return;
                }

                var selWindow = new SelectionOverlayWindow();
                selWindow.Show();
            });
        }

        /// <summary>
        /// Mode B: オーバーレイ表示中の1回目は消去、非表示時は全画面キャプチャ＆翻訳表示 (トグル)
        /// </summary>
        public void TriggerModeB()
        {
            Dispatcher.Invoke(() =>
            {
                if (IsAnyOverlayVisible() || _isModeBActive)
                {
                    ClearAllOverlays();
                    return;
                }

                // キャプチャ & 翻訳表示
                var config = AppStateManager.Instance.Config;
                try
                {
                    var screens = Screen.AllScreens;
                    int idx = (config.TargetMonitorIndex >= 0 && config.TargetMonitorIndex < screens.Length) ? config.TargetMonitorIndex : 0;
                    var targetScreen = screens[idx];

                    var bitmap = AppStateManager.Instance.CaptureService.CaptureMonitor(idx);
                    _isModeBActive = true;
                    _ = AppStateManager.Instance.ProcessBitmapAsync(bitmap, "ModeB", targetScreen.Bounds.Left, targetScreen.Bounds.Top);
                }
                catch (Exception ex)
                {
                    _isModeBActive = false;
                    MessageBox.Show($"Mode B キャプチャ失敗: {ex.Message}", "KuronekoPict", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            });
        }

        public void TriggerModeC()
        {
            if (!AppStateManager.Instance.Config.EnableModeC) return;

            Dispatcher.Invoke(() =>
            {
                // オーバーレイ表示中の1回目は消去（クリア）を挟む
                if (IsAnyOverlayVisible())
                {
                    ClearAllOverlays();
                    return;
                }

                if (_fixedFrameGuide == null || !_fixedFrameGuide.IsVisible)
                {
                    _fixedFrameGuide?.Show();
                }

                try
                {
                    var bitmap = _fixedFrameGuide!.CaptureInnerArea();
                    double innerLeft = _fixedFrameGuide.Left + 3;
                    double innerTop = _fixedFrameGuide.Top + 26;
                    _ = AppStateManager.Instance.ProcessBitmapAsync(bitmap, "ModeC", innerLeft, innerTop);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Mode C キャプチャ失敗: {ex.Message}", "KuronekoPict", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            });
        }

        public void ToggleLensOverlay()
        {
            Dispatcher.Invoke(() =>
            {
                _lensOverlay?.ToggleVisibility();
            });
        }

        public void ToggleFixedFrame()
        {
            if (!AppStateManager.Instance.Config.EnableModeC) return;

            Dispatcher.Invoke(() =>
            {
                if (_fixedFrameGuide == null) return;
                if (_fixedFrameGuide.IsVisible)
                {
                    _fixedFrameGuide.Hide();
                    AppStateManager.Instance.Config.IsFixedFrameVisible = false;
                }
                else
                {
                    _fixedFrameGuide.Show();
                    AppStateManager.Instance.Config.IsFixedFrameVisible = true;
                }
                AppStateManager.Instance.Config.Save();
            });
        }

        public void ToggleResultOverlay()
        {
            Dispatcher.Invoke(() =>
            {
                if (_resultOverlay == null) return;
                if (_resultOverlay.IsVisible)
                {
                    _resultOverlay.Hide();
                }
                else
                {
                    _resultOverlay.Show();
                }
            });
        }

        public void ToggleClickThrough()
        {
            Dispatcher.Invoke(() =>
            {
                if (_resultOverlay == null) return;
                if (!_resultOverlay.IsVisible)
                {
                    _resultOverlay.Show();
                }
                _resultOverlay.ToggleClickThroughMode();
            });
        }

        public void ResetAllPositions()
        {
            Dispatcher.Invoke(() =>
            {
                _fixedFrameGuide?.ResetPosition();
                _resultOverlay?.ResetPosition();
                _lensOverlay?.ClearOverlay();
                _isModeBActive = false;
                MessageBox.Show("固定枠およびオーバーレイの座標を画面中央に復帰しました。", "KuronekoPict", MessageBoxButton.OK, MessageBoxImage.Information);
            });
        }

        public void OpenSettings()
        {
            Dispatcher.Invoke(() =>
            {
                if (_settingsWindow != null && _settingsWindow.IsVisible)
                {
                    _settingsWindow.Activate();
                    return;
                }

                _settingsWindow = new SettingsWindow(() =>
                {
                    // 設定適用後のコールバック
                    RegisterHotkeys();
                    _trayManager?.InitializeTray();

                    if (!AppStateManager.Instance.Config.EnableModeC && _fixedFrameGuide != null && _fixedFrameGuide.IsVisible)
                    {
                        _fixedFrameGuide.Hide();
                    }

                    if (_lensOverlay != null && _lensOverlay.IsVisible)
                    {
                        var lastResult = AppStateManager.Instance.HistoryBuffer.LastOrDefault();
                        if (lastResult != null)
                        {
                            _lensOverlay.RenderLensBlocks(lastResult);
                        }
                    }

                    if (_resultOverlay != null)
                    {
                        if (AppStateManager.Instance.Config.EnableOverlay && !_resultOverlay.IsVisible)
                            _resultOverlay.Show();
                        else if (!AppStateManager.Instance.Config.EnableOverlay && _resultOverlay.IsVisible)
                            _resultOverlay.Hide();
                    }
                });
                _settingsWindow.ShowDialog();
            });
        }

        public void ExitApplication()
        {
            _mouseHookService?.Dispose();
            _fixedFrameGuide?.Close();
            _resultOverlay?.Close();
            _lensOverlay?.Close();
            _settingsWindow?.Close();
            _trayManager?.Dispose();
            _messageHwndSource?.Dispose();
            _mutex?.ReleaseMutex();
            Shutdown();
        }

        private void Application_Exit(object sender, ExitEventArgs e)
        {
            _mouseHookService?.Dispose();
            _trayManager?.Dispose();
            _messageHwndSource?.Dispose();
            _mutex?.ReleaseMutex();
        }
    }
}
