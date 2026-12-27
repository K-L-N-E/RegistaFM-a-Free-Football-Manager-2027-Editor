#!/usr/bin/env powershell
<#
.SYNOPSIS
    Remove the white background from the source icon, then build a
    multi-resolution .ico and a 256x256 PNG for the WPF/Avalonia app.
#>

param(
    [string]$Src = (Join-Path (Split-Path $PSScriptRoot) "src\SquadEditor.App\Assets\icon-source.png"),
    [string]$AssetsDir = (Join-Path (Split-Path $PSScriptRoot) "src\SquadEditor.App\Assets"),
    [string]$WebsiteAssetsDir = (Join-Path (Split-Path $PSScriptRoot) "website\assets")
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

$code = @'
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

public static class IconTool
{
    static double Luma(int r, int g, int b) { return 0.299 * r + 0.587 * g + 0.114 * b; }

    static byte Clamp(double v) { return (byte)(v < 0 ? 0 : (v > 255 ? 255 : Math.Round(v))); }

    // Remove white background connected to the border.
    // Returns BGRA pixels (w*h*4).
    static byte[] RemoveWhiteBackground(byte[] px, int w, int h)
    {
        int n = w * h;
        bool[] bg = new bool[n];
        Stack<int> stack = new Stack<int>();
        double[] luma = new double[n];

        for (int i = 0; i < n; i++)
        {
            int o = i * 4;
            double l = Luma(px[o + 2], px[o + 1], px[o]);
            luma[i] = l;
        }

        const double Cut = 55.0; // light pixels reachable from the border enter the background

        Action<int> push = null;
        push = (i) =>
        {
            if (!bg[i] && luma[i] >= Cut) { bg[i] = true; stack.Push(i); }
        };

        for (int x = 0; x < w; x++) { push(x); push((h - 1) * w + x); }
        for (int y = 0; y < h; y++) { push(y * w); push(y * w + w - 1); }

        while (stack.Count > 0)
        {
            int i = stack.Pop();
            int x = i % w, y = i / w;
            if (x > 0) push(i - 1);
            if (x < w - 1) push(i + 1);
            if (y > 0) push(i - w);
            if (y < h - 1) push(i + w);
        }

        // Unmix white (255) from the foreground (dark navy ~ luma 25) for background pixels.
        const double Lfg = 25.0;
        for (int i = 0; i < n; i++)
        {
            if (!bg[i]) continue;
            int o = i * 4;
            double a = (255.0 - luma[i]) / (255.0 - Lfg);
            if (a < 0) a = 0;
            if (a > 1) a = 1;
            if (a < 0.03)
            {
                px[o] = 0; px[o + 1] = 0; px[o + 2] = 0; px[o + 3] = 0;
            }
            else
            {
                double inv = (1.0 - a) * 255.0;
                px[o] = Clamp((px[o] - inv) / a);         // B
                px[o + 1] = Clamp((px[o + 1] - inv) / a); // G
                px[o + 2] = Clamp((px[o + 2] - inv) / a); // R
                px[o + 3] = Clamp(a * 255.0);
            }
        }

        // Smooth the 2px ring that touches the removed background.
        bool[] front = (bool[])bg.Clone();
        for (int pass = 0; pass < 2; pass++)
        {
            bool[] next = (bool[])front.Clone();
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    if (bg[i]) continue;
                    bool near = false;
                    for (int dy = -1; dy <= 1 && !near; dy++)
                    {
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx, ny = y + dy;
                            if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                            if (front[ny * w + nx]) { near = true; break; }
                        }
                    }
                    if (!near) continue;
                    next[i] = true;
                    int o = i * 4;
                    double a = (255.0 - luma[i]) / (255.0 - Lfg);
                    if (a <= 0.01 || a >= 0.99) continue;
                    double inv = (1.0 - a) * 255.0;
                    px[o] = Clamp((px[o] - inv) / a);
                    px[o + 1] = Clamp((px[o + 1] - inv) / a);
                    px[o + 2] = Clamp((px[o + 2] - inv) / a);
                    px[o + 3] = Clamp(a * 255.0);
                }
            }
            front = next;
        }

        return px;
    }

    // Box filter downscale using premultiplied alpha.
    static byte[] Resize(byte[] src, int sw, int sh, int dw, int dh)
    {
        byte[] dst = new byte[dw * dh * 4];
        for (int oy = 0; oy < dh; oy++)
        {
            int y0 = (int)(oy * (double)sh / dh);
            int y1 = (int)Math.Ceiling((oy + 1) * (double)sh / dh);
            if (y1 <= y0) y1 = y0 + 1;
            if (y1 > sh) y1 = sh;
            for (int ox = 0; ox < dw; ox++)
            {
                int x0 = (int)(ox * (double)sw / dw);
                int x1 = (int)Math.Ceiling((ox + 1) * (double)sw / dw);
                if (x1 <= x0) x1 = x0 + 1;
                if (x1 > sw) x1 = sw;

                double sb = 0, sg = 0, sr = 0, sa = 0;
                int cnt = 0;
                for (int y = y0; y < y1; y++)
                {
                    int row = y * sw * 4;
                    for (int x = x0; x < x1; x++)
                    {
                        int o = row + x * 4;
                        double a = src[o + 3] / 255.0;
                        sb += src[o] * a;
                        sg += src[o + 1] * a;
                        sr += src[o + 2] * a;
                        sa += a;
                        cnt++;
                    }
                }
                int d = (oy * dw + ox) * 4;
                if (sa <= 0.0 || cnt == 0)
                {
                    dst[d] = 0; dst[d + 1] = 0; dst[d + 2] = 0; dst[d + 3] = 0;
                }
                else
                {
                    dst[d] = Clamp(sb / sa);
                    dst[d + 1] = Clamp(sg / sa);
                    dst[d + 2] = Clamp(sr / sa);
                    dst[d + 3] = Clamp(sa / cnt * 255.0);
                }
            }
        }
        return dst;
    }

    static byte[] EncodePng(byte[] bgra, int w, int h)
    {
        using (Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb))
        {
            BitmapData data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            System.Runtime.InteropServices.Marshal.Copy(bgra, 0, data.Scan0, bgra.Length);
            bmp.UnlockBits(data);
            using (MemoryStream ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                return ms.ToArray();
            }
        }
    }

    static void WriteInt32(Stream s, int v)
    {
        s.WriteByte((byte)(v & 0xFF));
        s.WriteByte((byte)((v >> 8) & 0xFF));
        s.WriteByte((byte)((v >> 16) & 0xFF));
        s.WriteByte((byte)((v >> 24) & 0xFF));
    }

    public static string Process(string srcPath, string assetsDir)
    {
        int[] sizes = new int[] { 16, 32, 48, 64, 128, 256 };

        byte[] px;
        int w, h;
        using (Bitmap loaded = new Bitmap(srcPath))
        {
            w = loaded.Width;
            h = loaded.Height;
            using (Bitmap conv = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(conv))
                {
                    g.DrawImage(loaded, 0, 0, w, h);
                }
                BitmapData data = conv.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                px = new byte[w * h * 4];
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0, px, 0, px.Length);
                conv.UnlockBits(data);
            }
        }

        px = RemoveWhiteBackground(px, w, h);

        Directory.CreateDirectory(assetsDir);

        // Build ICO with PNG frames.
        List<byte[]> frames = new List<byte[]>();
        foreach (int s in sizes)
        {
            byte[] resized = Resize(px, w, h, s, s);
            frames.Add(EncodePng(resized, s, s));
        }

        string icoPath = Path.Combine(assetsDir, "app.ico");
        using (FileStream fs = File.Create(icoPath))
        {
            fs.WriteByte(0); fs.WriteByte(0);
            fs.WriteByte(1); fs.WriteByte(0);
            fs.WriteByte((byte)frames.Count); fs.WriteByte(0);

            int offset = 6 + frames.Count * 16;
            for (int i = 0; i < frames.Count; i++)
            {
                int s = sizes[i];
                fs.WriteByte((byte)(s == 256 ? 0 : s));
                fs.WriteByte((byte)(s == 256 ? 0 : s));
                fs.WriteByte(0);
                fs.WriteByte(0);
                fs.WriteByte(1); fs.WriteByte(0);
                fs.WriteByte(32); fs.WriteByte(0);
                WriteInt32(fs, frames[i].Length);
                WriteInt32(fs, offset);
                offset += frames[i].Length;
            }
            foreach (byte[] f in frames) fs.Write(f, 0, f.Length);
        }

        // PNG 256x256 for UI.
        string pngPath = Path.Combine(assetsDir, "logo.png");
        File.WriteAllBytes(pngPath, frames[frames.Count - 1]);

        // Also keep full-resolution transparent PNG as reference next to the source.
        string fullPath = Path.Combine(assetsDir, "icon-clean.png");
        File.WriteAllBytes(fullPath, EncodePng(px, w, h));

        return icoPath + "|" + pngPath + "|" + fullPath;
    }
}
'@

Add-Type -TypeDefinition $code -ReferencedAssemblies System.Drawing

$res = [IconTool]::Process($Src, $AssetsDir)
$parts = $res.Split("|")
Write-Host "Saved ICO: $($parts[0]) (sizes: 16, 32, 48, 64, 128, 256)"
Write-Host "Saved PNG: $($parts[1]) (256x256)"
Write-Host "Saved PNG: $($parts[2]) (full resolution, transparent)"

if (Test-Path $WebsiteAssetsDir) {
    Copy-Item $parts[0] (Join-Path $WebsiteAssetsDir "app.ico") -Force
    Copy-Item $parts[1] (Join-Path $WebsiteAssetsDir "logo.png") -Force
    Write-Host "Updated website assets: $WebsiteAssetsDir"
}

Write-Host "Done! Rebuild the project to pick up the new assets."
