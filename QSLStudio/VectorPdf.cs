using System.Drawing.Drawing2D;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace QslStudio
{
    internal sealed class VectorPdf
    {
        [ThreadStatic] private static VectorPdf current;
        private Graphics target;
        internal static VectorPdf For(Graphics g) { return current != null && current.target == g ? current : null; }
        private Stream stream;
        private readonly List<long> offsets = new List<long> {0,0,0};
        private readonly StringBuilder content = new StringBuilder(), resources = new StringBuilder();
        private int width, height, bleed;
        private bool black;
        private readonly Dictionary<byte,int> opacity = new Dictionary<byte,int>();
        private static string N(double n) { return n.ToString("0.######", Files.Inv); }
        private static string V(params float[] values) { return string.Join(" ", Array.ConvertAll(values, v => N(v))); }
        private void Raw(string s) { var b=Encoding.ASCII.GetBytes(s); stream.Write(b,0,b.Length); }
        private void Obj(int id,string body,byte[] bytes=null)
        {
            if (id == offsets.Count) offsets.Add(0);
            offsets[id]=stream.Position;
            Raw(id+" 0 obj\n<< "+body);
            if (bytes != null) {
                Raw(" /Length "+bytes.Length+" >>\nstream\n");
                stream.Write(bytes,0,bytes.Length); Raw("\nendstream");
            } else Raw(" >>");
            Raw("\nendobj\n");
        }
        internal static void Write(string file,int w,int h,int count,int mm,bool marks,bool pure,Action<Graphics,int> paint)
        {
            Files.Atomic(file, delegate(Stream output) {
                using (var bitmap=new Bitmap(1,1))
                using (var g=Graphics.FromImage(bitmap)) {
                    var pdf=new VectorPdf {stream=output,target=g,width=w,height=h,bleed=mm*10,black=pure};
                    var previous=current;
                    try { current=pdf; pdf.Pages(count,marks,paint); }
                    finally { current=previous; }
                }
            });
        }
        private void Pages(int count,bool marks,Action<Graphics,int> paint)
        {
            Raw("%PDF-1.4\n");
            Obj(1,"/Type /Catalog /Pages 2 0 R");
            var kids=new StringBuilder();
            int pad=bleed+(marks?50:0);
            double s=72.0/254;
            Func<int,string> box = d => "["+N(d*s)+" "+N(d*s)+" "+N((width+2*pad-d)*s)+" "+N((height+2*pad-d)*s)+"]";
            for (int i=0;i<count;i++) {
                resources.Length=content.Length=0;
                opacity.Clear();
                content.Append("q "+N(s)+" 0 0 "+N(-s)+" "+N(pad*s)+" "+N((height+pad)*s)+" cm\n");
                if (marks) {
                    content.Append("0 0 0 1 K 0.8 w\n");
                    foreach(int x in new[]{0,width}) foreach(int y in new[]{0,height}) {
                        int dx=x==0?-1:1, dy=y==0?-1:1;
                        content.Append(V(x+dx*(bleed+7),y)+" m "+V(x+dx*(pad-5),y)+" l S\n");
                        content.Append(V(x,y+dy*(bleed+7))+" m "+V(x,y+dy*(pad-5))+" l S\n");
                    }
                }
                content.Append(V(-bleed,-bleed,width+2*bleed,height+2*bleed)+" re W n\n");
                paint(target,i);
                content.Append("Q\n");
                int id=offsets.Count;
                Obj(id,"/Filter /FlateDecode",Zlib(write => write(Encoding.ASCII.GetBytes(content.ToString()))));
                var states = new StringBuilder();
                foreach (var state in opacity) states.Append("/A"+state.Key+" "+state.Value+" 0 R ");
                Obj(id+1,"/Type /Page /Parent 2 0 R /MediaBox "+box(0)+" /TrimBox "+box(pad)+" /BleedBox "+box(pad-bleed)+" /Resources << /ExtGState << "+states+" >> /XObject << "+resources+" >> >> /Contents "+id+" 0 R");
                kids.Append((id+1)+" 0 R ");
            }
            Obj(2,"/Type /Pages /Kids ["+kids+"] /Count "+count);
            long start=stream.Position;
            Raw("xref\n0 "+offsets.Count+"\n0000000000 65535 f \n");
            for(int i=1;i<offsets.Count;i++) Raw(offsets[i].ToString("D10",Files.Inv)+" 00000 n \n");
            Raw("trailer\n<< /Size "+offsets.Count+" /Root 1 0 R >>\nstartxref\n"+start+"\n%%EOF\n");
        }
        private void Begin()
        {
            using(var matrix=target.Transform) content.Append("q "+V(matrix.Elements)+" cm\n");
        }
        internal void Picture(Layer source, Action<Graphics,Layer> draw)
        {
            Layer l=source.Copy();
            if (source.X <= 0) { l.X -= bleed; l.W += bleed; }
            if (source.Y <= 0) { l.Y -= bleed; l.H += bleed; }
            if (source.X + source.W >= width) l.W += bleed;
            if (source.Y + source.H >= height) l.H += bleed;
            var b=l.PictureBounds(l.PictureSource);
            float factor=Math.Min(300f/254,4096f/Math.Max(b.Width,b.Height));
            using (var image=new Bitmap(Math.Max(1,(int)Math.Ceiling(b.Width*factor)),Math.Max(1,(int)Math.Ceiling(b.Height*factor)))) {
                using(var g=Graphics.FromImage(image)) {
                    g.ScaleTransform(image.Width/b.Width,image.Height/b.Height); g.TranslateTransform(-b.X,-b.Y);
                    g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode=System.Drawing.Drawing2D.PixelOffsetMode.Half;
                    draw(g,l);
                }
                int id=offsets.Count;
                string dict="/Type /XObject /Subtype /Image /Width "+image.Width+" /Height "+image.Height+" /BitsPerComponent 8 /Filter /FlateDecode /ColorSpace ";
                Obj(id,dict+"/DeviceGray",Zlib(image,true));
                Obj(id+1,dict+"/DeviceRGB /SMask "+id+" 0 R",Zlib(image,false));
                resources.Append("/I"+id+" "+(id+1)+" 0 R ");
                Begin(); content.Append(V(b.Width,0,0,-b.Height,b.X,b.Bottom)+" cm /I"+id+" Do Q\n");
            }
        }
        internal void Shape(Pen pen, Brush brush, System.Drawing.Drawing2D.GraphicsPath path, RectangleF? rect, RectangleF? clip)
        {
            Begin();
            bool stroke=pen!=null;
            Color color=stroke?pen.Color:((SolidBrush)brush).Color;
            if (color.A < 255) {
                if (!opacity.ContainsKey(color.A)) {
                    opacity.Add(color.A,offsets.Count);
                    string a=N(color.A/255d);
                    Obj(offsets.Count,"/Type /ExtGState /CA "+a+" /ca "+a);
                }
                content.Append("/A"+color.A+" gs ");
            }
            int max = Math.Max(color.R, Math.Max(color.G, color.B));
            int min = Math.Min(color.R, Math.Min(color.G, color.B));
            if (black && (stroke || clip.HasValue) && max < 96 && max - min <= 16)
                content.Append(stroke?"0 0 0 1 K ":"0 0 0 1 k ");
            else content.Append(V(color.R/255f,color.G/255f,color.B/255f)+(stroke?" RG ":" rg "));
            if(stroke) content.Append(N(pen.Width)+" w 1 J 1 j ");
            if(clip.HasValue) { var b=clip.Value; content.Append(V(b.X,b.Y,b.Width,b.Height)+" re W n "); }
            if(rect.HasValue) {
                var b=rect.Value;
                if(!stroke && b.X==0 && b.Y==0 && b.Width==width && b.Height==height) b.Inflate(bleed,bleed);
                content.Append(V(b.X,b.Y,b.Width,b.Height)+" re ");
            } else if(path.PointCount>0) {
                var points=path.PathPoints; var types=path.PathTypes;
                for(int i=0;i<points.Length;i++) {
                    int kind=types[i]&7;
                    if (kind == 3 && i + 2 < points.Length) {
                        content.Append(V(points[i].X,points[i].Y,points[i+1].X,points[i+1].Y,points[i+2].X,points[i+2].Y)+" c ");
                        i+=2;
                    } else content.Append(V(points[i].X,points[i].Y)+(kind==0?" m ":" l "));
                    if((types[i]&128)!=0) content.Append("h ");
                }
            }
            content.Append(stroke?"S Q\n":"f* Q\n");
        }
        private static byte[] Zlib(Bitmap b, bool alpha)
        {
            return Zlib(write =>
            {
                var data = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    var row = new byte[b.Width * (alpha ? 1 : 3)];
                    var pixels = new byte[b.Width * 4];
                    for (int y = 0; y < b.Height; y++)
                    {
                        Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), pixels, 0, pixels.Length);
                        for (int x = 0, j = 0; x < pixels.Length; x += 4)
                        {
                            if (alpha) row[j++] = pixels[x+3];
                            else { row[j++] = pixels[x+2]; row[j++] = pixels[x+1]; row[j++] = pixels[x]; }
                        }
                        write(row);
                    }
                }
                finally { b.UnlockBits(data); }
            });
        }

        private static byte[] Zlib(Action<Action<byte[]>> produce)
        {
            using (var output = new MemoryStream())
            {
                output.WriteByte(0x78); output.WriteByte(0x9c);
                uint a = 1, d = 0;
                using (var def = new DeflateStream(output, CompressionMode.Compress, true))
                {
                    produce(chunk =>
                    {
                        foreach (byte v in chunk) { a = (a + v) % 65521u; d = (d + a) % 65521u; }
                        def.Write(chunk, 0, chunk.Length);
                    });
                }
                output.WriteByte((byte)(d >> 8)); output.WriteByte((byte)d);
                output.WriteByte((byte)(a >> 8)); output.WriteByte((byte)a);
                return output.ToArray();
            }
        }
    }
    internal static class PrintGeometry
    {
        internal static void PlotDrawLine(this Graphics g, Pen ink, float x, float y, float u, float v)
        {
            var pdf=VectorPdf.For(g);
            if(pdf==null) { g.DrawLine(ink,x,y,u,v); return; }
            using(var path=new GraphicsPath()) { path.AddLine(x,y,u,v); pdf.Shape(ink,null,path,null,null); }
        }
        internal static void PlotDrawLines(this Graphics g, Pen ink, PointF[] pts)
        {
            var pdf=VectorPdf.For(g);
            if(pdf==null) { g.DrawLines(ink,pts); return; }
            using(var path=new GraphicsPath()) { path.AddLines(pts); pdf.Shape(ink,null,path,null,null); }
        }
        internal static void PlotDrawPolygon(this Graphics g, Pen ink, PointF[] pts)
        {
            var pdf=VectorPdf.For(g);
            if(pdf==null) { g.DrawPolygon(ink,pts); return; }
            using(var path=new GraphicsPath()) { path.AddPolygon(pts); pdf.Shape(ink,null,path,null,null); }
        }
        internal static void PlotDrawArc(this Graphics g, Pen ink, float x, float y, float w, float h, float a, float b)
        {
            var pdf=VectorPdf.For(g);
            if(pdf==null) { g.DrawArc(ink,x,y,w,h,a,b); return; }
            using(var path=new GraphicsPath()) { path.AddArc(x,y,w,h,a,b); pdf.Shape(ink,null,path,null,null); }
        }
        internal static void PlotDrawEllipse(this Graphics g, Pen ink, RectangleF r)
        {
            var pdf=VectorPdf.For(g);
            if(pdf==null) { g.DrawEllipse(ink,r); return; }
            using(var path=new GraphicsPath()) { path.AddEllipse(r); pdf.Shape(ink,null,path,null,null); }
        }
        internal static void PlotDrawEllipse(this Graphics g, Pen ink, float x, float y, float w, float h)
        {
            var pdf=VectorPdf.For(g);
            if(pdf==null) { g.DrawEllipse(ink,x,y,w,h); return; }
            using(var path=new GraphicsPath()) { path.AddEllipse(x,y,w,h); pdf.Shape(ink,null,path,null,null); }
        }
        internal static void PlotFillEllipse(this Graphics g, Brush ink, float x, float y, float w, float h)
        {
            var pdf=VectorPdf.For(g);
            if(pdf==null) { g.FillEllipse(ink,x,y,w,h); return; }
            using(var path=new GraphicsPath()) { path.AddEllipse(x,y,w,h); pdf.Shape(null,ink,path,null,null); }
        }
        internal static void PlotDrawRectangle(this Graphics g, Pen ink, float x, float y, float w, float h)
        {
            var pdf=VectorPdf.For(g);
            if(pdf==null) { g.DrawRectangle(ink,x,y,w,h); return; }
            pdf.Shape(ink,null,null,new RectangleF(x,y,w,h),null);
        }
        internal static void PlotFillRectangle(this Graphics g, Brush ink, float x, float y, float w, float h)
        {
            var pdf=VectorPdf.For(g);
            if(pdf==null) { g.FillRectangle(ink,x,y,w,h); return; }
            pdf.Shape(null,ink,null,new RectangleF(x,y,w,h),null);
        }
        internal static void PlotFillRectangle(this Graphics g, Brush ink, RectangleF r)
        {
            var pdf=VectorPdf.For(g);
            if(pdf==null) { g.FillRectangle(ink,r); return; }
            pdf.Shape(null,ink,null,r,null);
        }
        internal static void PlotDrawPath(this Graphics g, Pen ink, GraphicsPath path)
        {
            var pdf=VectorPdf.For(g);
            if(pdf==null) { g.DrawPath(ink,path); return; }
            pdf.Shape(ink,null,path,null,null);
        }
        internal static void PlotDrawString(this Graphics g,string value,Font font,Brush ink,RectangleF box,StringFormat format)
        {
            var pdf=VectorPdf.For(g);
            if(pdf==null) { g.DrawString(value,font,ink,box,format); return; }
            using(var path=new GraphicsPath())
            using(var family=font.FontFamily) {
                path.AddString(value,family,(int)font.Style,font.Size,box,format);
                pdf.Shape(null,ink,path,null,box);
            }
        }
    }
}
