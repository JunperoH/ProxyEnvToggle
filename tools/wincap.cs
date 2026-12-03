// 按窗口标题定位并截图（用 PrintWindow 直接渲染窗口内容，不受遮挡影响）
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;

class WinCap
{
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int c);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr p);
    [DllImport("user32.dll")] static extern int GetWindowTextLength(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();

    delegate bool EnumProc(IntPtr h, IntPtr p);
    struct RECT { public int Left, Top, Right, Bottom; }

    static void Main(string[] args)
    {
        SetProcessDPIAware();
        string target = args.Length > 0 ? args[0] : "代理环境变量";
        string outPath = args.Length > 1 ? args[1] : "shot.png";

        IntPtr found = IntPtr.Zero;
        EnumWindows(delegate(IntPtr h, IntPtr p)
        {
            if (!IsWindowVisible(h)) return true;
            int len = GetWindowTextLength(h);
            if (len == 0) return true;
            StringBuilder sb = new StringBuilder(len + 2);
            GetWindowText(h, sb, sb.Capacity);
            if (sb.ToString().IndexOf(target, StringComparison.Ordinal) >= 0) { found = h; return false; }
            return true;
        }, IntPtr.Zero);

        if (found == IntPtr.Zero) { Console.WriteLine("WINDOW_NOT_FOUND"); return; }

        ShowWindow(found, 9); // SW_RESTORE
        System.Threading.Thread.Sleep(600);

        RECT r;
        if (!GetWindowRect(found, out r)) { Console.WriteLine("GETRECT_FAILED"); return; }
        int w = r.Right - r.Left, h2 = r.Bottom - r.Top;
        if (w <= 0 || h2 <= 0) { Console.WriteLine("BAD_SIZE"); return; }

        using (Bitmap bmp = new Bitmap(w, h2))
        {
            using (Graphics g = Graphics.FromImage(bmp))
            {
                IntPtr hdc = g.GetHdc();
                // PW_RENDERFULLCONTENT = 0x00000002
                bool ok = PrintWindow(found, hdc, 2);
                g.ReleaseHdc(hdc);
                if (!ok) { Console.WriteLine("PRINTWINDOW_FAILED"); return; }
            }
            bmp.Save(outPath, ImageFormat.Png);
        }
        Console.WriteLine("CAPTURED " + outPath + " " + w + "x" + h2);
    }
}
