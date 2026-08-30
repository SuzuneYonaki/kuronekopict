using System.Windows;
using System.Windows.Input;
using KuronekoPict.Models;

namespace KuronekoPict.Views
{
    public partial class HotkeyCaptureDialog : Window
    {
        public HotkeyBinding? ResultHotkey { get; private set; }
        private HotkeyBinding? _currentCaptured;

        public HotkeyCaptureDialog(string actionName, HotkeyBinding currentBinding)
        {
            InitializeComponent();
            TxtActionName.Text = $"【 {actionName} 】";
            _currentCaptured = currentBinding;
            TxtCapturedKey.Text = currentBinding.ToString();
        }

        private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            e.Handled = true;

            var key = e.Key == Key.System ? e.SystemKey : e.Key;

            // ESC キーでキャンセル
            if (key == Key.Escape)
            {
                DialogResult = false;
                Close();
                return;
            }

            // 単体修飾キーのみの場合は無視
            if (key == Key.LeftCtrl || key == Key.RightCtrl ||
                key == Key.LeftAlt || key == Key.RightAlt ||
                key == Key.LeftShift || key == Key.RightShift ||
                key == Key.LWin || key == Key.RWin)
            {
                return;
            }

            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            bool alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
            bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            bool win = (Keyboard.Modifiers & ModifierKeys.Windows) != 0;

            int vk = KeyInterop.VirtualKeyFromKey(key);
            _currentCaptured = new HotkeyBinding(ctrl, alt, shift, win, vk);
            TxtCapturedKey.Text = _currentCaptured.ToString();
        }

        private void BtnOk_Click(object sender, RoutedEventArgs e)
        {
            if (_currentCaptured != null)
            {
                ResultHotkey = _currentCaptured;
                DialogResult = true;
            }
            Close();
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
