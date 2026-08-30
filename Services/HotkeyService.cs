using System;
using System.Collections.Generic;
using System.Windows.Interop;
using KuronekoPict.Models;
using KuronekoPict.Native;

namespace KuronekoPict.Services
{
    public class HotkeyService : IDisposable
    {
        private HwndSource? _hwndSource;
        private IntPtr _hWnd = IntPtr.Zero;
        private readonly Dictionary<int, Action> _hotkeyActions = new();
        private int _currentId = 9000;

        public void Initialize(HwndSource hwndSource)
        {
            _hwndSource = hwndSource;
            _hWnd = hwndSource.Handle;
            _hwndSource.AddHook(HwndHook);
        }

        public int Register(HotkeyBinding binding, Action action)
        {
            if (_hWnd == IntPtr.Zero || binding == null || binding.KeyCode == 0)
                return -1;

            uint modifiers = NativeMethods.MOD_NOREPEAT;
            if (binding.Alt) modifiers |= NativeMethods.MOD_ALT;
            if (binding.Ctrl) modifiers |= NativeMethods.MOD_CONTROL;
            if (binding.Shift) modifiers |= NativeMethods.MOD_SHIFT;
            if (binding.Win) modifiers |= NativeMethods.MOD_WIN;

            int id = ++_currentId;
            bool success = NativeMethods.RegisterHotKey(_hWnd, id, modifiers, (uint)binding.KeyCode);
            if (success)
            {
                _hotkeyActions[id] = action;
                return id;
            }
            return -1;
        }

        public void UnregisterAll()
        {
            if (_hWnd != IntPtr.Zero)
            {
                foreach (var id in _hotkeyActions.Keys)
                {
                    NativeMethods.UnregisterHotKey(_hWnd, id);
                }
            }
            _hotkeyActions.Clear();
        }

        private IntPtr HwndHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == NativeMethods.WM_HOTKEY)
            {
                int id = wParam.ToInt32();
                if (_hotkeyActions.TryGetValue(id, out var action))
                {
                    action?.Invoke();
                    handled = true;
                }
            }
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            UnregisterAll();
            if (_hwndSource != null)
            {
                _hwndSource.RemoveHook(HwndHook);
                _hwndSource = null;
            }
        }
    }
}
