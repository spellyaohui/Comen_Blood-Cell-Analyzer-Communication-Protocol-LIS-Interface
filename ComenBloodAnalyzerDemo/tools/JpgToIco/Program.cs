using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

class Program
{
    static int Main(string[] args)
    {
        if (args.Length < 2)
        {
            Console.Error.WriteLine("Usage: JpgToIco <src.jpg> <dst.ico>");
            return 1;
        }

        string src = args[0];
        string dst = args[1];
        int[] sizes = new int[] { 16, 32, 48, 64, 128, 256 };

        using (Image img = Image.FromFile(src))
        {
            List<byte[]> pngs = new List<byte[]>();
            List<int> sz = new List<int>();
            foreach (int size in sizes)
            {
                using (Bitmap bmp = MakeSquare(img, size))
                using (MemoryStream ms = new MemoryStream())
                {
                    bmp.Save(ms, ImageFormat.Png);
                    pngs.Add(ms.ToArray());
                    sz.Add(size);
                }
            }

            using (FileStream fs = File.Create(dst))
            using (BinaryWriter bw = new BinaryWriter(fs))
            {
                bw.Write((ushort)0);
                bw.Write((ushort)1);
                bw.Write((ushort)pngs.Count);

                int offset = 6 + 16 * pngs.Count;
                for (int i = 0; i < pngs.Count; i++)
                {
                    byte dim = sz[i] >= 256 ? (byte)0 : (byte)sz[i];
                    bw.Write(dim);
                    bw.Write(dim);
                    bw.Write((byte)0);
                    bw.Write((byte)0);
                    bw.Write((ushort)1);
                    bw.Write((ushort)32);
                    bw.Write(pngs[i].Length);
                    bw.Write(offset);
                    offset += pngs[i].Length;
                }
                for (int i = 0; i < pngs.Count; i++)
                    bw.Write(pngs[i]);
            }
        }

        Console.WriteLine("OK " + dst + " (" + new FileInfo(dst).Length + " bytes)");
        return 0;
    }

    static Bitmap MakeSquare(Image src, int size)
    {
        Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            float scale = Math.Min((float)size / src.Width, (float)size / src.Height);
            int w = (int)Math.Round(src.Width * scale);
            int h = (int)Math.Round(src.Height * scale);
            int x = (size - w) / 2;
            int y = (size - h) / 2;
            g.DrawImage(src, x, y, w, h);
        }
        return bmp;
    }
}
