// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Chill Music Manager")]
[assembly: AssemblyVersion("2.0.6.0")]
[assembly: AssemblyFileVersion("2.0.6.0")]

internal sealed class ManagerWindow : Form
{
    readonly string root = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
    readonly ComboBox paths = new MusicComboBox();
    readonly Button suite = new MusicButton();
    readonly Button browse = new MusicButton(), scan = new MusicButton(), install = new MusicButton(), enable = new MusicButton(), disable = new MusicButton(), undo = new MusicButton(), verify = new MusicButton(), export = new MusicButton();
    readonly DataGridView table = new DataGridView();
    readonly Label summary = new Label(), detailTitle = new Label(), footer = new Label();
    readonly TextBox details = new TextBox(), output = new TextBox();
    readonly BackgroundWorker worker = new BackgroundWorker();
    readonly JavaScriptSerializer serializer = new JavaScriptSerializer();
    readonly Label metadata = new Label();
    readonly Label suiteNotice = new Label();
    readonly List<string> suiteBlockers = new List<string>();
    readonly Button toggleNotes = new MusicButton();
    readonly Label usageTitle = new Label();
    readonly Font rowSubFont = new Font("Microsoft YaHei UI", 8F);
    bool notesExpanded;
    string displayedId = "";
    string scannedPath="", jobPath="", jobId="", jobAction="", jobOutput="", previousId="", lastMessage="";
    bool busy, blocked=true;
    Dictionary<string,object> currentStatus;
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window,int attribute,ref int value,int size);
    [DllImport("uxtheme.dll",CharSet=CharSet.Unicode)] static extern int SetWindowTheme(IntPtr window,string subApp,string subId);
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try {int dark=1;if(DwmSetWindowAttribute(Handle,20,ref dark,4)!=0)DwmSetWindowAttribute(Handle,19,ref dark,4);}catch(DllNotFoundException){}catch(EntryPointNotFoundException){}
    }
    internal ManagerWindow(string initialPath, bool render)
    {
        SuspendLayout();
        Text = "放松时光 · 音乐插件管理器";
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Microsoft YaHei UI", 9.5F);
        ForeColor = GameColors.Text;
        BackColor = GameColors.Window;
        ClientSize = new Size(930, 626);
        MinimumSize = new Size(686, 522);
        BuildWindow();
        Load += delegate {
            Rectangle area = Screen.FromControl(this).WorkingArea;
            MinimumSize = new Size(Math.Min(MinimumSize.Width, area.Width), Math.Min(MinimumSize.Height, area.Height));
            Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
        };
        foreach (Control control in new Control[] {paths, details, output, table}) {
            control.HandleCreated += delegate(object sender, EventArgs e) {
                try { SetWindowTheme(((Control)sender).Handle, "DarkMode_Explorer", null); }
                catch (DllNotFoundException) { }
                catch (EntryPointNotFoundException) { }
            };
        }
        foreach(string p in FindGames()) paths.Items.Add(p);
        if(!string.IsNullOrEmpty(initialPath)) paths.Text=initialPath; else if(paths.Items.Count==1) paths.SelectedIndex=0;
        paths.TextChanged+=delegate { if(!busy) {scannedPath="";summary.Text="目录已变化，请点击扫描 / 刷新。";UpdateButtons();} };
        browse.Click+=delegate {using(FolderBrowserDialog dialog=new FolderBrowserDialog()) {dialog.Description="选择包含 Chill With You.exe 的文件夹";if(Directory.Exists(paths.Text))dialog.SelectedPath=paths.Text;if(dialog.ShowDialog(this)==DialogResult.OK)paths.Text=dialog.SelectedPath;}};
        scan.Click+=delegate {Start("Status");}; install.Click+=delegate {Start("Install");};enable.Click+=delegate {Start("Enable");};disable.Click+=delegate {Start("Disable");};undo.Click+=delegate {Start("Undo");};verify.Click+=delegate {Start("Verify");};
        export.Click+=delegate {Start("Export");};
        suite.Click+=delegate {Start("InstallSuite");};
        worker.DoWork+=delegate(object sender,DoWorkEventArgs e) {e.Result=RunBackend(jobAction,jobPath,jobId,jobOutput);};
        worker.RunWorkerCompleted+=delegate(object sender,RunWorkerCompletedEventArgs e) {
            SetBusy(false);
            if(e.Error!=null) {
                if(jobAction=="Status") ClearScan();
                summary.Text="操作未完成，请查看检查结果。";
                Log("未完成："+e.Error.Message);
                return;
            }
            Dictionary<string,object> result=(Dictionary<string,object>)e.Result;
            if(jobAction=="Status") {
                if(Flag(result,"Ok")) {scannedPath=jobPath;currentStatus=result;LoadStatus(result);}
                else {ClearScan();summary.Text="扫描未完成，请查看检查结果。";Log(Value(result,"Message"));}
                return;
            }
            lastMessage=(Flag(result,"Ok")?"完成：":"未完成：")+Value(result,"Message");
            Log(lastMessage);
            if(jobAction=="Verify" || jobAction=="Export")
                summary.Text=Flag(result,"Ok")?(jobAction=="Verify"?"安装包校验完成。":"错误报告已导出。"):"操作未完成，请查看检查结果。";
            else Start("Status");
        };
        FormClosing+=delegate(object sender,FormClosingEventArgs e) {if(busy){e.Cancel=true;MessageBox.Show(this,"正在处理文件，请等操作完成。","音乐插件管理器");}};
        ResumeLayout(true);
        table.RowTemplate.Height = (int)Math.Round(44 * CurrentAutoScaleDimensions.Height / 96F);
        UpdateButtons();
        if(render) {currentStatus=RunBackend("Status",paths.Text,"");scannedPath=paths.Text;LoadStatus(currentStatus);}
        else Shown+=delegate{Start("Status");};
    }
    Label Caption(string text, float size, Color color)
    {
        return new Label { Text = text, Font = new Font(Font.FontFamily, size),
            ForeColor = color, Dock = DockStyle.Fill, Margin = Padding.Empty,
            TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false };
    }

    static TableLayoutPanel Grid(int columns, int rows, Color color)
    {
        TableLayoutPanel panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = columns,
            RowCount = rows, BackColor = color, Margin = Padding.Empty, Padding = Padding.Empty };
        if (rows == 1) panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        return panel;
    }

    static void DrawSectionRule(object sender, PaintEventArgs e)
    {
        Control section = (Control)sender;
        using (Pen line = new Pen(GameColors.Line))
            e.Graphics.DrawLine(line, 0, section.Height - 1, section.Width - 1, section.Height - 1);
    }

    void BuildWindow()
    {
        TableLayoutPanel layout = Grid(1, 4, GameColors.Window);
        layout.Padding = new Padding(18, 0, 18, 12);
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 90));
        Controls.Add(layout);

        TableLayoutPanel header = Grid(3, 1, GameColors.Window);
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 36));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 76));
        header.Controls.Add(new MusicMark { Dock = DockStyle.Fill, Margin = Padding.Empty }, 0, 0);
        header.Controls.Add(Caption("音乐插件管理器", 15F, GameColors.Text), 1, 0);
        Label release = Caption("v" + Assembly.GetExecutingAssembly().GetName().Version.ToString(3), 9F, GameColors.Muted);
        release.TextAlign = ContentAlignment.MiddleRight;
        header.Controls.Add(release, 2, 0);
        header.Paint += DrawSectionRule;
        layout.Controls.Add(header, 0, 0);

        TableLayoutPanel directory = Grid(5, 2, GameColors.Window);
        directory.Margin = new Padding(0, 0, 0, 4);
        directory.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        directory.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        directory.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 75));
        directory.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        directory.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 86));
        directory.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 88));
        directory.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 128));
        directory.Controls.Add(Caption("游戏目录", 10F, GameColors.Muted), 0, 0);
        paths.AccessibleName = "游戏目录";
        paths.DropDownStyle = ComboBoxStyle.DropDown;
        paths.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        paths.Margin = new Padding(0, 0, 6, 0);
        paths.BackColor = GameColors.Inset;
        paths.ForeColor = GameColors.Text;
        directory.Controls.Add(paths, 1, 0);
        AddButton(directory, browse, "选择目录", 2, 0, false);
        AddButton(directory, scan, "扫描 / 刷新", 3, 0, false);
        AddButton(directory, suite, "安装六平台整合", 4, 0, true);
        suite.AccessibleDescription = "安装并启用六个音乐平台、F4 统一入口和 F5 播放倍速";
        suiteNotice.AccessibleName = "六平台整合安装状态";
        suiteNotice.Dock = DockStyle.Fill;
        suiteNotice.Margin = Padding.Empty;
        suiteNotice.TextAlign = ContentAlignment.MiddleLeft;
        suiteNotice.UseMnemonic = false;
        suiteNotice.AutoEllipsis = true;
        directory.Controls.Add(suiteNotice, 0, 1);
        directory.SetColumnSpan(suiteNotice, 5);
        layout.Controls.Add(directory, 0, 1);

        TableLayoutPanel workspace = Grid(2, 1, GameColors.Window);
        workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32));
        workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 68));
        workspace.Controls.Add(BuildLibrary(), 0, 0);
        workspace.Controls.Add(BuildSelection(), 1, 0);
        layout.Controls.Add(workspace, 0, 2);

        TableLayoutPanel diagnostics = Grid(2, 2, GameColors.Window);
        diagnostics.Margin = new Padding(0, 7, 0, 0);
        diagnostics.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        diagnostics.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 123));
        diagnostics.RowStyles.Add(new RowStyle(SizeType.Absolute, 31));
        diagnostics.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        TableLayoutPanel diagHeader = Grid(2, 1, GameColors.Window);
        diagHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 86));
        diagHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        diagHeader.Controls.Add(Caption("检查结果", 11F, GameColors.Text), 0, 0);
        summary.Text = "请选择游戏目录并扫描。";
        summary.Dock = DockStyle.Fill;
        summary.Margin = Padding.Empty;
        summary.AutoEllipsis = true;
        summary.TextAlign = ContentAlignment.MiddleLeft;
        summary.ForeColor = GameColors.Muted;
        diagHeader.Controls.Add(summary, 1, 0);
        diagnostics.Controls.Add(diagHeader, 0, 0);
        AddButton(diagnostics, export, "导出错误报告", 1, 0, false);
        export.AccessibleDescription = "可在游戏运行时导出错误报告。";
        ConfigureText(output, "检查结果", GameColors.Window);
        output.Margin = new Padding(1, 4, 0, 0);
        diagnostics.Controls.Add(output, 0, 1);
        diagnostics.SetColumnSpan(output, 2);
        layout.Controls.Add(diagnostics, 0, 3);
    }

    Control BuildLibrary()
    {
        TableLayoutPanel rail = Grid(1, 2, GameColors.Rail);
        rail.Padding = new Padding(10, 2, 10, 10);
        rail.Margin = new Padding(0, 0, 2, 0);
        rail.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        rail.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        rail.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Label title = Caption("插件列表", 12F, GameColors.Text);
        title.Padding = new Padding(6, 0, 0, 0);
        title.Paint += DrawSectionRule;
        rail.Controls.Add(title, 0, 0);

        table.AccessibleName = "插件列表";
        table.Dock = DockStyle.Fill;
        table.Margin = Padding.Empty;
        table.ReadOnly = true;
        table.AllowUserToAddRows = table.AllowUserToDeleteRows = false;
        table.AllowUserToResizeRows = table.AllowUserToResizeColumns = false;
        table.MultiSelect = false;
        table.RowHeadersVisible = false;
        table.ColumnHeadersVisible = false;
        table.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        table.BackgroundColor = GameColors.Rail;
        table.BorderStyle = BorderStyle.None;
        table.CellBorderStyle = DataGridViewCellBorderStyle.None;
        table.AutoGenerateColumns = false;
        table.ScrollBars = ScrollBars.Vertical;
        table.DefaultCellStyle = new DataGridViewCellStyle {
            BackColor = GameColors.Rail, ForeColor = GameColors.Text,
            SelectionBackColor = GameColors.Selected, SelectionForeColor = GameColors.Text,
            Padding = new Padding(10, 0, 0, 0), Font = Font };
        string[] labels = {"平台", "随包版本", "已装版本", "文件状态", "快捷键"};
        for (int i = 0; i < labels.Length; i++) {
            table.Columns.Add(new DataGridViewTextBoxColumn {
                HeaderText = labels[i], Visible = i == 0,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
                SortMode = DataGridViewColumnSortMode.NotSortable });
        }
        table.CellPainting += PaintLibraryCell;
        table.CurrentCellChanged += delegate { ShowSelected(); };
        rail.Controls.Add(table, 0, 1);
        return rail;
    }

    void PaintLibraryCell(object sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex != 0) return;
        e.Handled = true;
        Graphics g = e.Graphics;
        float scale = g.DpiX / 96F;
        Rectangle cell = e.CellBounds;
        using (Brush rail = new SolidBrush(GameColors.Rail)) g.FillRectangle(rail, cell);
        RectangleF row = new RectangleF(cell.Left + scale, cell.Top + 2 * scale,
            cell.Width - 2 * scale, cell.Height - 4 * scale);
        if (row.Width < 12 || row.Height < 12) return;
        bool selected = (e.State & DataGridViewElementStates.Selected) != 0;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (GraphicsPath shape = GameDrawing.Rounded(row, 5 * scale)) {
            using (Brush card = new SolidBrush(GameColors.Row)) g.FillPath(card, shape);
            if (selected) {
                System.Drawing.Drawing2D.GraphicsState state = g.Save();
                g.SetClip(shape, CombineMode.Intersect);
                RectangleF glow = new RectangleF(row.Left, row.Top, Math.Min(74 * scale, row.Width), row.Height);
                using (LinearGradientBrush tint = new LinearGradientBrush(glow, GameColors.Current, GameColors.Row, 0F))
                    g.FillRectangle(tint, glow);
                g.Restore(state);
                if (table.Focused && ShowFocusCues) {
                    using (Pen focus = new Pen(GameColors.Icon, scale)) g.DrawPath(focus, shape);
                }
            }
        }

        int x = (int)(row.Left + 10 * scale);
        int mid = (int)(row.Top + row.Height / 2);
        int size = Math.Max(5, (int)(9 * scale));
        Dictionary<string, object> item = table.Rows[e.RowIndex].Tag as Dictionary<string, object>;
        if (selected) {
            int[] heights = {size, size / 2, size + size / 3};
            for (int i = 0; i < heights.Length; i++) {
                RectangleF bar = new RectangleF(x + i * 4 * scale, mid + size / 2 - heights[i], 2 * scale, heights[i]);
                GameDrawing.ChromaticBar(g, bar, scale);
            }
        } else {
            using (Pen mark = new Pen(GameColors.Icon, scale)) {
                g.DrawRectangle(mark, x + 1, mid - size / 2, size, size);
                if (Flag(item, "Enabled"))
                    g.DrawLines(mark, new[] {new PointF(x + 3 * scale, mid), new PointF(x + 5 * scale, mid + 2 * scale),
                        new PointF(x + 9 * scale, mid - 3 * scale)});
            }
        }

        int left = x + (int)(23 * scale);
        int right = (int)row.Right - (int)(8 * scale);
        int keyWidth = (int)(38 * scale);
        int half = (int)(row.Height / 2);
        Rectangle name = new Rectangle(left, (int)row.Top + (int)(2 * scale), Math.Max(0, right - left), half);
        Rectangle status = new Rectangle(left, name.Bottom, Math.Max(0, right - keyWidth - left), (int)row.Height - half - (int)(2 * scale));
        Rectangle key = new Rectangle(right - keyWidth, status.Top, keyWidth, status.Height);
        TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        TextRenderer.DrawText(g, Convert.ToString(e.Value), e.CellStyle.Font, name, GameColors.Text, flags);
        TextRenderer.DrawText(g, Value(item, "State"), rowSubFont, status, GameColors.Secondary, flags);
        TextRenderer.DrawText(g, Value(item, "Hotkey"), rowSubFont, key, GameColors.Icon, flags | TextFormatFlags.Right);
    }

    Control BuildSelection()
    {
        TableLayoutPanel panel = Grid(1, 7, GameColors.Surface);
        panel.Padding = new Padding(17, 10, 17, 12);
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 29));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 35));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 35));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));

        detailTitle.Font = new Font(Font.FontFamily, 18F);
        detailTitle.Dock = DockStyle.Fill;
        detailTitle.Margin = Padding.Empty;
        detailTitle.TextAlign = ContentAlignment.MiddleLeft;
        detailTitle.AutoEllipsis = true;
        detailTitle.Paint += DrawSectionRule;
        panel.Controls.Add(detailTitle, 0, 0);

        metadata.Dock = DockStyle.Fill;
        metadata.Margin = Padding.Empty;
        metadata.TextAlign = ContentAlignment.MiddleLeft;
        metadata.ForeColor = GameColors.Secondary;
        metadata.AutoEllipsis = true;
        panel.Controls.Add(metadata, 0, 1);
        TableLayoutPanel usageHeader = Grid(2, 1, GameColors.Surface);
        usageHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        usageHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 111));
        usageTitle.Text = "游戏内使用";
        usageTitle.Dock = DockStyle.Fill;
        usageTitle.Margin = Padding.Empty;
        usageTitle.TextAlign = ContentAlignment.MiddleLeft;
        usageTitle.ForeColor = GameColors.Text;
        usageHeader.Controls.Add(usageTitle, 0, 0);
        AddButton(usageHeader, toggleNotes, "展开完整说明", 1, 0, false);
        toggleNotes.Click += delegate {
            notesExpanded = !notesExpanded;
            ShowSelected();
        };
        panel.Controls.Add(usageHeader, 0, 2);
        ConfigureText(details, "当前插件使用说明", GameColors.Surface);
        details.Margin = new Padding(0, 5, 0, 6);
        panel.Controls.Add(details, 0, 3);

        TableLayoutPanel actions = Grid(3, 2, GameColors.Surface);
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30));
        actions.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        actions.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        AddButton(actions, install, "安装 / 修复", 0, 0, true);
        install.AccessibleDescription = "安装或修复至随包版本";
        actions.SetColumnSpan(install, 2);
        AddButton(actions, verify, "校验安装包", 2, 0, false);
        AddButton(actions, undo, "撤回上次操作", 0, 1, false);
        AddButton(actions, enable, "重新启用", 1, 1, false);
        AddButton(actions, disable, "停用", 2, 1, false);
        panel.Controls.Add(actions, 0, 4);
        panel.SetRowSpan(actions, 2);
        footer.Text = "修改插件前请先退出游戏。";
        footer.Dock = DockStyle.Fill;
        footer.Margin = Padding.Empty;
        footer.ForeColor = GameColors.Muted;
        footer.TextAlign = ContentAlignment.BottomLeft;
        footer.AutoEllipsis = true;
        panel.Controls.Add(footer, 0, 6);
        return panel;
    }

    static void ConfigureText(TextBox field, string name, Color background)
    {
        field.AccessibleName = name;
        field.Dock = DockStyle.Fill;
        field.Multiline = true;
        field.ReadOnly = true;
        field.WordWrap = true;
        field.BorderStyle = BorderStyle.None;
        field.ScrollBars = ScrollBars.Vertical;
        field.BackColor = background;
        field.ForeColor = GameColors.Muted;
    }

    static void AddButton(TableLayoutPanel layout, Button button, string caption, int column, int row, bool primary)
    {
        button.Text = caption;
        button.Dock = DockStyle.Fill;
        button.Margin = new Padding(0, 2, 4, 2);
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 0;
        button.UseVisualStyleBackColor = false;
        button.Cursor = Cursors.Hand;
        button.BackColor = primary ? GameColors.Selected : layout.BackColor;
        button.ForeColor = GameColors.Text;
        ((MusicButton)button).Primary = primary;
        layout.Controls.Add(button, column, row);
    }

    static string Value(Dictionary<string,object> obj,string key) {object value;return obj!=null&&obj.TryGetValue(key,out value)&&value!=null?Convert.ToString(value):"";}
    static bool Flag(Dictionary<string,object> obj,string key) {object value;return obj!=null&&obj.TryGetValue(key,out value)&&value is bool&&(bool)value;}
    static IEnumerable<object> Items(Dictionary<string,object> obj,string key) {object value;if(obj!=null&&obj.TryGetValue(key,out value)&&value is IEnumerable&&!(value is string)) foreach(object x in (IEnumerable)value) yield return x;}
    Dictionary<string,object> Selected() {return table.CurrentRow==null?null:table.CurrentRow.Tag as Dictionary<string,object>;}
    void ClearScan()
    {
        scannedPath = "";
        currentStatus = null;
        suiteBlockers.Clear();
        blocked = true;
        table.Rows.Clear();
        ShowSelected();
    }
    void LoadStatus(Dictionary<string,object> status) {
        if(!Flag(status,"Ok")) {Log(Value(status,"Message"));return;}
        previousId=Selected()==null?previousId:Value(Selected(),"Id");table.Rows.Clear();int active=0,stopped=0;
        foreach(object item in Items(status,"Plugins")) {
            Dictionary<string,object> p=(Dictionary<string,object>)item;
            int n=table.Rows.Add(Value(p,"Name"),Value(p,"Version"),string.IsNullOrEmpty(Value(p,"InstalledVersion"))?"—":Value(p,"InstalledVersion"),Value(p,"State"),Value(p,"Hotkey"));table.Rows[n].Tag=p;
            if(Flag(p,"Enabled")) active++;else if(Flag(p,"Disabled")) stopped++;
            table.Rows[n].Cells[0].ToolTipText = Value(p, "Name") + " · " + Value(p, "State") + " · " + Value(p, "Hotkey");
        }
        object diagObject;
        status.TryGetValue("Diagnostics", out diagObject);
        var diag = diagObject as Dictionary<string,object>;
        suiteBlockers.Clear();
        if (diag == null) suiteBlockers.Add("未取得目录检查结果，请重新扫描。");
        foreach (object reason in Items(diag, "Blockers")) suiteBlockers.Add(Convert.ToString(reason));
        blocked = suiteBlockers.Count > 0;
        AddSuiteModuleBlockers(suiteBlockers, Items(status, "Plugins"));
        var diagText = new StringBuilder();
        foreach (string reason in suiteBlockers) diagText.AppendLine("整合安装需处理 · " + reason);
        foreach (object message in Items(diag, "Messages")) diagText.AppendLine(Convert.ToString(message));
        output.Text = diagText.ToString();
        if(!string.IsNullOrEmpty(lastMessage))Log(lastMessage);
        summary.Text=table.Rows.Count+" 个插件  ·  "+active+" 个启用  ·  "+stopped+" 个停用"+(suiteBlockers.Count>0?"  ·  有待处理事项":"");
        foreach(DataGridViewRow row in table.Rows)if(Value((Dictionary<string,object>)row.Tag,"Id")==previousId){table.CurrentCell=row.Cells[0];break;}
        ShowSelected();
    }
    void ShowSelected()
    {
        Dictionary<string,object> plugin = Selected();
        string id = Value(plugin, "Id");
        if (id != displayedId) {
            displayedId = id;
            notesExpanded = false;
        }
        toggleNotes.Enabled = plugin != null;
        toggleNotes.Text = notesExpanded ? "收起完整说明" : "展开完整说明";
        usageTitle.Text = notesExpanded ? "完整说明" : "游戏内使用";
        details.AccessibleName = notesExpanded ? "完整插件说明" : "游戏内入口和用途";
        details.ScrollBars = notesExpanded ? ScrollBars.Vertical : ScrollBars.None;
        if (plugin == null) {
            detailTitle.Text = "选择一个插件";
            metadata.Text = "";
            details.Clear();
            UpdateButtons();
            return;
        }
        detailTitle.Text = Value(plugin, "Name");
        string installed = Value(plugin, "InstalledVersion");
        metadata.Text = "随包  " + Value(plugin, "Version") + "     已装  " +
            (string.IsNullOrEmpty(installed) ? "—" : installed) + "     " + Value(plugin, "State");
        if (notesExpanded) {
            StringBuilder text = new StringBuilder(Value(plugin, "Hint").Replace("。 ", "。" + Environment.NewLine));
            foreach (object note in Items(plugin, "Notes"))
                text.AppendLine().Append(Convert.ToString(note));
            if (Flag(plugin, "CanUndo"))
                text.AppendLine().Append("可撤回这个插件最近一次由管理器完成的操作，共享框架会保留。");
            details.Text = text.ToString();
        } else {
            string hotkey = Value(plugin, "Hotkey");
            string entry = hotkey == "自动" ? "在游戏播放音轨时自动运行。" : "在游戏内按 " + hotkey + " 打开" + Value(plugin, "Name") + "。";
            string purpose = Value(plugin, "Hint").Split('。')[0];
            if (id == "netease") purpose = "扫码登录后，选择网易云歌单，在游戏内播放";
            else if (id == "qqofficial") {
                entry = "在游戏内按 " + hotkey + " 打开 QQ 音乐选歌面板。";
                purpose = "选中歌曲后，由 QQ 音乐官方播放页播放";
            }
            else if (id == "progress") purpose = "按音轨保存播放进度，下次点播时从上次的位置继续";
            else if (id == "speed") purpose = "将歌曲速度调为 0.5× 至 2×，切歌或重启后沿用设置";
            string conflict = Value(plugin, "Conflict");
            details.Text = entry + Environment.NewLine + purpose + "。" +
                (string.IsNullOrEmpty(conflict) ? "" : Environment.NewLine + conflict);
        }
        UpdateButtons();
    }

    void UpdateButtons() {Dictionary<string,object> p=Selected();bool ready=!busy&&p!=null&&scannedPath==paths.Text.Trim().TrimEnd('\\')&&!string.IsNullOrEmpty(scannedPath);
        bool compatible=ready&&string.IsNullOrEmpty(Value(p,"Conflict"));
        UpdateSuiteButton();
        install.Enabled=compatible&&!blocked&&Flag(p,"PackageOk")&&!Flag(p,"NewerInstalled");enable.Enabled=compatible&&!blocked&&Flag(p,"Disabled")&&!Flag(p,"Enabled")&&!Flag(p,"NeedsRepair")&&Flag(p,"PackageOk")&&!Flag(p,"NewerInstalled");disable.Enabled=ready&&Flag(p,"Enabled");undo.Enabled=ready&&Flag(p,"CanUndo");verify.Enabled=!busy&&p!=null;export.Enabled=!busy&&!string.IsNullOrEmpty(scannedPath)&&scannedPath==paths.Text.Trim().TrimEnd('\\');scan.Enabled=browse.Enabled=paths.Enabled=!busy;}
    protected override void Dispose(bool disposing)
    {
        if (disposing) rowSubFont.Dispose();
        base.Dispose(disposing);
    }
    void UpdateSuiteButton()
    {
        string path = paths.Text.Trim().TrimEnd('\\');
        string reason;
        if (busy) reason = jobAction == "Status" ? "正在扫描，请稍候。" :
            jobAction == "InstallSuite" ? "正在安装六个平台和音乐入口，请稍候。" : "请等待当前操作完成。";
        else if (path.Length == 0) reason = "请先选择游戏目录并扫描。";
        else if (path != scannedPath || currentStatus == null) reason = "请点击「扫描 / 刷新」检查当前目录。";
        else if (suiteBlockers.Count > 0) reason =
            (suiteBlockers.Count > 1 ? "共 " + suiteBlockers.Count + " 项需处理，详见检查结果。 " : "") + suiteBlockers[0];
        else if (Selected() == null || blocked) reason = "未取得完整的插件列表，请重新扫描。";
        else reason = "";

        suite.Enabled = reason.Length == 0;
        suiteNotice.Text = "整合安装 · " + (suite.Enabled ? "已就绪，可以安装六个平台、F4 入口和播放倍速。" : reason);
        suiteNotice.ForeColor = suite.Enabled ? GameColors.Cyan : GameColors.Secondary;
    }

    static void AddSuiteModuleBlockers(List<string> reasons, IEnumerable<object> plugins)
    {
        var required = new Dictionary<string,string> {
            {"hub", "音乐平台入口"}, {"netease", "网易云音乐"}, {"qqofficial", "QQ 音乐"},
            {"kugou", "酷狗音乐"}, {"bilibili", "B 站音频"}, {"ximalaya", "喜马拉雅"},
            {"saltplayer", "椒盐 / 本地音乐"}, {"speed", "播放倍速"}
        };
        foreach (object plugin in plugins) {
            var item = plugin as Dictionary<string,object>;
            string id = Value(item, "Id");
            if (!required.ContainsKey(id)) continue;
            string name = required[id];
            required.Remove(id);
            if (!Flag(item, "PackageOk"))
                reasons.Add(name + "的安装包校验失败，请重新完整解压整合包。");
            string conflict = Value(item, "Conflict");
            if (conflict.Length > 0) reasons.Add(conflict);
            if (Flag(item, "NewerInstalled"))
                reasons.Add(name + "已装 " + Value(item, "InstalledVersion") + "，高于随包 " +
                    Value(item, "Version") + "，请使用相应版本的整合包。");
        }
        foreach (string missing in required.Values)
            reasons.Add("清单中缺少" + missing + "模块，请重新完整解压整合包并扫描。");
    }
    void SetBusy(bool value) {busy=value;UseWaitCursor=value;UpdateButtons();}
    void Log(string message) {output.AppendText(Environment.NewLine+message+Environment.NewLine);output.SelectionStart=output.TextLength;output.ScrollToCaret();}
    void Start(string action) {
        if(busy)return;Dictionary<string,object> p=Selected();jobPath=paths.Text.Trim().TrimEnd('\\');
        if(action!="Status"&&action!="Export"&&p==null)return;
        if(action!="Status"&&action!="Verify"&&(jobPath!=scannedPath||string.IsNullOrEmpty(jobPath))){Log("请先扫描当前游戏目录。");return;}
        jobOutput="";
        if(action=="Export")using(SaveFileDialog dialog=new SaveFileDialog()){dialog.Title="导出错误报告";dialog.Filter="错误报告 (*.zip)|*.zip";dialog.FileName="ChillMusic-Report-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".zip";dialog.OverwritePrompt=true;if(dialog.ShowDialog(this)!=DialogResult.OK)return;jobOutput=dialog.FileName;}
        jobAction=action;jobId=p==null || action=="InstallSuite"?"":Value(p,"Id");SetBusy(true);summary.Text=action=="Status"?"正在扫描插件文件与共享框架…":action=="InstallSuite"?"正在安装六个平台和音乐入口…":"正在处理，请稍候…";worker.RunWorkerAsync();
    }
    static string Quote(string arg) {
        StringBuilder result=new StringBuilder("\"");int slashes=0;
        foreach(char c in arg){if(c=='\\'){slashes++;continue;}if(c=='\"'){result.Append('\\',slashes*2+1);result.Append(c);}else{result.Append('\\',slashes);result.Append(c);}slashes=0;}
        result.Append('\\',slashes*2);return result.Append('"').ToString();
    }
    Dictionary<string,object> RunBackend(string action,string game,string id,string destination="") {
        string engine=Path.Combine(root,"Manager.ps1");if(!File.Exists(engine))throw new IOException("缺少 Manager.ps1，请完整解压管理器包。");
        string shell=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),@"System32\WindowsPowerShell\v1.0\powershell.exe");
        string arguments="-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "+Quote(engine)+" -Action "+Quote(action);
        if(!string.IsNullOrEmpty(game))arguments+=" -GameDirectory "+Quote(Path.GetFullPath(game));if(!string.IsNullOrEmpty(id))arguments+=" -Id "+Quote(id);
        if(!string.IsNullOrEmpty(destination))arguments+=" -OutputPath "+Quote(destination);
        ProcessStartInfo info=new ProcessStartInfo(shell,arguments){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=root,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
        info.EnvironmentVariables["PSModulePath"]=Path.Combine(Path.GetDirectoryName(shell),"Modules");
        using(Process process=new Process()){process.StartInfo=info;process.Start();System.Threading.Tasks.Task<string> err=process.StandardError.ReadToEndAsync();string text=process.StandardOutput.ReadToEnd();process.WaitForExit();string error=err.Result;
            try {return serializer.Deserialize<Dictionary<string,object>>(text.Trim());}catch{throw new IOException(string.IsNullOrWhiteSpace(error)?"管理器未返回有效结果，请检查安装包是否完整。":error);}}
    }
    internal static IEnumerable<string> FindGames() {
        HashSet<string> roots=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(RegistryKey hive in new[]{Registry.CurrentUser,Registry.LocalMachine})foreach(string name in new[]{@"Software\Valve\Steam",@"Software\WOW6432Node\Valve\Steam"})
            using(RegistryKey key=hive.OpenSubKey(name)){if(key==null)continue;foreach(string valueName in new[]{"SteamPath","InstallPath"}){string value=key.GetValue(valueName) as string;if(!string.IsNullOrEmpty(value))roots.Add(value);}}
        HashSet<string> libraries=new HashSet<string>(roots,StringComparer.OrdinalIgnoreCase);
        foreach(string steam in roots){string file=Path.Combine(steam,@"steamapps\libraryfolders.vdf");if(File.Exists(file))foreach(Match m in Regex.Matches(File.ReadAllText(file),"\"path\"\\s+\"([^\"]+)\""))libraries.Add(m.Groups[1].Value.Replace(@"\\",@"\"));}
        HashSet<string> found=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(string library in libraries){string folder="Chill with You Lo-Fi Story",manifest=Path.Combine(library,@"steamapps\appmanifest_3548580.acf");if(File.Exists(manifest)){Match m=Regex.Match(File.ReadAllText(manifest),"\"installdir\"\\s+\"([^\"]+)\"");if(m.Success)folder=m.Groups[1].Value;}
            string path=Path.GetFullPath(Path.Combine(library,@"steamapps\common",folder));if(File.Exists(Path.Combine(path,"Chill With You.exe"))&&Directory.Exists(Path.Combine(path,@"Chill With You_Data\Managed")))found.Add(path);}
        return found;
    }
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [STAThread] static int Main(string[] args) {
        try {string game="",render="";for(int i=0;i<args.Length;i++){if(args[i]=="--game"&&i+1<args.Length)game=args[++i];else if(args[i]=="--render"&&i+1<args.Length)render=args[++i];else throw new ArgumentException("不支持的启动参数。");}
            SetProcessDPIAware();
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            using(ManagerWindow window=new ManagerWindow(game,!string.IsNullOrEmpty(render)))
            {
                if(!string.IsNullOrEmpty(render))
                {
                    // Render the verified fixture state without exposing the operator's local path.
                    window.paths.Text=@"C:\Games\Chill with You Lo-Fi Story";
                    window.scannedPath=window.paths.Text;
                    window.LoadStatus(window.currentStatus);
                    window.ShowInTaskbar=false;window.Opacity=0;window.Show();Application.DoEvents();
                    window.ActiveControl=window.table;window.paths.SelectionLength=0;Application.DoEvents();
                    using(Bitmap bitmap=new Bitmap(window.Width,window.Height))
                    {window.DrawToBitmap(bitmap,new Rectangle(0,0,bitmap.Width,bitmap.Height));bitmap.Save(render,ImageFormat.Png);}
                    File.WriteAllText(render+".json",window.serializer.Serialize(new {Status=window.currentStatus,InstallEnabled=window.install.Enabled,DisableEnabled=window.disable.Enabled,UndoEnabled=window.undo.Enabled,ExportEnabled=window.export.Enabled,ExportVisible=window.export.Right<=window.export.Parent.ClientSize.Width}),Encoding.UTF8);
                    window.Close();
                }
                else Application.Run(window);
            }
            return 0;
        }catch(Exception e){if(Array.IndexOf(args,"--render")>=0){Console.Error.WriteLine(e.ToString());return 1;}MessageBox.Show(e.Message,"Chill 音乐插件管理器",MessageBoxButtons.OK,MessageBoxIcon.Error);return 1;}
    }
}

internal static class GameColors
{
    internal static readonly Color Window = Color.FromArgb(22, 25, 42);
    internal static readonly Color Rail = Color.FromArgb(28, 31, 48);
    internal static readonly Color Surface = Color.FromArgb(36, 37, 57);
    internal static readonly Color Inset = Color.FromArgb(21, 25, 42);
    internal static readonly Color Row = Color.FromArgb(44, 41, 70);
    internal static readonly Color Selected = Color.FromArgb(65, 62, 87);
    internal static readonly Color Current = Color.FromArgb(112, 66, 67);
    internal static readonly Color Text = Color.FromArgb(252, 252, 252);
    internal static readonly Color Muted = Color.FromArgb(198, 197, 218);
    internal static readonly Color Secondary = Color.FromArgb(213, 211, 227);
    internal static readonly Color Icon = Color.FromArgb(153, 153, 190);
    internal static readonly Color Line = Color.FromArgb(99, 99, 126);
    internal static readonly Color Cyan = Color.FromArgb(106, 230, 231);
    internal static readonly Color Pink = Color.FromArgb(232, 102, 171);
}

internal static class GameDrawing
{
    internal static GraphicsPath Rounded(RectangleF bounds, float radius)
    {
        float d = Math.Max(1, Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height)));
        GraphicsPath path = new GraphicsPath();
        path.AddArc(bounds.Left, bounds.Top, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Top, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    internal static void ChromaticBar(Graphics g, RectangleF bar, float offset)
    {
        using (Brush cyan = new SolidBrush(GameColors.Cyan))
        using (Brush pink = new SolidBrush(GameColors.Pink))
        using (Brush white = new SolidBrush(GameColors.Text)) {
            g.FillRectangle(cyan, bar.X - offset, bar.Y, bar.Width, bar.Height);
            g.FillRectangle(pink, bar.X + offset, bar.Y, bar.Width, bar.Height);
            g.FillRectangle(white, bar);
        }
    }
}

internal sealed class MusicMark : Control
{
    internal MusicMark() { SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float scale = g.DpiX / 96F;
        float top = (Height - 25 * scale) / 2;
        g.TranslateTransform(0, top);
        g.ScaleTransform(scale, scale);
        using (Pen rim = new Pen(GameColors.Line, 1.2F)) g.DrawEllipse(rim, 1, 1, 23, 23);
        Color[] colors = {GameColors.Cyan, GameColors.Pink, GameColors.Text};
        float[] offset = {-0.9F, 0.9F, 0};
        for (int i = 0; i < colors.Length; i++) {
            float dx = offset[i];
            using (Pen note = new Pen(colors[i], 1.5F))
            using (Brush dot = new SolidBrush(colors[i])) {
                g.DrawLines(note, new[] {new PointF(10 + dx, 16), new PointF(10 + dx, 8),
                    new PointF(16 + dx, 7), new PointF(16 + dx, 15)});
                g.FillEllipse(dot, 7 + dx, 14, 4, 3);
                g.FillEllipse(dot, 13 + dx, 13, 4, 3);
            }
        }
    }
}

internal sealed class MusicButton : Button
{
    internal bool Primary;
    bool hover, down;
    internal MusicButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(Parent.BackColor);
        if (Width < 5 || Height < 5) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float scale = g.DpiX / 96F;
        Color fill = !Enabled ? Parent.BackColor : down ? GameColors.Row : hover ? GameColors.Selected : BackColor;
        Color edge = !Enabled ? Color.FromArgb(75, 75, 95) : Primary || Focused ? GameColors.Secondary : GameColors.Line;
        RectangleF area = new RectangleF(scale, scale, Width - 2 * scale - 1, Height - 2 * scale - 1);
        using (GraphicsPath shape = GameDrawing.Rounded(area, Math.Min(12 * scale, Height / 2F)))
        using (Brush brush = new SolidBrush(fill))
        using (Pen line = new Pen(edge, Focused && ShowFocusCues ? 2 * scale : scale)) {
            g.FillPath(brush, shape);
            g.DrawPath(line, shape);
        }
        if (Primary && Enabled) {
            RectangleF left = new RectangleF(area.Left, area.Top, 20 * scale, area.Height);
            RectangleF right = new RectangleF(area.Right - 20 * scale, area.Top, 20 * scale, area.Height);
            using (Pen cyan = new Pen(GameColors.Cyan, 1.2F * scale)) g.DrawArc(cyan, left, 137, 80);
            using (Pen pink = new Pen(GameColors.Pink, 1.2F * scale)) g.DrawArc(pink, right, -42, 80);
        }
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, Enabled ? ForeColor : GameColors.Icon,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
            TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
    }
}

internal sealed class MusicComboBox : ComboBox
{
    internal MusicComboBox() { FlatStyle = FlatStyle.Flat; DrawMode = DrawMode.OwnerDrawFixed; }
    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        bool selected = (e.State & DrawItemState.Selected) != 0;
        using (Brush fill = new SolidBrush(selected ? GameColors.Selected : GameColors.Inset))
            e.Graphics.FillRectangle(fill, e.Bounds);
        if (e.Index >= 0)
            TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), Font, e.Bounds, ForeColor,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        e.DrawFocusRectangle();
    }
}
