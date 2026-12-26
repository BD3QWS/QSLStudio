using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

namespace QslStudio
{
    internal enum Appearance { System, Light, Dark }

    internal static partial class Ui
    {
        private static readonly int[] pairs = {
            0xECEFF3, 0x181B20, // ChromeBg
            0xECEFF3, 0x181B20, // CanvasDesk
            0xFFFFFF, 0x303640, // Surface
            0xEAEDF1, 0x20242B, // SubtleBg
            0xDCDFE4, 0x434B58, // Border
            0xB8C0CC, 0x717E90, // BorderStrong
            0xCFD5DF, 0x171A20, // Elevation
            0x1D1D1F, 0xF0F3F8, // Ink
            0x4B5563, 0xB9C4D4, // Quiet
            0x9CA3AF, 0x8792A3, // Disabled
            0x007AFF, 0x78BBFF, // Accent
            0x0A66E6, 0x2079E4, // AccentHover
            0x0559C8, 0x1158AC, // AccentPressed
            0xEBF3FC, 0x22476A, // Tint
            0xF9FAFB, 0x3B4350, // Hover
            0xF0F2F5, 0x242A33, // Pressed
            0xE5E8EC, 0x3A4250, // GhostHover
            0xF8FAFC, 0x1E232B, // InputBg
            0xCBD5E1, 0x596475, // InputLine
            0x94A3B8, 0x91A5BC, // InputHot
            0x9F460C, 0xFFB776, // Warning
        };
        private static readonly Color[] palette = MakePalette(false);
        private static Color[] MakePalette(bool dark)
        {
            var result = new Color[pairs.Length / 2];
            for (int i=0;i<result.Length;i++)
                result[i] = Color.FromArgb(unchecked((int)0xff000000) | pairs[2*i+(dark?1:0)]);
            return result;
        }
        internal static Color ChromeBg { get { return palette[0]; } }
        internal static Color CanvasDesk { get { return palette[1]; } }
        internal static Color Surface { get { return palette[2]; } }
        internal static Color SubtleBg { get { return palette[3]; } }
        internal static Color Border { get { return palette[4]; } }
        internal static Color BorderStrong { get { return palette[5]; } }
        internal static Color Elevation { get { return palette[6]; } }
        internal static Color Ink { get { return palette[7]; } }
        internal static Color Quiet { get { return palette[8]; } }
        internal static Color Disabled { get { return palette[9]; } }
        internal static Color Accent { get { return palette[10]; } }
        internal static Color AccentHover { get { return palette[11]; } }
        internal static Color AccentPressed { get { return palette[12]; } }
        internal static Color Tint { get { return palette[13]; } }
        internal static Color Hover { get { return palette[14]; } }
        internal static Color Pressed { get { return palette[15]; } }
        internal static Color GhostHover { get { return palette[16]; } }
        internal static Color InputBg { get { return palette[17]; } }
        internal static Color InputLine { get { return palette[18]; } }
        internal static Color InputHot { get { return palette[19]; } }
        internal static Color Warning { get { return palette[20]; } }
        internal static Color Line { get { return Border; } }
        internal static Color White { get { return Surface; } }
        internal static Color PrimaryFill { get { return Dark ? Color.FromArgb(13,102,209) : Accent; } }
        internal static bool Dark { get; private set; }
        internal static Appearance Mode { get; private set; }

        private static bool SystemDark()
        {
            if (Environment.OSVersion.Version.Major < 10) return false;
            try {
                object value = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1);
                return value is int && (int)value == 0;
            }
            catch (UnauthorizedAccessException) { }
            catch (System.Security.SecurityException) { }
            catch (IOException) { }
            return false;
        }

        internal static void ApplyAppearance(Appearance mode)
        {
            Mode = mode;
            bool dark = mode == Appearance.Dark || (mode == Appearance.System && SystemDark());
            if (dark == Dark) return;
            Color[] before = (Color[])palette.Clone();
            Dark = dark;
            MakePalette(dark).CopyTo(palette,0);
            foreach (Form form in Application.OpenForms) {
                var window = form as GlassForm;
                if (window == null || window.IsDisposed) continue;
                Recolor(window,before);
                window.RefreshCaption();
                window.Invalidate(true);
            }
        }

        private static Color ConvertColor(Color color, Color[] before)
        {
            for (int i=0;i<before.Length;i++)
                if (before[i].ToArgb()==color.ToArgb()) return palette[i];
            return color;
        }

        [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hwnd,string app,string id);
        private static void StyleScroll(Control c)
        {
            if (!c.IsHandleCreated || Environment.OSVersion.Version.Build < 17763 ||
                Environment.OSVersion.Version.Major < 10 || SystemInformation.HighContrast) return;
            try { SetWindowTheme(c.Handle,Dark ? "DarkMode_Explorer" : null,null); }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            catch (System.Runtime.InteropServices.ExternalException) { }
        }

        private static void Recolor(Control c, Color[] before)
        {
            c.ForeColor = ConvertColor(c.ForeColor,before);
            if (!(c is PictureBox)) c.BackColor = ConvertColor(c.BackColor,before);
            if (c is TextBoxBase || c is ListBox || c is ListView || c is ComboBox) {
                c.ForeColor = Ink;
                c.BackColor = c is ListBox || c is ListView || c.ContainsFocus ? Surface : InputBg;
            }
            if (c is ListBox || c is ListView || (c is TextBoxBase && ((TextBoxBase)c).Multiline)) StyleScroll(c);
            var link = c as LinkLabel;
            if (link != null) { link.LinkColor=Accent; link.ActiveLinkColor=Ink; link.VisitedLinkColor=Accent; }
            var canvas = c as Canvas;
            if (canvas!=null) canvas.RefreshGlass();
            foreach (Control child in c.Controls) Recolor(child,before);
        }
        internal static void PrepareWindow(Form window) { Recolor(window,palette); }
    }

    internal sealed partial class Editor
    {
        private ButtonX themeButton;
        private StudioMenu themeMenu;
        private void ShowAppearance()
        {
            if (themeMenu == null) {
                themeMenu = new StudioMenu();
                foreach (Appearance choice in Enum.GetValues(typeof(Appearance))) {
                    Appearance mode = choice;
                    themeMenu.Items.Add("",null,delegate {
                        try {
                            storage.SaveAppearance(mode);
                            Ui.ApplyAppearance(mode);
                        } catch (Exception ex) { Error("无法保存外观设置",ex); }
                    });
                }
            }
            string[] names={"跟随系统","浅色","深色"};
            for (int i=0;i<names.Length;i++)
                themeMenu.Items[i].Text=((int)Ui.Mode==i?"✓  ":"     ")+names[i];
            themeMenu.Show(themeButton,new Point(0,0),ToolStripDropDownDirection.AboveRight);
        }
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg==0x001A && initialized && !IsDisposed && Ui.Mode==Appearance.System)
                Ui.ApplyAppearance(Appearance.System);
        }
        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            if (Ui.Mode==Appearance.System) Ui.ApplyAppearance(Appearance.System);
        }
    }
}
