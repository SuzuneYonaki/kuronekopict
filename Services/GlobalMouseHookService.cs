using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Input;
using KuronekoPict.Native;

namespace KuronekoPict.Services
{
    public class GlobalMouseHookService : IDisposable
    {
        private IntPtr _hookId = IntPtr.Zero;
        private NativeMethods.LowLevelMouseProc? _proc;
        public event Action<int>? CtrlMouseWheelScrolled;

        public void Start()
        {
            if (_hookId != IntPtr.Zero) return;

            _proc = HookCallback;
            using var curProcess = Process.GetCurrentProcess();
            using var curModule = curProcess.MainModule;
            var hMod = NativeMethods.GetModuleHandle(curModule?.ModuleName);
            _hookId = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _proc, hMod, 0);
        }

        public void Stop()
        {
            if (_hookId != IntPtr.Zero)
            {
                NativeMethods.UnhookWindowsHookEx(_hookId);
                _hookId = IntPtr.Zero;
            }
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && (int)wParam == NativeMethods.WM_MOUSEWHEEL)
            {
                bool isCtrlPressed = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
                bool isShiftPressed = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
                if (isCtrlPressed && isShiftPressed)
                {
                    var hookStruct = Marshal.PtrToStructure<NativeMethods.MSLLHOOKSTRUCT>(lParam);
                    short wheelDelta = (short)((hookStruct.mouseData >> 16) & 0xFFFF);
                    int direction = wheelDelta > 0 ? 1 : -1;
                    CtrlMouseWheelScrolled?.Invoke(direction);
                }
            }

            return NativeMethods.CallNextHookEx(_hookId, nCode, wParam, lParam);
        }

        public void Dispose()
        {
            Stop();
        }
    }
}
