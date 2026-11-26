# 生成 MaxDesktop 图标：src/MaxDesktop/app.ico（多尺寸）+ 预览 PNG
# 设计（macOS Big Sur 风格）：
#   超椭圆(squircle)底板 + 蓝色渐变 + 顶部高光 + 底部柔和投影
#   白色窗口带红黄绿"交通灯"，绿灯 = macOS 的全屏到新空间，正是本工具的行为
#   顶部一排小缩略图 = 调度中心(Mission Control)的多个桌面
# 用法：powershell -ExecutionPolicy Bypass -File tools\make-icon.ps1 [-PreviewDir <dir>]
param([string]$PreviewDir = "")

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$icoPath = Join-Path $root "src\MaxDesktop\app.ico"

Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @"
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

public static class IconMaker
{
    // 超椭圆（|x|^n + |y|^n = 1），近似 Apple 的连续圆角
    static GraphicsPath Squircle(float x, float y, float w, float h, double n)
    {
        var p = new GraphicsPath();
        var pts = new List<PointF>();
        double cx = x + w / 2.0, cy = y + h / 2.0, a = w / 2.0, b = h / 2.0;
        for (int i = 0; i < 360; i++)
        {
            double t = i * Math.PI / 180.0;
            double c = Math.Cos(t), s = Math.Sin(t);
            double px = cx + a * Math.Sign(c) * Math.Pow(Math.Abs(c), 2.0 / n);
            double py = cy + b * Math.Sign(s) * Math.Pow(Math.Abs(s), 2.0 / n);
            pts.Add(new PointF((float)px, (float)py));
        }
        p.AddPolygon(pts.ToArray());
        return p;
    }

    static GraphicsPath Round(float x, float y, float w, float h, float r)
    {
        var p = new GraphicsPath();
        float d = r * 2;
        p.AddArc(x, y, d, d, 180, 90);
        p.AddArc(x + w - d, y, d, d, 270, 90);
        p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        p.AddArc(x, y + h - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    static void SoftShadow(Graphics g, Func<float, GraphicsPath> shape, int layers, int alpha)
    {
        for (int i = layers; i >= 1; i--)
            using (var path = shape(i))
            using (var br = new SolidBrush(Color.FromArgb(alpha, 0, 0, 0)))
                g.FillPath(br, path);
    }

    static void Dot(Graphics g, float cx, float cy, float r, Color c)
    {
        using (var br = new SolidBrush(c)) g.FillEllipse(br, cx - r, cy - r, r * 2, r * 2);
    }

    public static Bitmap Render(int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);
            float s = size / 256f;
            g.ScaleTransform(s, s);

            // 小尺寸（托盘）去掉留白和投影，图形撑满以保证清晰
            bool small = size <= 32;
            bool tiny = size <= 20;
            float inset = small ? 4 : 24;            // Big Sur 规范约 10% 留白
            float bx = inset, by = small ? inset : inset - 4, bw = 256 - inset * 2, bh = bw;

            if (!small)
                SoftShadow(g, k => Squircle(bx - k * 0.6f, by + 6 + k * 0.5f, bw + k * 1.2f, bh + k * 0.6f, 5), 10, 7);

            // 底板：蓝色渐变
            using (var body = Squircle(bx, by, bw, bh, 5))
            {
                using (var br = new LinearGradientBrush(new PointF(0, by - 2), new PointF(0, by + bh + 2),
                    Color.FromArgb(0x6E, 0xC1, 0xFF), Color.FromArgb(0x2F, 0x5B, 0xF0)))
                    g.FillPath(br, body);

                // 顶部高光
                if (!tiny)
                {
                    var old = g.Clip;
                    g.SetClip(body);
                    // 画刷范围比填充区略大，避免 GDI+ 渐变边缘回绕出现一条亮线
                    using (var hl = new LinearGradientBrush(new PointF(0, by - 2), new PointF(0, by + bh * 0.55f + 4),
                        Color.FromArgb(70, 255, 255, 255), Color.FromArgb(0, 255, 255, 255)))
                        g.FillRectangle(hl, bx, by, bw, bh * 0.55f);
                    g.Clip = old;
                }

                // 细边，浅色背景下也有轮廓
                using (var pen = new Pen(Color.FromArgb(small ? 60 : 40, 10, 30, 90), small ? 4 : 1.5f))
                    g.DrawPath(pen, body);
            }

            // 调度中心的桌面缩略图条（>=24px 都保留，保证小尺寸与大尺寸视觉一致）
            if (!tiny)
            {
                float ty = small ? by + 18 : by + 26;
                float tw = small ? 48 : 38, th = small ? 24 : 22, gap = small ? 12 : 10;
                float tx = 128 - (tw * 3 + gap * 2) / 2;
                for (int i = 0; i < 3; i++)
                {
                    bool active = i == 2;
                    using (var p = Round(tx + i * (tw + gap), ty, tw, th, small ? 6 : 5))
                    using (var br = new SolidBrush(Color.FromArgb(active ? 240 : 95, 255, 255, 255)))
                        g.FillPath(br, p);
                }
            }

            // 主窗口
            float wx, wy, ww, wh, wr, bar;
            if (tiny)       { wx = 30; wy = 44; ww = 196; wh = 168; wr = 24; bar = 50; }
            else if (small) { wx = 34; wy = 70; ww = 188; wh = 152; wr = 20; bar = 44; }
            else            { wx = 56; wy = 90; ww = 144; wh = 112; wr = 14; bar = 26; }

            if (!small)
                SoftShadow(g, k => Round(wx - k * 0.5f, wy + 3 + k * 0.6f, ww + k, wh + k * 0.4f, wr + k * 0.5f), 6, 10);

            using (var win = Round(wx, wy, ww, wh, wr))
            {
                using (var br = new SolidBrush(Color.White)) g.FillPath(br, win);
                var old = g.Clip;
                g.SetClip(win);
                using (var br = new SolidBrush(Color.FromArgb(0xEC, 0xEE, 0xF2))) g.FillRectangle(br, wx, wy, ww, bar);
                g.Clip = old;
            }

            // 交通灯：红 黄 绿
            Color red = Color.FromArgb(0xFF, 0x5F, 0x57), yellow = Color.FromArgb(0xFE, 0xBC, 0x2E),
                  green = Color.FromArgb(0x28, 0xC8, 0x40);
            if (small)
            {
                float r = tiny ? 15 : 13, cy = wy + bar / 2, sp = tiny ? 40 : 36, x0 = wx + 30;
                Dot(g, x0, cy, r, red); Dot(g, x0 + sp, cy, r, yellow); Dot(g, x0 + sp * 2, cy, r, green);
            }
            else
            {
                float r = 6, cy = wy + bar / 2, x0 = wx + 16;
                Dot(g, x0, cy, r, red); Dot(g, x0 + 18, cy, r, yellow); Dot(g, x0 + 36, cy, r, green);
            }

            // 内容区：绿色全屏箭头 ↗↙
            float ccx = wx + ww / 2, ccy = wy + bar + (wh - bar) / 2;
            float L = tiny ? 38 : (small ? 36 : 26);
            float head = tiny ? 22 : (small ? 18 : 13);
            using (var pen = new Pen(green, tiny ? 20 : (small ? 15 : 9)))
            {
                pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; pen.LineJoin = LineJoin.Round;
                if (tiny) { g.DrawLine(pen, ccx - L, ccy + L, ccx + L, ccy - L); g.DrawLines(pen, new[] { new PointF(ccx + L - head, ccy - L), new PointF(ccx + L, ccy - L), new PointF(ccx + L, ccy - L + head) }); g.DrawLines(pen, new[] { new PointF(ccx - L + head, ccy + L), new PointF(ccx - L, ccy + L), new PointF(ccx - L, ccy + L - head) }); } else { g.DrawLine(pen, ccx + 6, ccy - 6, ccx + L, ccy - L);
                    g.DrawLines(pen, new[] { new PointF(ccx + L - head, ccy - L), new PointF(ccx + L, ccy - L), new PointF(ccx + L, ccy - L + head) });
                    g.DrawLine(pen, ccx - 6, ccy + 6, ccx - L, ccy + L);
                    g.DrawLines(pen, new[] { new PointF(ccx - L + head, ccy + L), new PointF(ccx - L, ccy + L), new PointF(ccx - L, ccy + L - head) });
                }
            }
        }
        return bmp;
    }

    static byte[] ToDib(Bitmap bmp)
    {
        int w = bmp.Width, h = bmp.Height;
        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var pixels = new byte[w * h * 4];
        Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
        bmp.UnlockBits(data);

        int maskStride = ((w + 31) / 32) * 4;
        using (var ms = new MemoryStream())
        using (var bw = new BinaryWriter(ms))
        {
            bw.Write(40); bw.Write(w); bw.Write(h * 2); bw.Write((short)1); bw.Write((short)32);
            bw.Write(0); bw.Write(w * h * 4 + maskStride * h); bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0);
            for (int y = h - 1; y >= 0; y--) bw.Write(pixels, y * w * 4, w * 4);   // 自下而上 BGRA
            bw.Write(new byte[maskStride * h]);                                      // AND 掩码（全 0，靠 alpha）
            return ms.ToArray();
        }
    }

    public static void WriteIco(string path, int[] sizes)
    {
        var images = new List<byte[]>();
        foreach (var sz in sizes)
        {
            using (var bmp = Render(sz))
            {
                if (sz >= 256)
                {
                    using (var ms = new MemoryStream()) { bmp.Save(ms, ImageFormat.Png); images.Add(ms.ToArray()); }
                }
                else images.Add(ToDib(bmp));
            }
        }

        using (var fs = File.Create(path))
        using (var bw = new BinaryWriter(fs))
        {
            bw.Write((short)0); bw.Write((short)1); bw.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                byte d = (byte)(sizes[i] >= 256 ? 0 : sizes[i]);
                bw.Write(d); bw.Write(d); bw.Write((byte)0); bw.Write((byte)0);
                bw.Write((short)1); bw.Write((short)32);
                bw.Write(images[i].Length); bw.Write(offset);
                offset += images[i].Length;
            }
            foreach (var img in images) bw.Write(img);
        }
    }

    public static void SavePreview(string path)
    {
        int[] sizes = { 256, 64, 48, 32, 24, 16 };
        int w = 0; foreach (var s in sizes) w += s + 24;
        using (var canvas = new Bitmap(w + 24, (256 + 48) * 2))
        using (var g = Graphics.FromImage(canvas))
        {
            // 上：浅色背景；下：深色背景（模拟深色任务栏）
            g.Clear(Color.FromArgb(245, 246, 250));
            using (var dark = new SolidBrush(Color.FromArgb(32, 32, 36))) g.FillRectangle(dark, 0, 256 + 48, canvas.Width, 256 + 48);
            for (int row = 0; row < 2; row++)
            {
                int x = 24, oy = row * (256 + 48);
                foreach (var s in sizes)
                {
                    using (var b = Render(s)) g.DrawImage(b, x, oy + 24 + (256 - s) / 2, s, s);
                    x += s + 24;
                }
            }
            canvas.Save(path, ImageFormat.Png);
        }
    }

    public static void SaveSingle(string path, int size)
    {
        using (var b = Render(size)) b.Save(path, ImageFormat.Png);
    }
}
"@

[IconMaker]::WriteIco($icoPath, [int[]](16, 20, 24, 32, 40, 48, 64, 256))
Write-Host "已生成 $icoPath ($((Get-Item $icoPath).Length) bytes)"

if ($PreviewDir) {
    New-Item -ItemType Directory -Force $PreviewDir | Out-Null
    [IconMaker]::SavePreview((Join-Path $PreviewDir "icon-preview-mac.png"))
    [IconMaker]::SaveSingle((Join-Path $PreviewDir "icon-256-mac.png"), 256)
    Write-Host "预览已输出到 $PreviewDir"
}
