using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using KuronekoPict.Native;

namespace KuronekoPict.Services
{
    public class CaptureService
    {
        /// <summary>
        /// 全画面（マルチモニタ仮想画面全体）をキャプチャしてBitmapを返します。
        /// </summary>
        public Bitmap CaptureVirtualScreen()
        {
            int left = NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN);
            int top = NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN);
            int width = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN);
            int height = NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN);

            var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bitmap))
            {
                g.CopyFromScreen(left, top, 0, 0, new Size(width, height), CopyPixelOperation.SourceCopy);
            }
            return bitmap;
        }

        /// <summary>
        /// 指定した仮想スクリーン座標の矩形領域をキャプチャします。
        /// </summary>
        public Bitmap CaptureRegion(Rectangle screenRect)
        {
            if (screenRect.Width <= 0 || screenRect.Height <= 0)
            {
                throw new ArgumentException("無効なキャプチャ領域サイズです。");
            }

            var bitmap = new Bitmap(screenRect.Width, screenRect.Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bitmap))
            {
                g.CopyFromScreen(screenRect.Left, screenRect.Top, 0, 0, screenRect.Size, CopyPixelOperation.SourceCopy);
            }
            return bitmap;
        }

        /// <summary>
        /// 指定ディスプレイ番号の画面全体をキャプチャします（Mode B）。
        /// </summary>
        public Bitmap CaptureMonitor(int monitorIndex)
        {
            var screens = Screen.AllScreens;
            if (screens.Length == 0)
                throw new InvalidOperationException("ディスプレイが見つかりません。");

            if (monitorIndex < 0 || monitorIndex >= screens.Length)
            {
                monitorIndex = 0; // デフォルトはプライマリ
            }

            var targetScreen = screens[monitorIndex];
            return CaptureRegion(targetScreen.Bounds);
        }

        /// <summary>
        /// DPIスケーリングを考慮してWPF論理ピクセルから物理ピクセル矩形に変換します。
        /// </summary>
        public Rectangle DipToPhysicalPixels(double x, double y, double width, double height, double dpiScaleX, double dpiScaleY)
        {
            int pxX = (int)Math.Round(x * dpiScaleX);
            int pxY = (int)Math.Round(y * dpiScaleY);
            int pxW = (int)Math.Round(width * dpiScaleX);
            int pxH = (int)Math.Round(height * dpiScaleY);
            return new Rectangle(pxX, pxY, pxW, pxH);
        }
    }
}
