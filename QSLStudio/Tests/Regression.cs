using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace QslStudio
{
    internal static class Regression
    {
        private static void Check(bool ok,string name)
        {
            if (!ok) throw new InvalidDataException(name);
            Console.WriteLine("PASS " + name);
        }
        // This writer emits one direct-length zlib stream per page.
        private static string PageCommands(string file)
        {
            byte[] bytes = File.ReadAllBytes(file);
            string pdf = Encoding.ASCII.GetString(bytes);
            var commands = new StringBuilder();
            foreach (Match page in Regex.Matches(pdf, @"/Contents (\d+) 0 R"))
            {
                string id = page.Groups[1].Value;
                Match stream = Regex.Match(pdf, @"\n" + id + @" 0 obj\n<< /Filter /FlateDecode /Length (\d+) >>\nstream\n");
                if (!stream.Success) throw new InvalidDataException("Missing compressed page " + id);
                int length = int.Parse(stream.Groups[1].Value);
                // Framework 4.0 DeflateStream expects raw DEFLATE without zlib header or Adler-32.
                using (var input = new MemoryStream(bytes, stream.Index + stream.Length + 2, length - 6))
                using (var def = new DeflateStream(input, CompressionMode.Decompress))
                using (var reader = new StreamReader(def, Encoding.ASCII))
                    commands.AppendLine(reader.ReadToEnd());
            }
            return commands.ToString();
        }

        [STAThread]
        public static int Main()
        {
            string root=Path.Combine(Path.GetTempPath(),"qsl-test-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try {
                var storage = new UserStorage(Path.Combine(root,"test.xml"),new StorageLocations(root,root),root);
                Check(storage.ReadAppearance()==Appearance.System,"default system appearance");
                var sample=Templates.Create(Templates.Keys[0]);
                string print=Path.Combine(root,"color.pdf");
                Ui.ApplyAppearance(Appearance.Light);
                CardOutput.SavePdf(sample,new[]{0,1},print);
                byte[] baseline=File.ReadAllBytes(print);
                foreach(Appearance mode in new[]{Appearance.Dark,Appearance.Light,Appearance.System}) {
                    storage.SaveAppearance(mode);
                    var reopened = new UserStorage(Path.Combine(root,"test.xml"),new StorageLocations(root,root),root);
                    Ui.ApplyAppearance(reopened.ReadAppearance());
                    Check(Ui.Mode==mode && (mode==Appearance.System || Ui.Dark==(mode==Appearance.Dark)), "appearance "+mode);
                    CardOutput.SavePdf(sample,new[]{0,1},print);
                    if(!System.Linq.Enumerable.SequenceEqual(baseline,File.ReadAllBytes(print))) throw new Exception("PDF changed with theme");
                }
                Check(true,"PDF theme independence");
                string file=Path.Combine(root,"log.adi");
                foreach (Encoding enc in new Encoding[]{new UTF8Encoding(false), Encoding.GetEncoding(936)}) {
                    foreach(int len in new[]{2,enc.GetByteCount("通联")}) {
                        File.WriteAllText(file,"<CALL:bad>broken<EOR><CALL:5>TEST1<BAND:3>20m<QSL_SENT:1>y<QSL_RCVD:1>N<QSLMSG_INTL:"+len+">通联<EOR>",enc);
                        var log=AdifLog.Read(file);
                        Qso q=log.Records[0];
                        Check(log.Skipped==1 && q.Note=="通联" && q.QslSent=="Y" && q.QslReceived=="N",enc.WebName+" length "+len);
                        foreach(string key in Templates.Keys) {
                            var design=Templates.Create(key);
                            q.Apply(design);
                            if(design.Value("mhz")!="20m") throw new InvalidDataException(key);
                        }
                    }
                }
                File.WriteAllText(file,"<CALL:5>TEST1<QSLMSG:11>José Müller<EOR>",Encoding.GetEncoding(1252));
                var western=AdifLog.Read(file);
                Check(western.Records.Count==1 && western.Records[0].Note=="José Müller","Windows-1252 ADIF accents");
                var p=Templates.Create(Templates.Keys[0]);
                p.Values["other"]="TEST1";
                file=Path.Combine(root,"test.qslcard");
                Files.Save(p,file);
                Project copy=Files.Open(file);
                Check(copy.Value("other")=="TEST1" && copy.Layers.Count==p.Layers.Count && copy.Width==p.Width,"project round trip");
                file=Path.Combine(root,"print.pdf");
                CardOutput.SavePdf(copy,new[]{0,1},file,3,true,true);
                string pdf=Encoding.ASCII.GetString(File.ReadAllBytes(file));
                string commands=PageCommands(file);
                Check(commands.Contains(" c ") && commands.Contains(" l ") && commands.Contains(" re ") && commands.Contains("0 0 0 1 K") &&
                    pdf.Contains("/TrimBox [22.677165") && pdf.Contains("/BleedBox [14.173228") &&
                    commands.Contains("0.8 w") && !pdf.Contains("/Subtype /Image"),"PDF paths, bleed, marks, black");
                CardOutput.SaveOverprint(copy,1,PointF.Empty,file);
                pdf=Encoding.ASCII.GetString(File.ReadAllBytes(file));
                Check(!pdf.Contains("/Mask") && !pdf.Contains("/Image") && PageCommands(file).Contains("f* Q"),"overprint outlines");
                var colors=Templates.Create("blank");
                colors.Layers.Add(new Layer { Kind=LayerKind.Text, Text="Blue", Color=Color.FromArgb(0,0,85) });
                colors.Layers.Add(new Layer { Kind=LayerKind.Text, Text="Black", Color=Color.Black, Y=100 });
                CardOutput.SavePdf(colors,new[]{0},file,0,false,true);
                commands=PageCommands(file);
                Check(commands.Contains("0 0 0.333333 rg ") && Regex.Matches(commands,"0 0 0 1 k ").Count==1,
                    "pure black preserves dark blue text");
                var text=new StringWriter();
                new PcbGerber(text,"Profile,NP").Outline(140,90,0,0);
                var points=Regex.Matches(text.ToString(),@"X(-?\d+)Y(-?\d+)D0[12]");
                int maxX=0,maxY=0;
                foreach(Match point in points) {
                    int x=int.Parse(point.Groups[1].Value),y=int.Parse(point.Groups[2].Value);
                    if(x<0 || y<0) throw new InvalidDataException("negative Gerber coordinate");
                    maxX=Math.Max(maxX,x); maxY=Math.Max(maxY,y);
                }
                Check(points.Count==5 && maxX==140000000 && maxY==90000000,"Gerber limits");
                using(var bytes=new MemoryStream())
                using(var bitmap=new Bitmap(1400,80))
                using(var owners=new ArtOwners()) {
                    bitmap.Save(bytes,ImageFormat.Png);
                    var image=new Art(bytes.ToArray());
                    using(var badge=CallsignBadge.MakeRound(image))
                        Check(badge.Bitmap.GetPixel(0,0).A==0 && badge.Bytes[0]==137,"badge transparency");
                    var layer=new Layer { Kind=LayerKind.Picture,Image=image,W=300,H=40 };
                    p.Layers.Add(layer);
                    owners.Sync(p,new List<Project>{p.Copy()});
                    Check(image.References==2 && image.Preview.Width==1280,"shared preview");
                    CardOutput.SavePdf(p,new[]{0},file);
                    Check(Encoding.ASCII.GetString(File.ReadAllBytes(file)).Contains("/SMask"),"picture alpha");
                    owners.Sync(p);
                    p.Layers.Remove(layer);
                    owners.Sync(p);
                    Check(image.Released && image.References==0,"last reference release");
                }
                foreach(string key in Templates.Keys) {
                    var design=Templates.Create(key);
                    CardOutput.SavePdf(design,new[]{0,1},file,2,true,false);
                    string pages=Encoding.ASCII.GetString(File.ReadAllBytes(file));
                    if(!pages.Contains("/Count 2") || !pages.Contains("/TrimBox [19.84252")) throw new InvalidDataException(key);
                }
                Check(true,"all template pairs");
                return 0;
            } catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
            finally { Directory.Delete(root,true); }
        }
    }
}
