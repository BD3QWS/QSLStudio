using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using System.Diagnostics;

namespace QslStudio
{
    internal sealed partial class Editor
    {
        private readonly ArtOwners imageOwners = new ArtOwners();
        private readonly Timer recoveryTimer = new Timer { Interval = 60000 };
        private bool recoveryPending;
        private string recoveryFile;

        private void TrackImages()
        {
            imageOwners.Sync(card, undo, redo, materialDraft == null ? null : materialDraft.Artwork);
        }
        private void EnableDesktop(string openPath)
        {
            TrackImages();
            foreach (Control c in new Control[]{this, view})
            {
                c.AllowDrop = true;
                c.DragEnter += delegate(object sender, DragEventArgs e) {
                    if (DropFile(e) != null) e.Effect = DragDropEffects.Copy;
                };
                c.DragDrop += delegate(object sender, DragEventArgs e) {
                    string file = DropFile(e);
                    if (file == null) return;
                    try {
                        string ext = Path.GetExtension(file).ToLowerInvariant();
                        if (ext == ".qslmaterial" || ext == ".qslcard") {
                            if (ext == ".qslmaterial" || CanLeave()) LoadPath(file);
                            return;
                        }
                        if (!hasDocument) NewFrom(ext == ".adi" || ext == ".adif" ? Templates.Keys[0] : "blank");
                        if (ext == ".adi" || ext == ".adif") ImportLog(file);
                        else {
                            var choice = MessageBox.Show(this,"将图片设为底图？选择“否”可插入独立图片图层。","导入图片",MessageBoxButtons.YesNoCancel);
                            if (choice != DialogResult.Cancel) ImportPicture(choice == DialogResult.Yes,file);
                        }
                    } catch (Exception ex) { Error("导入失败",ex); }
                };
            }
            if (materialEditor) return;
            recoveryTimer.Tick += delegate { SaveRecovery(); };
            recoveryTimer.Start();
            if (string.IsNullOrEmpty(openPath)) Shown += delegate { Recover(); };
        }
        private string DropFile(DragEventArgs e)
        {
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null || files.Length != 1) return null;
            string ext = Path.GetExtension(files[0]).ToLowerInvariant();
            if (materialEditor && ext == ".qslmaterial") return null;
            return Array.IndexOf(new[]{".png",".jpg",".jpeg",".bmp",".gif",".tif",".tiff",".qslcard",".qslmaterial",".adi",".adif"},ext)>=0 ? files[0] : null;
        }
        private void ClearRecovery()
        {
            recoveryPending = false;
            if (recoveryFile == null) return;
            try { File.Delete(recoveryFile); recoveryFile = null; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        private void SaveRecovery()
        {
            if (!hasDocument || !Dirty || !recoveryPending || Modal || !Enabled) return;
            try {
                string root = storage.Read().DataRoot;
                Directory.CreateDirectory(root);
                string dest;
                using (var self=Process.GetCurrentProcess())
                    dest=Path.Combine(root,"QSLStudio-recovery-"+self.Id+".qslcard");
                Files.Save(card,dest);
                if (recoveryFile != dest) ClearRecovery();
                recoveryFile=dest;
                recoveryPending=false;
            } catch (Exception ex) { ShowStatus("自动保存失败 · "+ex.Message); }
        }
        private void Recover()
        {
            try {
                string root = storage.Read().DataRoot;
                if (!Directory.Exists(root)) return;
                foreach(string file in Directory.GetFiles(root,"QSLStudio-recovery-*.qslcard")) {
                    int id;
                    if(!int.TryParse(Path.GetFileNameWithoutExtension(file).Substring("QSLStudio-recovery-".Length),out id) || id<=0) continue;
                    try { using(var other=Process.GetProcessById(id)) if(!other.HasExited) continue; }
                    catch(ArgumentException) { }
                    var choice=MessageBox.Show(this,"发现未保存的工程（"+File.GetLastWriteTime(file)+"）。是否恢复？选择“否”将删除此恢复副本。","恢复工程",MessageBoxButtons.YesNoCancel);
                    if(choice==DialogResult.Cancel) return;
                    if(choice==DialogResult.No) { File.Delete(file); continue; }
                    SetProject(Files.Open(file),null);
                    saved=-1; MarkDirty(); recoveryFile=file; SaveRecovery();
                    return;
                }
            } catch(Exception ex) { Error("恢复工程失败",ex); }
        }
    }
}
