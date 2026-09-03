using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms;
using System.Windows.Input;
using KuronekoPict.Models;
using KuronekoPict.Native;
using KuronekoPict.Services;
using KuronekoPict.Services.Tts;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MessageBox = System.Windows.MessageBox;

namespace KuronekoPict.Views
{
    public partial class SettingsWindow : Window
    {
        private readonly AppConfig _config;
        private readonly Action _onApplyCallback;
        private readonly Dictionary<System.Windows.Controls.TextBox, HotkeyBinding> _pendingHotkeys = new();

        public SettingsWindow(Action onApplyCallback)
        {
            InitializeComponent();
            _config = AppConfig.Load();
            _onApplyCallback = onApplyCallback;

            LoadConfigToUi();
        }

        private void LoadConfigToUi()
        {
            // Mode Enable
            ChkEnableModeA.IsChecked = _config.EnableModeA;
            ChkEnableModeB.IsChecked = _config.EnableModeB;
            ChkEnableModeC.IsChecked = _config.EnableModeC;

            // Hotkeys
            SetHotkeyText(TxtHotkeyModeA, _config.HotkeyModeA);
            SetHotkeyText(TxtHotkeyModeB, _config.HotkeyModeB);
            SetHotkeyText(TxtHotkeyModeC, _config.HotkeyModeC);
            SetHotkeyText(TxtHotkeyToggleLens, _config.HotkeyToggleLens);
            SetHotkeyText(TxtHotkeyToggleOverlay, _config.HotkeyToggleOverlay);
            SetHotkeyText(TxtHotkeyToggleFrame, _config.HotkeyToggleFrame);
            SetHotkeyText(TxtHotkeyToggleClickThrough, _config.HotkeyToggleClickThrough);
            SetHotkeyText(TxtHotkeyStopTts, _config.HotkeyStopTts);

            // Displays
            CmbDisplayIndex.Items.Clear();
            var screens = Screen.AllScreens;
            for (int i = 0; i < screens.Length; i++)
            {
                var s = screens[i];
                CmbDisplayIndex.Items.Add($"ディスプレイ {i + 1} ({s.Bounds.Width}x{s.Bounds.Height}) {(s.Primary ? "[Primary]" : "")}");
            }
            if (_config.TargetMonitorIndex >= 0 && _config.TargetMonitorIndex < screens.Length)
            {
                CmbDisplayIndex.SelectedIndex = _config.TargetMonitorIndex;
            }
            else
            {
                CmbDisplayIndex.SelectedIndex = 0;
            }

            // OCR Preprocessing Settings
            SliderOcrScale.Value = Math.Clamp(_config.OcrScale, 1.5, 3.5);
            ChkOcrSharpen.IsChecked = _config.OcrSharpen;
            ChkOcrAddPadding.IsChecked = _config.OcrAddPadding;

            // Translation Backend
            CmbTranslator.SelectedIndex = _config.TranslatorType switch
            {
                "Qwen" => 0,
                "LocalAI" => 2,
                "DeepLWeb" => 3,
                _ => 1 // GoogleWeb (default)
            };

            CmbDevice.SelectedIndex = _config.Device.Equals("GPU", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            SliderGpuLayers.Value = Math.Clamp(_config.GpuLayerCount, 0, 99);
            TxtCpuThreads.Text = _config.CpuThreads.ToString();
            TxtContextSize.Text = _config.ContextSize.ToString();

            TxtQwenModelPath.Text = _config.QwenModelPath;
            TxtQwenSystemPrompt.Text = _config.QwenSystemPrompt;

            TxtLocalAiEndpoint.Text = _config.LocalAiEndpoint;
            TxtDeepLApiKey.Password = _config.DeepLApiKey;

            UpdateTranslatorUiState();

            // Output
            ChkEnableInPlaceLens.IsChecked = _config.EnableInPlaceLens;
            SliderLensScale.Value = Math.Clamp(_config.LensScale, 0.5, 2.5);
            ChkEnableOverlay.IsChecked = _config.EnableOverlay;
            ChkOutputToFile.IsChecked = _config.OutputToFile;
            TxtOutputFilePath.Text = _config.OutputFilePath;
            RadioAppend.IsChecked = _config.OutputAppend;
            RadioOverwrite.IsChecked = !_config.OutputAppend;

            // TTS
            ChkEnableTts.IsChecked = _config.EnableTts;
            CmbTtsEngine.SelectedIndex = _config.TtsEngineType switch
            {
                "EdgeOnline" => 1,
                "VOICEVOX" => 2,
                "SAPI5" => 3,
                _ => 0
            };
            SliderTtsVolume.Value = _config.TtsVolume;
            SliderTtsRate.Value = _config.TtsRate;
            TxtVoicevoxUrl.Text = _config.VoicevoxEndpoint;
            TxtVoicevoxSpeakerId.Text = _config.VoicevoxSpeakerId.ToString();

            PopulateVoices();
        }

        private void SetHotkeyText(System.Windows.Controls.TextBox tb, HotkeyBinding binding)
        {
            tb.Text = binding.ToString();
            _pendingHotkeys[tb] = new HotkeyBinding(binding.Ctrl, binding.Alt, binding.Shift, binding.Win, binding.KeyCode);
        }

        private void HotkeyTextBox_DoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (sender is System.Windows.Controls.TextBox tb)
            {
                OpenHotkeyCaptureDialog(tb);
            }
        }

        private void BtnChangeHotkey_Click(object sender, RoutedEventArgs e)
        {
            if (sender is System.Windows.Controls.Button btn)
            {
                var tb = btn.Tag?.ToString() switch
                {
                    "ModeB" => TxtHotkeyModeB,
                    "Lens" => TxtHotkeyToggleLens,
                    "ToggleOverlay" => TxtHotkeyToggleOverlay,
                    "ModeA" => TxtHotkeyModeA,
                    "ModeC" => TxtHotkeyModeC,
                    "ToggleFrame" => TxtHotkeyToggleFrame,
                    "ClickThrough" => TxtHotkeyToggleClickThrough,
                    "StopTts" => TxtHotkeyStopTts,
                    _ => null
                };

                if (tb != null)
                {
                    OpenHotkeyCaptureDialog(tb);
                }
            }
        }

        private void OpenHotkeyCaptureDialog(System.Windows.Controls.TextBox tb)
        {
            string actionName = tb.Name switch
            {
                nameof(TxtHotkeyModeB) => "全画面キャプチャ (トグル)",
                nameof(TxtHotkeyToggleLens) => "インプレース上書き切替",
                nameof(TxtHotkeyToggleOverlay) => "カード型 翻訳オーバーレイ切替",
                nameof(TxtHotkeyModeA) => "任意矩形キャプチャ",
                nameof(TxtHotkeyModeC) => "固定枠キャプチャ",
                nameof(TxtHotkeyToggleFrame) => "固定枠ガイド 表示/非表示 切替",
                nameof(TxtHotkeyToggleClickThrough) => "クリックスルー ON/OFF",
                nameof(TxtHotkeyStopTts) => "TTS 音声手動停止",
                _ => "ショートカットキー"
            };

            var current = _pendingHotkeys.TryGetValue(tb, out var hk) ? hk : new HotkeyBinding();
            var dialog = new HotkeyCaptureDialog(actionName, current)
            {
                Owner = this
            };

            if (dialog.ShowDialog() == true && dialog.ResultHotkey != null)
            {
                _pendingHotkeys[tb] = dialog.ResultHotkey;
                tb.Text = dialog.ResultHotkey.ToString();
            }
        }

        private async void PopulateVoices()
        {
            if (CmbTtsVoice == null || CmbTtsEngine == null) return;

            CmbTtsVoice.Items.Clear();
            int engineIdx = CmbTtsEngine.SelectedIndex;

            try
            {
                IEnumerable<string> voices = Array.Empty<string>();

                if (engineIdx == 1) // Online Multilingual
                {
                    voices = OnlineMultilingualTtsEngine.SupportedVoices;
                }
                else if (engineIdx == 2) // VOICEVOX
                {
                    string endpoint = TxtVoicevoxUrl?.Text ?? "http://127.0.0.1:50021";
                    var vv = new VoicevoxTtsEngine(endpoint);
                    var fetched = await vv.FetchSpeakersAsync();
                    voices = fetched.Count > 0 ? fetched : vv.GetAvailableVoices();
                }
                else if (engineIdx == 3) // SAPI5
                {
                    voices = new Sapi5TtsEngine().GetAvailableVoices();
                }
                else // Windows Speech (0)
                {
                    voices = new WindowsTtsEngine().GetAvailableVoices();
                }

                foreach (var v in voices)
                {
                    CmbTtsVoice.Items.Add(v);
                }

                if (!string.IsNullOrEmpty(_config.TtsVoiceName) && CmbTtsVoice.Items.Contains(_config.TtsVoiceName))
                {
                    CmbTtsVoice.SelectedItem = _config.TtsVoiceName;
                }
                else if (CmbTtsVoice.Items.Count > 0)
                {
                    CmbTtsVoice.SelectedIndex = 0;
                }
            }
            catch { }
        }

        private void CmbTtsVoice_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (CmbTtsEngine.SelectedIndex == 2 && CmbTtsVoice.SelectedItem is string selectedVoice)
            {
                var id = VoicevoxTtsEngine.GetSpeakerIdFromDisplayName(selectedVoice);
                if (id.HasValue && TxtVoicevoxSpeakerId != null)
                {
                    TxtVoicevoxSpeakerId.Text = id.Value.ToString();
                }
            }
        }

        private void BtnRefreshVoices_Click(object sender, RoutedEventArgs e)
        {
            PopulateVoices();
        }

        private void CmbTranslator_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateTranslatorUiState();
        }

        private void CmbDevice_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (SliderGpuLayers == null) return;
            SliderGpuLayers.IsEnabled = CmbDevice.SelectedIndex == 1;
        }

        private void UpdateTranslatorUiState()
        {
            if (GroupQwen == null || TxtLocalAiEndpoint == null || TxtDeepLApiKey == null) return;

            int idx = CmbTranslator.SelectedIndex;
            GroupQwen.Visibility = idx == 0 ? Visibility.Visible : Visibility.Collapsed;

            TxtLocalAiEndpoint.IsEnabled = idx == 2;
            TxtDeepLApiKey.IsEnabled = idx == 3;

            if (SliderGpuLayers != null && CmbDevice != null)
            {
                SliderGpuLayers.IsEnabled = CmbDevice.SelectedIndex == 1;
            }
        }

        private void BtnBrowseQwenModel_Click(object sender, RoutedEventArgs e)
        {
            using var ofd = new OpenFileDialog
            {
                Filter = "GGUF Models (*.gguf)|*.gguf|All Files (*.*)|*.*",
                Title = "Qwen GGUF モデルファイルを選択"
            };
            if (ofd.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                TxtQwenModelPath.Text = ofd.FileName;
            }
        }

        private void CmbTtsEngine_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (CmbTtsEngine == null || TxtVoicevoxUrl == null || TxtVoicevoxSpeakerId == null) return;
            bool isVoicevox = CmbTtsEngine.SelectedIndex == 2;
            TxtVoicevoxUrl.IsEnabled = isVoicevox;
            TxtVoicevoxSpeakerId.IsEnabled = isVoicevox;
            PopulateVoices();
        }

        private void BtnBrowseFile_Click(object sender, RoutedEventArgs e)
        {
            using var sfd = new SaveFileDialog
            {
                Filter = "Text Files (*.txt)|*.txt|All Files (*.*)|*.*",
                FileName = TxtOutputFilePath.Text
            };
            if (sfd.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                TxtOutputFilePath.Text = sfd.FileName;
            }
        }

        private void BtnResetFixedFrame_Click(object sender, RoutedEventArgs e)
        {
            var frameWin = System.Windows.Application.Current.Windows.OfType<FixedFrameGuideWindow>().FirstOrDefault();
            frameWin?.ResetPosition();
            MessageBox.Show("固定枠ガイドの座標を画面中央にリセットしました。", "KuronekoPict", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void BtnResetOverlay_Click(object sender, RoutedEventArgs e)
        {
            var overlayWin = System.Windows.Application.Current.Windows.OfType<ResultDisplayOverlay>().FirstOrDefault();
            overlayWin?.ResetPosition();
            MessageBox.Show("翻訳結果オーバーレイの座標を画面中央にリセットしました。", "KuronekoPict", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void BtnSave_Click(object sender, RoutedEventArgs e)
        {
            // モード有効化反映
            _config.EnableModeA = ChkEnableModeA.IsChecked ?? false;
            _config.EnableModeB = ChkEnableModeB.IsChecked ?? true;
            _config.EnableModeC = ChkEnableModeC.IsChecked ?? false;

            // ホットキー反映
            if (_pendingHotkeys.TryGetValue(TxtHotkeyModeA, out var hkA)) _config.HotkeyModeA = hkA;
            if (_pendingHotkeys.TryGetValue(TxtHotkeyModeB, out var hkB)) _config.HotkeyModeB = hkB;
            if (_pendingHotkeys.TryGetValue(TxtHotkeyModeC, out var hkC)) _config.HotkeyModeC = hkC;
            if (_pendingHotkeys.TryGetValue(TxtHotkeyToggleLens, out var hkL)) _config.HotkeyToggleLens = hkL;
            if (_pendingHotkeys.TryGetValue(TxtHotkeyToggleOverlay, out var hkO)) _config.HotkeyToggleOverlay = hkO;
            if (_pendingHotkeys.TryGetValue(TxtHotkeyToggleFrame, out var hkF)) _config.HotkeyToggleFrame = hkF;
            if (_pendingHotkeys.TryGetValue(TxtHotkeyToggleClickThrough, out var hkT)) _config.HotkeyToggleClickThrough = hkT;
            if (_pendingHotkeys.TryGetValue(TxtHotkeyStopTts, out var hkS)) _config.HotkeyStopTts = hkS;

            _config.TargetMonitorIndex = CmbDisplayIndex.SelectedIndex;

            // OCR Preprocessing Settings
            _config.OcrScale = Math.Clamp(SliderOcrScale.Value, 1.5, 3.5);
            _config.OcrSharpen = ChkOcrSharpen.IsChecked ?? true;
            _config.OcrAddPadding = ChkOcrAddPadding.IsChecked ?? true;

            // Multi-Backend Translation Settings
            _config.TranslatorType = CmbTranslator.SelectedIndex switch
            {
                0 => "Qwen",
                2 => "LocalAI",
                3 => "DeepLWeb",
                _ => "GoogleWeb"
            };

            _config.Device = CmbDevice.SelectedIndex == 1 ? "GPU" : "CPU";
            _config.GpuLayerCount = (int)SliderGpuLayers.Value;
            if (int.TryParse(TxtCpuThreads.Text, out int th)) _config.CpuThreads = Math.Max(1, th);
            if (int.TryParse(TxtContextSize.Text, out int ctx)) _config.ContextSize = Math.Max(2048, ctx);

            _config.QwenModelPath = TxtQwenModelPath.Text;
            _config.QwenSystemPrompt = TxtQwenSystemPrompt.Text;

            _config.LocalAiEndpoint = TxtLocalAiEndpoint.Text;
            _config.DeepLApiKey = TxtDeepLApiKey.Password;

            _config.EnableInPlaceLens = ChkEnableInPlaceLens.IsChecked ?? true;
            _config.LensScale = SliderLensScale.Value;
            _config.EnableOverlay = ChkEnableOverlay.IsChecked ?? true;
            _config.OutputToFile = ChkOutputToFile.IsChecked ?? false;
            _config.OutputFilePath = TxtOutputFilePath.Text;
            _config.OutputAppend = RadioAppend.IsChecked ?? true;

            _config.EnableTts = ChkEnableTts.IsChecked ?? false;
            _config.TtsEngineType = CmbTtsEngine.SelectedIndex switch
            {
                1 => "EdgeOnline",
                2 => "VOICEVOX",
                3 => "SAPI5",
                _ => "Windows"
            };
            _config.TtsVoiceName = CmbTtsVoice.SelectedItem?.ToString() ?? "";
            _config.TtsVolume = (int)SliderTtsVolume.Value;
            _config.TtsRate = SliderTtsRate.Value;
            _config.VoicevoxEndpoint = TxtVoicevoxUrl.Text;
            if (int.TryParse(TxtVoicevoxSpeakerId.Text, out int spkId))
            {
                _config.VoicevoxSpeakerId = spkId;
            }

            AppStateManager.Instance.ReloadConfig(_config);
            _onApplyCallback?.Invoke();

            this.Close();
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }
    }
}
