using System.Drawing.Printing;
using System;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace QslStudio
{
    internal sealed class CardSizeDialog : StudioDialog
    {
        private readonly StudioNumber width, height;
        private readonly Label pixels;
        internal int PageWidth { get { return (int)(width.Value * 10); } }
        internal int PageHeight { get { return (int)(height.Value * 10); } }

        internal CardSizeDialog(Project card) : base("卡片尺寸", 432, 298)
        {
            LabelAt(this, "卡片尺寸", 20, 14, 390, 38, 20, true, Ui.Ink);
            ButtonAt(this, "横版 140 × 90", "", 20, 66, 125, 33, () => SetSize(1400, 900)).Border = true;
            ButtonAt(this, "竖版 90 × 140", "", 153, 66, 125, 33, () => SetSize(900, 1400)).Border = true;
            ButtonAt(this, "钱包卡 85.6 × 54", "", 286, 66, 126, 33, () => SetSize(856, 540)).Border = true;
            LabelAt(this, "宽度（mm）", 21, 112, 183, 22, 12, true, Ui.Ink);
            LabelAt(this, "高度（mm）", 222, 112, 183, 22, 12, true, Ui.Ink);
            width = Dimension("卡片宽度（mm）", 20);
            height = Dimension("卡片高度（mm）", 221);
            pixels = LabelAt(this, "", 21, 179, 390, 25, 12, false, Ui.Quiet);
            LabelAt(this, "宽、高均为 10 至 420 mm。正反面使用相同尺寸。", 21, 211, 390, 24, 12, false, Ui.Quiet);
            width.ValueChanged += (sender, e) => UpdatePixels();
            height.ValueChanged += (sender, e) => UpdatePixels();
            SetSize(card.Width, card.Height);
            var cancel = ButtonAt(this, "取消", "", 220, 248, 81, 34, () => DialogResult = DialogResult.Cancel);
            cancel.Border = true;
            var apply = ButtonAt(this, "确定", "", 309, 248, 103, 34, () => DialogResult = DialogResult.OK);
            apply.Primary = true;
            AcceptButton = apply;
            CancelButton = cancel;
            ActiveControl = width;
        }

        private StudioNumber Dimension(string name, int x)
        {
            var field = new StudioNumber { AccessibleName = name, DecimalPlaces = 1, Increment = .1m,
                Minimum = Project.MinPageEdge / 10m, Maximum = Project.MaxPageEdge / 10m, Font = Ui.F(15, false) };
            Controls.Add(field);
            Ui.Put(field, x, 140, 191, 32);
            return field;
        }

        private void SetSize(int w, int h)
        {
            width.Value = w / 10m;
            height.Value = h / 10m;
            UpdatePixels();
        }

        private void UpdatePixels()
        {
            pixels.Text = "300 DPI   /   " + CardOutput.Pixels(PageWidth) + " × " + CardOutput.Pixels(PageHeight) + " px";
        }
    }

    internal sealed class OverprintDialog : StudioDialog
    {
        private readonly Project card;
        private readonly ComboBox faces;
        private readonly StudioNumber horizontal, vertical;
        private readonly SurfacePanel preview;
        internal int Side { get { return ((Face)faces.SelectedItem).Index; } }
        internal PointF Offset { get { return new PointF((float)horizontal.Value, (float)vertical.Value); } }

        internal OverprintDialog(Project card, int currentSide) : base("套印通联资料", Fit(580, 449, true), Fit(483, 311, false))
        {
            this.card = card;
            int w = (int)Math.Round(ClientSize.Width / Ui.Scale);
            int h = (int)Math.Round(ClientSize.Height / Ui.Scale);
            LabelAt(this, "套印通联资料", 20, 11, w - 40, 35, 20, true, Ui.Ink);
            LabelAt(this, "成品尺寸 " + card.PrintSize, 21, 48, w - 42, 21, 12, false, Ui.Quiet);

            int column = (w - 60) / 3;
            LabelAt(this, "卡面", 21, 80, column, 23, 12, true, Ui.Ink);
            faces = new StudioCombo { DropDownStyle = ComboBoxStyle.DropDownList, Font = Ui.F(13, false),
                AccessibleName = "套印卡面" };
            foreach (int side in new[] { 1, 0 })
                if (CardPainter.HasOverprintContent(card, side)) faces.Items.Add(new Face(side));
            Controls.Add(faces);
            Ui.Put(faces, 20, 105, column, 29);
            faces.SelectedIndex = 0;
            for (int i = 0; i < faces.Items.Count; i++)
                if (((Face)faces.Items[i]).Index == currentSide) faces.SelectedIndex = i;

            horizontal = OffsetBox("横向偏移（mm）", 30 + column, column);
            vertical = OffsetBox("纵向偏移（mm）", 40 + 2 * column, column);

            preview = new SurfacePanel { AccessibleName = "套印预览" };
            Controls.Add(preview);
            Ui.Put(preview, 20, 146, w - 40, h - 238);
            preview.Paint += PaintPreview;
            var note = LabelAt(this, "", 21, h - 81, w - 42, 25, 11, false, Ui.Quiet);
            var cancel = ButtonAt(this, "取消", "", w - 259, h - 47, 84, 33, () => DialogResult = DialogResult.Cancel);
            cancel.Border = true;
            var print = ButtonAt(this,"直接打印…","",20,h-47,112,33,() => NativePrint.Run(this,card,new[]{Side},Offset,false));
            var save = ButtonAt(this, "保存套印 PDF…", "export", w - 167, h - 47, 147, 33, () => DialogResult = DialogResult.OK);
            save.Primary = true;
            AcceptButton = save;
            CancelButton = cancel;
            EventHandler refresh = delegate
            {
                print.Enabled = save.Enabled = CardPainter.HasOverprintContent(card, Side, Offset);
                note.Text = save.Enabled ? "正值向右或向下。打印时请选择「实际大小」。" : "请调整偏移量，使通联资料位于卡片范围内。";
                preview.Invalidate();
            };
            faces.SelectedIndexChanged += refresh;
            horizontal.ValueChanged += refresh;
            vertical.ValueChanged += refresh;
            refresh(this, EventArgs.Empty);
        }

        private static int Fit(int preferred, int minimum, bool horizontal)
        {
            var area = Screen.PrimaryScreen.WorkingArea;
            int available = (int)((horizontal ? area.Width : area.Height) / Ui.Scale) - 42;
            return Math.Min(preferred, Math.Max(minimum, available));
        }

        private StudioNumber OffsetBox(string label, int x, int w)
        {
            LabelAt(this, label, x, 80, w, 23, 12, true, Ui.Ink);
            var field = new StudioNumber { AccessibleName = label, DecimalPlaces = 1, Increment = .1m,
                Minimum = -25, Maximum = 25, Font = Ui.F(13, false) };
            Controls.Add(field);
            Ui.Put(field, x, 105, w, 29);
            return field;
        }

        private void PaintPreview(object sender, PaintEventArgs e)
        {
            float scale = Math.Min((preview.Width - Ui.P(16)) / (float)card.Width,
                (preview.Height - Ui.P(16)) / (float)card.Height);
            if (scale <= 0) return;
            float width = card.Width * scale, height = card.Height * scale;
            var paper = new RectangleF((preview.Width - width) / 2f, (preview.Height - height) / 2f, width, height);
            e.Graphics.FillRectangle(Brushes.White, paper);
            CardPainter.PaintOverprint(e.Graphics, card, Side, paper, Offset);
            using (var edge = new Pen(Ui.Line)) e.Graphics.DrawRectangle(edge, paper.X, paper.Y, paper.Width, paper.Height);
        }

        private sealed class Face
        {
            internal readonly int Index;
            internal Face(int index) { Index = index; }
            public override string ToString() { return Index == 0 ? "正面" : "反面"; }
        }
    }

    internal sealed class LabelOutputDialog : StudioDialog
    {
        internal LabelOutputDialog() : base("回邮地址标签",366,126)
        {
            LabelAt(this,"A4 纸 · 14 枚标签 · 88 × 34 mm",20,16,326,30,13,true,Ui.Ink);
            ButtonAt(this,"直接打印…","",20,65,114,34,()=>DialogResult=DialogResult.Yes);
            ButtonAt(this,"保存 PDF…","",142,65,112,34,()=>DialogResult=DialogResult.OK);
            CancelButton=ButtonAt(this,"取消","",260,65,82,34,()=>DialogResult=DialogResult.Cancel);
        }
    }
    internal static class NativePrint
    {
        internal static void Run(Form owner,Project card,int[] faces,PointF? offset,bool labels)
        {
            try {
                using(var doc=new PrintDocument())
                using(var dialog=new PrintDialog { Document=doc, UseEXDialog=true }) {
                    int w=labels?2100:card.Width, h=labels?2970:card.Height;
                    doc.DocumentName=labels?"回邮地址标签":"QSL 卡片";
                    doc.OriginAtMargins=false;
                    if(dialog.ShowDialog(owner)!=DialogResult.OK) return;
                    var page=doc.DefaultPageSettings;
                    page.Margins=new Margins(0,0,0,0);
                    page.Landscape=false;
                    page.PaperSize=new PaperSize(doc.DocumentName,(int)Math.Round(w/2.54),(int)Math.Round(h/2.54));
                    if(labels) foreach(PaperSize paper in doc.PrinterSettings.PaperSizes)
                        if(paper.Kind==PaperKind.A4) { page.PaperSize=paper; break; }
                    int index=0;
                    doc.PrintPage+=delegate(object sender,PrintPageEventArgs e) {
                        Graphics g=e.Graphics;
                        g.PageUnit=GraphicsUnit.Millimeter;
                        g.TranslateTransform(-e.PageSettings.HardMarginX*.254f,-e.PageSettings.HardMarginY*.254f);
                        var rect=new RectangleF(0,0,w/10f,h/10f);
                        if(labels) { g.ScaleTransform(.1f,.1f); CardOutput.Labels(g,card); }
                        else if(offset.HasValue) CardPainter.PaintOverprint(g,card,faces[index],rect,offset.Value);
                        else CardPainter.Paint(g,card,faces[index],rect);
                        e.HasMorePages=++index<faces.Length;
                    };
                    doc.Print();
                }
            } catch(Exception ex) { MessageBox.Show(owner,ex.Message,"打印失败",MessageBoxButtons.OK,MessageBoxIcon.Error); }
        }
    }
}
