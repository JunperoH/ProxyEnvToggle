// 生成 ProxyEnvToggle 的图标：一个圆角开关（暗底 + 绿色滑块）
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

class IconGen
{
    static void Main(string[] args)
    {
        string outPath = args.Length > 0 ? args[0] : "app.ico";

        int size = 256;
        using (Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb))
        {
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                // 背景：深色圆角方块
                Rectangle bg = new Rectangle(8, 8, size - 16, size - 16);
                using (GraphicsPath bgPath = RoundRect(bg, 52))
                using (LinearGradientBrush br = new LinearGradientBrush(
                           bg, Color.FromArgb(0x18, 0x22, 0x38), Color.FromArgb(0x0B, 0x11, 0x1E), 90f))
                {
                    g.FillPath(br, bgPath);
                }

                // 开关轨道（绿色 = ON）
                Rectangle track = new Rectangle(38, 96, 180, 68);
                using (GraphicsPath trackPath = RoundRect(track, 34))
                using (LinearGradientBrush tb = new LinearGradientBrush(
                           track, Color.FromArgb(0x22, 0xC5, 0x5E), Color.FromArgb(0x12, 0x9A, 0x43), 0f))
                {
                    g.FillPath(tb, trackPath);
                }

                // 滑块（白色圆）
                int knobD = 56;
                Rectangle knob = new Rectangle(track.Right - knobD - 6, track.Top + 6, knobD, knobD);
                using (SolidBrush kb = new SolidBrush(Color.FromArgb(0xF7, 0xFB, 0xFF)))
                {
                    g.FillEllipse(kb, knob);
                }
                // 滑块高光
                using (SolidBrush hl = new SolidBrush(Color.FromArgb(60, 255, 255, 255)))
                {
                    g.FillEllipse(hl, new Rectangle(knob.Left + 10, knob.Top + 8, 22, 18));
                }

                // 底部两条“信号”短线，暗示网络
                using (Pen p = new Pen(Color.FromArgb(0x5C, 0x7C, 0xA8), 9f))
                {
                    p.StartCap = LineCap.Round;
                    p.EndCap = LineCap.Round;
                    g.DrawLine(p, 52, 196, 100, 196);
                    g.DrawLine(p, 116, 196, 204, 196);
                }
                using (Pen p2 = new Pen(Color.FromArgb(0x22, 0xC5, 0x5E), 9f))
                {
                    p2.StartCap = LineCap.Round;
                    p2.EndCap = LineCap.Round;
                    g.DrawLine(p2, 52, 196, 78, 196);
                }
            }

            // 编码为 PNG
            byte[] png;
            using (MemoryStream ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                png = ms.ToArray();
            }

            // 写 ICO（单张 256x256 PNG 条目）
            using (FileStream fs = new FileStream(outPath, FileMode.Create, FileAccess.Write))
            using (BinaryWriter w = new BinaryWriter(fs))
            {
                w.Write((ushort)0);       // reserved
                w.Write((ushort)1);       // type = icon
                w.Write((ushort)1);       // count
                w.Write((byte)0);         // width  (0 => 256)
                w.Write((byte)0);         // height (0 => 256)
                w.Write((byte)0);         // color count
                w.Write((byte)0);         // reserved
                w.Write((ushort)1);       // planes
                w.Write((ushort)32);      // bit count
                w.Write((uint)png.Length);// bytes in res
                w.Write((uint)22);        // offset
                w.Write(png);
            }
        }
        Console.WriteLine("icon written: " + outPath);
    }

    static GraphicsPath RoundRect(Rectangle r, int radius)
    {
        GraphicsPath p = new GraphicsPath();
        int d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
