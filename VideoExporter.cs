using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LivpVideoExporter
{
    public enum ExportMode { Video, Photo }

    public static class Exporter
    {
        private static readonly HashSet<string> photoExtensions = new HashSet<string>(new[]
        {
            ".jpg", ".jpeg", ".jfif", ".heic", ".heif", ".png", ".webp", ".avif",
            ".bmp", ".gif", ".tif", ".tiff", ".dng"
        }, StringComparer.OrdinalIgnoreCase);

        public static string PhotoFilterPattern
        {
            get { return string.Join(";", photoExtensions.OrderBy(extension => extension).Select(extension => "*" + extension)); }
        }

        public static bool IsLivp(string path)
        {
            return string.Equals(Path.GetExtension(path), ".livp", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsPhoto(string path)
        {
            return photoExtensions.Contains(Path.GetExtension(path));
        }

        public static bool IsSupportedInput(string path)
        {
            return IsLivp(path) || IsPhoto(path);
        }

        public static List<string> Export(string source, string outputFolder,
            CancellationToken cancellation, Action<long, long> progress)
        {
            return Export(source, outputFolder, ExportMode.Video, cancellation, progress);
        }

        // Build every destination name ourselves; archive paths are never extracted.
        public static List<string> Export(string source, string outputFolder, ExportMode mode,
            CancellationToken cancellation, Action<long, long> progress)
        {
            if (mode != ExportMode.Video && mode != ExportMode.Photo) throw new ArgumentOutOfRangeException("mode");
            if (IsPhoto(source)) return MovePhoto(source, outputFolder, cancellation, progress);
            if (!IsLivp(source)) throw new InvalidDataException("请选择 LIVP 或支持的照片文件。");
            cancellation.ThrowIfCancellationRequested();
            Directory.CreateDirectory(outputFolder);
            List<string> outputs = new List<string>();
            using (ZipArchive archive = ZipFile.OpenRead(source))
            {
                List<ZipArchiveEntry> media = archive.Entries.Where(delegate(ZipArchiveEntry entry)
                {
                    string normalized = entry.FullName.Replace('\\', '/');
                    string name = normalized.Substring(normalized.LastIndexOf('/') + 1);
                    string extension = Path.GetExtension(name);
                    bool supported = mode == ExportMode.Photo ? IsPhoto(name)
                        : (extension.Equals(".mov", StringComparison.OrdinalIgnoreCase)
                            || extension.Equals(".mp4", StringComparison.OrdinalIgnoreCase)
                            || extension.Equals(".m4v", StringComparison.OrdinalIgnoreCase));
                    return !normalized.Split('/').Any(part => part.Equals("__MACOSX", StringComparison.OrdinalIgnoreCase))
                        && !name.StartsWith("._", StringComparison.Ordinal) && entry.Length > 0
                        && supported;
                }).ToList();
                if (media.Count == 0)
                    throw new InvalidDataException(mode == ExportMode.Photo ? "没有找到受支持的照片，请尝试导出视频。"
                        : "没有找到视频片段，请尝试导出照片。");
                long total = media.Sum(entry => entry.Length);
                long copied = 0;
                string stem = SafeStem(Path.GetFileNameWithoutExtension(source));
                for (int index = 0; index < media.Count; index++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    ZipArchiveEntry entry = media[index];
                    string extension = Path.GetExtension(entry.FullName.Replace('\\', '/')).ToLowerInvariant();
                    string name = stem + (index == 0 ? "" : "_" + (index + 1)) + extension;
                    string temp = Path.Combine(outputFolder, ".livp-" + Guid.NewGuid().ToString("N") + ".tmp");
                    try
                    {
                        using (Stream input = entry.Open())
                        using (FileStream output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        {
                            byte[] buffer = new byte[128 * 1024];
                            int read;
                            while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                            {
                                cancellation.ThrowIfCancellationRequested();
                                output.Write(buffer, 0, read);
                                copied += read;
                                if (progress != null) progress(copied, total);
                            }
                            if (output.Length != entry.Length)
                                throw new InvalidDataException("照片或视频数据不完整，请重新获取原文件。");
                        }
                        cancellation.ThrowIfCancellationRequested();
                        string destination = MoveWithoutOverwrite(temp, outputFolder, name);
                        outputs.Add(destination);
                        try { File.SetLastWriteTimeUtc(destination, entry.LastWriteTime.UtcDateTime); }
                        catch (ArgumentException) { }
                        catch (IOException) { }
                        catch (UnauthorizedAccessException) { }
                    }
                    finally
                    {
                        if (File.Exists(temp)) File.Delete(temp);
                    }
                }
            }
            return outputs;
        }

        private static List<string> MovePhoto(string source, string outputFolder,
            CancellationToken cancellation, Action<long, long> progress)
        {
            cancellation.ThrowIfCancellationRequested();
            string fullSource = Path.GetFullPath(source);
            string fullFolder = Path.GetFullPath(outputFolder);
            long length = new FileInfo(fullSource).Length;
            Directory.CreateDirectory(fullFolder);
            string sourceFolder = Path.GetDirectoryName(fullSource).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string destinationFolder = fullFolder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            // A photo already in the destination must not be renamed or moved again.
            string destination = fullSource;
            if (!sourceFolder.Equals(destinationFolder, StringComparison.OrdinalIgnoreCase))
            {
                cancellation.ThrowIfCancellationRequested();
                destination = MoveWithoutOverwrite(fullSource, fullFolder, Path.GetFileName(fullSource));
            }
            if (progress != null) progress(length, length);
            return new List<string> { destination };
        }

        private static string SafeStem(string stem)
        {
            foreach (char character in Path.GetInvalidFileNameChars()) stem = stem.Replace(character, '_');
            stem = stem.Trim().TrimEnd('.');
            if (stem.Length > 120) stem = stem.Substring(0, 120).TrimEnd('.');
            string device = stem.Split('.')[0].ToUpperInvariant();
            if (new[] { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5",
                "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5",
                "LPT6", "LPT7", "LPT8", "LPT9" }.Contains(device)) stem = "_" + stem;
            return string.IsNullOrEmpty(stem) ? "video" : stem;
        }

        private static string MoveWithoutOverwrite(string temp, string folder, string name)
        {
            string stem = Path.GetFileNameWithoutExtension(name);
            string extension = Path.GetExtension(name);
            for (int count = 1; ; count++)
            {
                string candidate = Path.Combine(folder, stem + (count == 1 ? "" : " (" + count + ")") + extension);
                try { File.Move(temp, candidate); return candidate; }
                catch (IOException)
                {
                    if (!File.Exists(candidate) && !Directory.Exists(candidate)) throw;
                }
            }
        }
    }

    internal sealed class QueueEntry
    {
        public string Path;
        public string OriginalPath;
        public ListViewItem Row;
        public readonly Dictionary<ExportMode, List<string>> Results = new Dictionary<ExportMode, List<string>>();
        public bool IsPhoto { get { return Exporter.IsPhoto(Path); } }
        public bool NeedsProcessing(ExportMode mode) { return !Results.ContainsKey(mode); }
    }

    internal sealed class DropArea : Control
    {
        public bool Hovering;
        public DropArea()
        {
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
            AccessibleName = "拖入 LIVP、照片或文件夹，点击也可添加文件";
            AccessibleRole = AccessibleRole.PushButton;
            TabStop = true;
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { OnClick(EventArgs.Empty); e.Handled = true; }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float scale = g.DpiX / 96F;
            Rectangle bounds = ClientRectangle;
            bounds.Inflate(-1, -1);
            using (SolidBrush brush = new SolidBrush(Hovering ? Color.FromArgb(224, 234, 255) : Color.FromArgb(239, 244, 255)))
                g.FillRectangle(brush, bounds);
            using (Pen pen = new Pen(Hovering ? Color.FromArgb(50, 101, 232) : Color.FromArgb(177, 196, 240), 1F * scale))
            {
                pen.DashStyle = DashStyle.Dash;
                g.DrawRectangle(pen, bounds);
            }
            int center = Width / 2;
            int iconY = (int)(18 * scale);
            using (Pen pen = new Pen(Color.FromArgb(51, 101, 225), 2.3F * scale))
            {
                g.DrawLine(pen, center, iconY, center, iconY + 23 * scale);
                g.DrawLine(pen, center, iconY, center - 8 * scale, iconY + 8 * scale);
                g.DrawLine(pen, center, iconY, center + 8 * scale, iconY + 8 * scale);
                g.DrawLine(pen, center - 15 * scale, iconY + 20 * scale, center - 15 * scale, iconY + 30 * scale);
                g.DrawLine(pen, center - 15 * scale, iconY + 30 * scale, center + 15 * scale, iconY + 30 * scale);
                g.DrawLine(pen, center + 15 * scale, iconY + 30 * scale, center + 15 * scale, iconY + 20 * scale);
            }
            using (Font title = new Font(Font.FontFamily, 12F, FontStyle.Bold))
                TextRenderer.DrawText(g, "把 LIVP、照片或文件夹拖到这里", title,
                    new Rectangle(8, (int)(58 * scale), Width - 16, (int)(28 * scale)), Color.FromArgb(35, 57, 100),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(g, "支持批量添加 · 也可以点击选择文件", Font,
                new Rectangle(8, (int)(88 * scale), Width - 16, (int)(24 * scale)), Color.FromArgb(104, 119, 148),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    public sealed class MainForm : Form
    {
        private readonly List<QueueEntry> entries = new List<QueueEntry>();
        private readonly HashSet<string> knownPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly ListView list = new ListView();
        private readonly TextBox output = new TextBox();
        private readonly Label status = new Label();
        private readonly Label countLabel = new Label();
        private readonly Label modeHint = new Label();
        private readonly RadioButton videoMode = new RadioButton();
        private readonly RadioButton photoMode = new RadioButton();
        private readonly ProgressBar progress = new ProgressBar();
        private readonly Button exportButton;
        private readonly Button cancelButton;
        private readonly Button addButton;
        private readonly Button addFolderButton;
        private readonly Button clearButton;
        private readonly Button removeButton;
        private readonly Button browseButton;
        private readonly DropArea drop = new DropArea();
        private CancellationTokenSource cancellation;
        private bool busy;
        private string lastOutput;
        private readonly string[] initialPaths;
        private readonly string settingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LIVPVideoExporter", "output-folder.txt");
        private ExportMode CurrentMode { get { return photoMode.Checked ? ExportMode.Photo : ExportMode.Video; } }

        public MainForm(string[] paths)
        {
            initialPaths = paths;
            Text = "LIVP 照片 / 视频导出";
            Font = new Font("Microsoft YaHei UI", 9F);
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(920, 780);
            MinimumSize = new Size(820, 744);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(247, 249, 253);
            ForeColor = Color.FromArgb(35, 45, 63);

            TableLayoutPanel layout = new TableLayoutPanel();
            layout.Dock = DockStyle.Fill;
            layout.Padding = new Padding(28, 22, 28, 18);
            layout.ColumnCount = 1;
            layout.RowCount = 12;
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            int[] heights = { 76, 126, 50, -1, 30, 42, 26, 42, 36, 58, 10, 26 };
            foreach (int height in heights)
                layout.RowStyles.Add(height < 0 ? new RowStyle(SizeType.Percent, 100F) : new RowStyle(SizeType.Absolute, height));
            Controls.Add(layout);

            Panel heading = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            heading.Controls.Add(new Label { Text = "LIVP 照片 / 视频导出", Font = new Font(Font.FontFamily, 23F, FontStyle.Bold),
                AutoSize = true, Location = new Point(-3, 0) });
            heading.Controls.Add(new Label { Text = "动态照片提取视频或照片，普通照片直接移动到指定位置。", AutoSize = true,
                ForeColor = Color.FromArgb(111, 123, 143), Location = new Point(0, 47) });
            layout.Controls.Add(heading, 0, 0);
            drop.Font = Font;
            drop.Dock = DockStyle.Fill;
            drop.Margin = Padding.Empty;
            drop.Click += delegate { if (!busy) ChooseFiles(); };
            layout.Controls.Add(drop, 0, 1);

            TableLayoutPanel toolbar = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = new Padding(0, 12, 0, 0),
                ColumnCount = 6, RowCount = 1 };
            foreach (int width in new[] { 108, 124, 108, 94 }) toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, width));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100));
            addButton = MakeButton("添加文件", false);
            addFolderButton = MakeButton("添加文件夹", false);
            removeButton = MakeButton("移除选中", false);
            clearButton = MakeButton("清空", false);
            addButton.Click += delegate { ChooseFiles(); };
            addFolderButton.Click += delegate { ChooseInputFolder(); };
            removeButton.Click += delegate { RemoveSelected(); };
            clearButton.Click += delegate { entries.Clear(); knownPaths.Clear(); list.Items.Clear(); UpdateCount(); };
            toolbar.Controls.Add(addButton, 0, 0);
            toolbar.Controls.Add(addFolderButton, 1, 0);
            toolbar.Controls.Add(removeButton, 2, 0);
            toolbar.Controls.Add(clearButton, 3, 0);
            countLabel.TextAlign = ContentAlignment.MiddleRight;
            countLabel.Dock = DockStyle.Fill;
            countLabel.ForeColor = Color.FromArgb(111, 123, 143);
            toolbar.Controls.Add(countLabel, 5, 0);
            layout.Controls.Add(toolbar, 0, 2);

            list.Dock = DockStyle.Fill;
            list.Margin = new Padding(0, 10, 0, 0);
            list.View = View.Details;
            list.FullRowSelect = true;
            list.HideSelection = false;
            list.ShowItemToolTips = true;
            list.BorderStyle = BorderStyle.FixedSingle;
            list.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            list.Columns.Add("文件名称", 280);
            list.Columns.Add("大小", 85);
            list.Columns.Add("状态", 120);
            list.Columns.Add("导出结果 / 提示", 300);
            list.KeyDown += delegate(object sender, KeyEventArgs e) { if (e.KeyCode == Keys.Delete && !busy) RemoveSelected(); };
            list.Resize += delegate { ResizeColumns(); };
            layout.Controls.Add(list, 0, 3);
            Label listHint = new Label { Text = "普通照片会移出原位置；LIVP 源文件会保留。同名文件自动编号。",
                Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.FromArgb(160, 95, 34), Margin = Padding.Empty };
            layout.Controls.Add(listHint, 0, 4);
            FlowLayoutPanel modes = new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, WrapContents = false };
            modes.Controls.Add(new Label { Text = "LIVP 导出为", Font = new Font(Font, FontStyle.Bold),
                AutoSize = false, Size = new Size(110, 32), TextAlign = ContentAlignment.MiddleLeft, Margin = Padding.Empty });
            videoMode.Text = "视频"; videoMode.AutoSize = true; videoMode.Checked = true;
            photoMode.Text = "照片"; photoMode.AutoSize = true;
            videoMode.Margin = photoMode.Margin = new Padding(0, 7, 28, 0);
            modes.Controls.Add(videoMode); modes.Controls.Add(photoMode);
            layout.Controls.Add(modes, 0, 5);
            layout.Controls.Add(new Label { Text = "保存到", Font = new Font(Font, FontStyle.Bold), Dock = DockStyle.Fill, Margin = Padding.Empty }, 0, 6);

            TableLayoutPanel destination = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 2 };
            destination.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            destination.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 128));
            output.Dock = DockStyle.Fill;
            output.Margin = new Padding(0, 6, 12, 0);
            output.AccessibleName = "照片和视频保存文件夹";
            output.Text = ReadOutputFolder();
            destination.Controls.Add(output, 0, 0);
            browseButton = MakeButton("选择文件夹…", false);
            browseButton.Click += delegate { ChooseOutputFolder(); };
            destination.Controls.Add(browseButton, 1, 0);
            layout.Controls.Add(destination, 0, 7);
            modeHint.Dock = DockStyle.Fill; modeHint.TextAlign = ContentAlignment.MiddleLeft;
            modeHint.ForeColor = Color.FromArgb(111, 123, 143); modeHint.Margin = Padding.Empty;
            layout.Controls.Add(modeHint, 0, 8);

            TableLayoutPanel actions = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = new Padding(0, 8, 0, 6), ColumnCount = 4 };
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 144));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 104));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 156));
            Button openButton = MakeButton("打开保存文件夹", false);
            openButton.Click += delegate { OpenOutputFolder(); };
            cancelButton = MakeButton("停止", false);
            cancelButton.Enabled = false;
            cancelButton.Click += delegate { if (cancellation != null) { cancellation.Cancel(); cancelButton.Enabled = false; status.Text = "正在停止，已完成的导出和移动会保留…"; } };
            exportButton = MakeButton("开始导出", true);
            exportButton.Click += async delegate { await ExportAll(); };
            actions.Controls.Add(openButton, 0, 0);
            actions.Controls.Add(cancelButton, 2, 0);
            actions.Controls.Add(exportButton, 3, 0);
            layout.Controls.Add(actions, 0, 9);
            progress.Dock = DockStyle.Fill;
            progress.Margin = new Padding(0, 0, 0, 4);
            progress.Maximum = 1000;
            layout.Controls.Add(progress, 0, 10);
            status.Text = "准备就绪，添加 LIVP 或照片开始。";
            status.Dock = DockStyle.Fill;
            status.Margin = Padding.Empty;
            status.TextAlign = ContentAlignment.MiddleLeft;
            status.AutoEllipsis = true;
            status.ForeColor = Color.FromArgb(111, 123, 143);
            layout.Controls.Add(status, 0, 11);
            videoMode.CheckedChanged += delegate { if (videoMode.Checked) RefreshMode(); };
            photoMode.CheckedChanged += delegate { if (photoMode.Checked) RefreshMode(); };

            AttachDrop(this);
            Shown += delegate { ResizeColumns(); if (initialPaths.Length > 0) AddPaths(initialPaths); };
            FormClosing += delegate(object sender, FormClosingEventArgs e)
            {
                if (busy) { e.Cancel = true; cancellation.Cancel(); status.Text = "正在停止导出，请稍后再关闭窗口。"; }
            };
            RefreshMode();
        }

        private Button MakeButton(string text, bool primary)
        {
            Button button = new Button { Text = text, Dock = DockStyle.Fill, Margin = new Padding(0, 0, 8, 0),
                FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, UseVisualStyleBackColor = false,
                BackColor = primary ? Color.FromArgb(51, 101, 225) : Color.White,
                ForeColor = primary ? Color.White : Color.FromArgb(63, 76, 98) };
            button.FlatAppearance.BorderColor = primary ? button.BackColor : Color.FromArgb(216, 223, 235);
            button.FlatAppearance.BorderSize = primary ? 0 : 1;
            return button;
        }

        private void ResizeColumns()
        {
            if (list.Columns.Count < 4) return;
            int available = list.ClientSize.Width - SystemInformation.VerticalScrollBarWidth;
            list.Columns[0].Width = Math.Max(180, (int)(available * 0.30));
            list.Columns[1].Width = Math.Max(72, (int)(available * 0.10));
            list.Columns[2].Width = Math.Max(100, (int)(available * 0.15));
            list.Columns[3].Width = Math.Max(160, available - list.Columns[0].Width - list.Columns[1].Width - list.Columns[2].Width);
        }

        private void AttachDrop(Control control)
        {
            control.AllowDrop = true;
            control.DragEnter += delegate(object sender, DragEventArgs e)
            {
                bool accepted = !busy && e.Data.GetDataPresent(DataFormats.FileDrop);
                e.Effect = accepted ? DragDropEffects.Copy : DragDropEffects.None;
                drop.Hovering = accepted; drop.Invalidate();
            };
            control.DragLeave += delegate { drop.Hovering = false; drop.Invalidate(); };
            control.DragDrop += delegate(object sender, DragEventArgs e)
            {
                drop.Hovering = false; drop.Invalidate();
                if (!busy && e.Data.GetDataPresent(DataFormats.FileDrop)) AddPaths((string[])e.Data.GetData(DataFormats.FileDrop));
            };
            foreach (Control child in control.Controls) AttachDrop(child);
        }

        private void ChooseFiles()
        {
            string photos = Exporter.PhotoFilterPattern;
            using (OpenFileDialog dialog = new OpenFileDialog { Title = "选择 LIVP 或照片（普通照片将移动到保存位置）",
                Filter = "LIVP 和照片|*.livp;" + photos + "|LIVP 动态照片 (*.livp)|*.livp|照片|" + photos,
                Multiselect = true, CheckFileExists = true })
                if (dialog.ShowDialog(this) == DialogResult.OK) AddPaths(dialog.FileNames);
        }

        private void ChooseInputFolder()
        {
            using (FolderBrowserDialog dialog = new FolderBrowserDialog { Description = "选择存放 LIVP 或照片的文件夹（包括子文件夹，普通照片将移动）" })
                if (dialog.ShowDialog(this) == DialogResult.OK) AddPaths(new[] { dialog.SelectedPath });
        }

        private void ChooseOutputFolder()
        {
            using (FolderBrowserDialog dialog = new FolderBrowserDialog { Description = "选择照片和视频的保存位置", ShowNewFolderButton = true })
            {
                if (Directory.Exists(output.Text.Trim())) dialog.SelectedPath = output.Text.Trim();
                if (dialog.ShowDialog(this) == DialogResult.OK) { output.Text = dialog.SelectedPath; SaveOutputFolder(dialog.SelectedPath); }
            }
        }

        private void AddPaths(IEnumerable<string> paths)
        {
            int added = 0, unreadable = 0;
            List<string> candidates = new List<string>();
            Stack<string> folders = new Stack<string>();
            foreach (string path in paths)
            {
                if (Directory.Exists(path)) folders.Push(path);
                else candidates.Add(path);
            }
            while (folders.Count > 0)
            {
                string folder = folders.Pop();
                try
                {
                    candidates.AddRange(Directory.GetFiles(folder, "*", SearchOption.TopDirectoryOnly).Where(Exporter.IsSupportedInput));
                    foreach (string subfolder in Directory.GetDirectories(folder))
                        if ((File.GetAttributes(subfolder) & FileAttributes.ReparsePoint) == 0) folders.Push(subfolder);
                }
                catch (UnauthorizedAccessException) { unreadable++; }
                catch (IOException) { unreadable++; }
            }
            list.BeginUpdate();
            try
            {
                foreach (string path in candidates)
                {
                    if (!Exporter.IsSupportedInput(path)) continue;
                    try
                    {
                        string full = Path.GetFullPath(path);
                        FileInfo info = new FileInfo(full);
                        if (!info.Exists || knownPaths.Contains(full)) continue;
                        long length = info.Length;
                        ListViewItem row = new ListViewItem(new[] { info.Name, FormatSize(length), Exporter.IsPhoto(full) ? "待移动" : "等待导出", "" });
                        row.ToolTipText = full;
                        QueueEntry entry = new QueueEntry { Path = full, OriginalPath = full, Row = row };
                        row.Tag = entry;
                        list.Items.Add(row); entries.Add(entry); knownPaths.Add(full); added++;
                    }
                    catch (IOException) { unreadable++; }
                    catch (UnauthorizedAccessException) { unreadable++; }
                    catch (ArgumentException) { unreadable++; }
                }
            }
            finally { list.EndUpdate(); }
            status.Text = added > 0 ? "已添加 " + added + " 个文件，选择保存位置后点击“开始导出”。" : "没有添加新文件：请选择 LIVP 或照片，已在列表中的文件会自动去重。";
            if (unreadable > 0) status.Text += " 有 " + unreadable + " 个位置无法读取。";
            UpdateCount();
        }

        private static string FormatSize(long bytes)
        {
            return bytes >= 1024 * 1024 ? (bytes / (1024D * 1024D)).ToString("0.0") + " MB" : (bytes / 1024D).ToString("0.0") + " KB";
        }

        private void RemoveSelected()
        {
            foreach (ListViewItem row in list.SelectedItems.Cast<ListViewItem>().ToArray())
            {
                QueueEntry entry = (QueueEntry)row.Tag;
                entries.Remove(entry); knownPaths.Remove(entry.Path); list.Items.Remove(row);
            }
            UpdateCount();
        }

        private void UpdateCount()
        {
            countLabel.Text = entries.Count + " 个文件";
            exportButton.Enabled = !busy && entries.Any(entry => entry.NeedsProcessing(CurrentMode));
            clearButton.Enabled = removeButton.Enabled = !busy && entries.Count > 0;
        }

        private void RefreshMode()
        {
            if (busy) return;
            modeHint.Text = CurrentMode == ExportMode.Photo
                ? "LIVP 提取原照片（HEIC / JPG 等），保留原格式和画质；普通照片直接移动。"
                : "LIVP 提取原视频（MOV / MP4 / M4V），保留画质和声音；普通照片直接移动。";
            foreach (QueueEntry entry in entries) RenderEntry(entry, CurrentMode);
            progress.Value = 0;
            UpdateCount();
        }

        private void RenderEntry(QueueEntry entry, ExportMode mode)
        {
            List<string> results;
            if (entry.Results.TryGetValue(mode, out results))
            {
                bool alreadyInPlace = entry.IsPhoto && string.Equals(entry.OriginalPath, results[0], StringComparison.OrdinalIgnoreCase);
                entry.Row.SubItems[2].Text = entry.IsPhoto ? (alreadyInPlace ? "已在保存位置" : "已移动")
                    : (mode == ExportMode.Photo ? "照片已导出" : "视频已导出");
                entry.Row.SubItems[3].Text = string.Join("；", results.Select(Path.GetFileName));
                entry.Row.ToolTipText = "原位置：" + entry.OriginalPath + "\n\n保存到：\n" + string.Join("\n", results);
                entry.Row.ForeColor = Color.FromArgb(25, 125, 88);
            }
            else
            {
                entry.Row.SubItems[2].Text = entry.IsPhoto ? "待移动" : "等待导出";
                entry.Row.SubItems[3].Text = "";
                entry.Row.ToolTipText = entry.Path;
                entry.Row.ForeColor = ForeColor;
            }
        }

        private async Task ExportAll()
        {
            if (busy) return;
            string folder;
            try
            {
                if (string.IsNullOrWhiteSpace(output.Text)) throw new IOException("请先选择照片和视频的保存位置。");
                folder = Path.GetFullPath(output.Text.Trim());
                Directory.CreateDirectory(folder);
                string probe = Path.Combine(folder, ".livp-write-" + Guid.NewGuid().ToString("N") + ".tmp");
                using (FileStream stream = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
                output.Text = folder;
            }
            catch (Exception error) { MessageBox.Show(this, "无法保存到这个位置：\n" + error.Message, "请选择保存文件夹", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            ExportMode mode = CurrentMode;
            List<QueueEntry> pending = entries.Where(entry => entry.NeedsProcessing(mode)).ToList();
            if (pending.Count == 0) return;
            SaveOutputFolder(folder);
            lastOutput = folder;
            cancellation = new CancellationTokenSource();
            CancellationToken token = cancellation.Token;
            busy = true;
            SetBusy(true);
            progress.Value = 0;
            int succeeded = 0, failed = 0, extracted = 0, moved = 0, alreadyInPlace = 0;
            bool stopped = false;
            try
            {
                for (int index = 0; index < pending.Count; index++)
                {
                    if (token.IsCancellationRequested) { stopped = true; break; }
                    QueueEntry entry = pending[index];
                    bool isPhoto = entry.IsPhoto;
                    entry.Row.SubItems[2].Text = isPhoto ? "正在移动…" : "正在导出…";
                    entry.Row.SubItems[3].Text = "";
                    entry.Row.ForeColor = ForeColor;
                    entry.Row.EnsureVisible();
                    status.Text = "正在处理 " + (index + 1) + " / " + pending.Count + "：" + Path.GetFileName(entry.Path);
                    int batchIndex = index;
                    Progress<double> reporter = new Progress<double>(delegate(double fraction)
                    {
                        if (busy) progress.Value = Math.Max(progress.Value, Math.Min(1000, (int)(1000D * (batchIndex + fraction) / pending.Count)));
                    });
                    try
                    {
                        List<string> outputs = await Task.Run(() => Exporter.Export(entry.Path, folder, mode, token,
                            delegate(long done, long total) { ((IProgress<double>)reporter).Report(total == 0 ? 0D : (double)done / total); }));
                        entry.Results[mode] = outputs; succeeded++;
                        if (isPhoto)
                        {
                            if (string.Equals(entry.OriginalPath, outputs[0], StringComparison.OrdinalIgnoreCase)) alreadyInPlace++;
                            else moved++;
                            entry.Results[ExportMode.Video] = entry.Results[ExportMode.Photo] = outputs;
                            knownPaths.Remove(entry.Path);
                            entry.Path = outputs[0];
                            knownPaths.Add(entry.Path);
                        }
                        else extracted += outputs.Count;
                        RenderEntry(entry, mode);
                    }
                    catch (OperationCanceledException)
                    {
                        entry.Row.SubItems[2].Text = "已停止";
                        entry.Row.SubItems[3].Text = "可再次点击开始导出；已完成的导出和移动会保留。";
                        stopped = true; break;
                    }
                    catch (Exception error)
                    {
                        failed++;
                        entry.Row.SubItems[2].Text = isPhoto ? "移动失败" : "导出失败";
                        entry.Row.SubItems[3].Text = FriendlyError(error);
                        entry.Row.ToolTipText = entry.Path + "\n\n" + FriendlyError(error);
                        entry.Row.ForeColor = Color.FromArgb(187, 65, 65);
                    }
                    progress.Value = Math.Max(progress.Value, (index + 1) * 1000 / pending.Count);
                }
            }
            finally
            {
                busy = false;
                cancellation.Dispose(); cancellation = null;
                SetBusy(false);
                status.Text = (stopped ? "已停止" : "处理完成") + "：成功 " + succeeded + " 个文件"
                    + (extracted > 0 ? "，导出 " + extracted + (mode == ExportMode.Photo ? " 张照片" : " 段视频") : "")
                    + (moved > 0 ? "，移动 " + moved + " 张照片" : "")
                    + (alreadyInPlace > 0 ? "，" + alreadyInPlace + " 张已在保存位置" : "")
                    + (failed > 0 ? "，失败 " + failed + " 个（见列表提示）" : "") + "。";
            }
        }

        private static string FriendlyError(Exception error)
        {
            if (error is InvalidDataException) return "LIVP 内容无法读取：" + error.Message;
            if (error is FileNotFoundException) return "原文件已移动或删除，请重新添加。";
            if (error is UnauthorizedAccessException) return "无法读取原文件或写入保存位置，请更换文件夹。";
            return error.Message;
        }

        private void SetBusy(bool value)
        {
            addButton.Enabled = addFolderButton.Enabled = browseButton.Enabled = output.Enabled = !value;
            videoMode.Enabled = photoMode.Enabled = !value;
            drop.Enabled = !value;
            cancelButton.Enabled = value;
            UpdateCount();
        }

        private string ReadOutputFolder()
        {
            try
            {
                if (File.Exists(settingsPath))
                {
                    string saved = File.ReadAllText(settingsPath).Trim();
                    if (!string.IsNullOrWhiteSpace(saved) && Path.IsPathRooted(saved)) return saved;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "导出的文件");
        }

        private void SaveOutputFolder(string folder)
        {
            try { Directory.CreateDirectory(Path.GetDirectoryName(settingsPath)); File.WriteAllText(settingsPath, folder); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private void OpenOutputFolder()
        {
            try
            {
                string folder = busy && lastOutput != null ? lastOutput : output.Text.Trim();
                if (!Directory.Exists(folder)) { status.Text = "保存文件夹还不存在，首次导出时会自动创建。"; return; }
                Process.Start(new ProcessStartInfo { FileName = Path.GetFullPath(folder), UseShellExecute = true, Verb = "open" });
            }
            catch (Exception error) { MessageBox.Show(this, error.Message, "无法打开文件夹", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }
    }

    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
            {
                MessageBox.Show(e.Exception.Message, "操作未完成", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            };
            Application.Run(new MainForm(args));
        }
    }
}
