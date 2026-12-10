using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DbUpdater
{
    public class MainForm : Form
    {
        private AppSettings settings;
        private ReleaseStore releases;
        private bool busy;
        private bool suppressClientEvents;

        // ---- تبويب الإصدارات
        private TextBox txtMasterServer, txtMasterDb, txtMasterUser, txtMasterPass;
        private CheckBox chkMasterWindows;
        private TextBox txtReleasesFolder, txtNewVersion, txtNewNotes;
        private ListView lvReleases;

        // ---- تبويب تحديث عميل
        private ComboBox cboClients, cboSource;
        private TextBox txtClientName, txtClientServer, txtClientDb, txtClientUser, txtClientPass;
        private CheckBox chkClientWindows, chkBackup, chkDropMissing;
        private Label lblClientStatus;
        private Button btnOpenScript;

        // ---- مشترك
        private TabControl tabs;
        private TextBox txtLog;
        private ProgressBar progressBar;
        private Label lblStatus;

        // ---- حالة العميل الحالي
        private string checkedClientKey;   // العميل اللي اتعمله فحص
        private string clientVersion;      // الإصدار المتسجل عنده (null = مالوش رقم)
        private PreparedScript prepared;   // آخر سكريبت اتجهز

        private static readonly Color OkColor = Color.FromArgb(0, 120, 60);
        private static readonly Color WarnColor = Color.FromArgb(190, 90, 0);

        private class PreparedScript
        {
            public string ClientKey;
            public string FromVersion;   // null = مقارنة كاملة
            public string ToVersion;
            public string Path;
            public string Script;
            public bool DropMissing;
            public List<string> Warnings;
        }

        private class SourceItem
        {
            public string Version;       // null = مقارنة كاملة مع داتابيس العميل
            public string Text;
            public override string ToString() { return Text; }
        }

        public MainForm()
        {
            Text = "DbUpdater - تحديث داتابيس العملاء";
            Font = new Font("Segoe UI", 9.75f);
            RightToLeft = RightToLeft.Yes;
            RightToLeftLayout = true;
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(1020, 730);
            MinimumSize = new Size(860, 620);

            BuildUi();

            Load += MainForm_Load;
            FormClosing += MainForm_FormClosing;
        }

        // =====================================================================
        //  بناء الشاشة
        // =====================================================================

        private void BuildUi()
        {
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(8) };
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 64));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 36));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            Controls.Add(root);

            tabs = new TabControl { Dock = DockStyle.Fill, RightToLeftLayout = true };
            tabs.TabPages.Add(BuildClientTab());
            tabs.TabPages.Add(BuildReleasesTab());
            root.Controls.Add(tabs, 0, 0);

            var logGroup = new GroupBox { Text = "السجل", Dock = DockStyle.Fill };
            txtLog = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Dock = DockStyle.Fill,
                BackColor = SystemColors.Window,
                Font = new Font("Segoe UI", 9f)
            };
            logGroup.Controls.Add(txtLog);
            root.Controls.Add(logGroup, 0, 1);

            var status = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new Padding(0) };
            status.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            status.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 280));
            lblStatus = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Text = "جاهز" };
            progressBar = new ProgressBar { Dock = DockStyle.Fill, Visible = false, RightToLeftLayout = true, MarqueeAnimationSpeed = 30 };
            status.Controls.Add(lblStatus, 0, 0);
            status.Controls.Add(progressBar, 1, 0);
            root.Controls.Add(status, 0, 2);
        }

        private TabPage BuildClientTab()
        {
            var page = new TabPage("تحديث عميل") { Padding = new Padding(6), AutoScroll = true };
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 135));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            page.Controls.Add(layout);

            // --- العملاء المحفوظين
            var bar = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
            cboClients = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
            cboClients.SelectedIndexChanged += CboClients_SelectedIndexChanged;
            bar.Controls.Add(Lbl("العملاء المحفوظين:"));
            bar.Controls.Add(cboClients);
            bar.Controls.Add(Btn("عميل جديد", BtnClientNew_Click));
            bar.Controls.Add(Btn("حفظ بيانات العميل", BtnClientSave_Click));
            bar.Controls.Add(Btn("حذف", BtnClientDelete_Click));
            layout.Controls.Add(bar, 0, 0);

            // --- بيانات الاتصال
            var connGroup = new GroupBox { Text = "بيانات الاتصال بداتابيس العميل", Dock = DockStyle.Fill };
            var g = NewGrid(4);
            txtClientName = new TextBox();
            txtClientServer = new TextBox();
            txtClientDb = new TextBox();
            txtClientUser = new TextBox();
            txtClientPass = new TextBox { UseSystemPasswordChar = true };
            chkClientWindows = new CheckBox { Text = "دخول بـ Windows Authentication", AutoSize = true };
            chkClientWindows.CheckedChanged += (s, e) => UpdateAuthFields(chkClientWindows, txtClientUser, txtClientPass);
            AddRow(g, Lbl("اسم العميل:"), txtClientName, Lbl("السيرفر:"), txtClientServer);
            AddRow(g, Lbl("الداتابيس:"), txtClientDb, null, chkClientWindows);
            AddRow(g, Lbl("اليوزر:"), txtClientUser, Lbl("الباسورد:"), txtClientPass);
            connGroup.Controls.Add(g);
            layout.Controls.Add(connGroup, 0, 1);

            // --- التحديث
            var updGroup = new GroupBox { Text = "التحديث", Dock = DockStyle.Fill };
            var u = NewGrid(2);
            lblClientStatus = new Label { AutoSize = true, Margin = new Padding(3, 9, 3, 3), Font = new Font("Segoe UI", 9.75f, FontStyle.Bold) };
            AddRow(u, Btn("1) فحص العميل", BtnCheckClient_Click), lblClientStatus);

            cboSource = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            cboSource.SelectedIndexChanged += (s, e) => { prepared = null; UpdateOpenScriptButton(); };
            AddRow(u, Lbl("المقارنة من:"), cboSource);

            chkBackup = new CheckBox { Text = "خد backup للداتابيس قبل التحديث (منصوح بيه)", Checked = true, AutoSize = true };
            chkDropMissing = new CheckBox { Text = "احذف عند العميل الحاجات اللي اتشالت من الداتابيس الأصلية (procedures / views / جداول فاضية...)", AutoSize = true };
            chkDropMissing.CheckedChanged += (s, e) => { prepared = null; UpdateOpenScriptButton(); };
            AddRow(u, null, chkBackup);
            AddRow(u, null, chkDropMissing);

            var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Dock = DockStyle.Fill };
            buttons.Controls.Add(Btn("2) تجهيز السكريبت", BtnGenerate_Click));
            var btnUpdate = Btn("3) تحديث العميل", BtnUpdate_Click);
            btnUpdate.Font = new Font("Segoe UI", 9.75f, FontStyle.Bold);
            buttons.Controls.Add(btnUpdate);
            btnOpenScript = Btn("فتح السكريبت", BtnOpenScript_Click);
            btnOpenScript.Enabled = false;
            buttons.Controls.Add(btnOpenScript);
            buttons.Controls.Add(Btn("فولدر السكريبتات", (s, e) => OpenFolder(AppPaths.ScriptsDir)));
            buttons.Controls.Add(Btn("سجل التحديثات", BtnHistory_Click));
            AddRow(u, null, buttons);

            updGroup.Controls.Add(u);
            layout.Controls.Add(updGroup, 0, 2);

            ResetClientState();
            return page;
        }

        private TabPage BuildReleasesTab()
        {
            var page = new TabPage("الإصدارات") { Padding = new Padding(6), AutoScroll = true };
            var split = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
            split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 56));
            split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 44));
            page.Controls.Add(split);

            var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Margin = new Padding(0) };
            left.RowStyles.Add(new RowStyle(SizeType.Absolute, 165));
            left.RowStyles.Add(new RowStyle(SizeType.Absolute, 70));
            left.RowStyles.Add(new RowStyle(SizeType.Absolute, 130));
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            split.Controls.Add(left, 0, 0);

            // --- الداتابيس الأصلية
            var masterGroup = new GroupBox { Text = "الداتابيس الأصلية (اللي بنطلّع منها الإصدارات)", Dock = DockStyle.Fill };
            var g = NewGrid(4);
            txtMasterServer = new TextBox();
            txtMasterDb = new TextBox();
            txtMasterUser = new TextBox();
            txtMasterPass = new TextBox { UseSystemPasswordChar = true };
            chkMasterWindows = new CheckBox { Text = "دخول بـ Windows Authentication", AutoSize = true };
            chkMasterWindows.CheckedChanged += (s, e) => UpdateAuthFields(chkMasterWindows, txtMasterUser, txtMasterPass);
            AddRow(g, Lbl("السيرفر:"), txtMasterServer, Lbl("الداتابيس:"), txtMasterDb);
            AddRow(g, null, chkMasterWindows);
            g.SetColumnSpan(chkMasterWindows, 3);
            AddRow(g, Lbl("اليوزر:"), txtMasterUser, Lbl("الباسورد:"), txtMasterPass);
            var masterButtons = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            masterButtons.Controls.Add(Btn("اختبار الاتصال", BtnTestMaster_Click));
            masterButtons.Controls.Add(Btn("حفظ", BtnSaveMaster_Click));
            AddRow(g, null, masterButtons);
            g.SetColumnSpan(masterButtons, 3);
            masterGroup.Controls.Add(g);
            left.Controls.Add(masterGroup, 0, 0);

            // --- فولدر الإصدارات
            var folderGroup = new GroupBox { Text = "فولدر الإصدارات (ممكن يكون على فلاشة أو فولدر مشترك)", Dock = DockStyle.Fill };
            var fg = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Padding = new Padding(4) };
            fg.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            fg.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            fg.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            txtReleasesFolder = new TextBox { ReadOnly = true, Dock = DockStyle.Fill, RightToLeft = RightToLeft.No };
            fg.Controls.Add(txtReleasesFolder, 0, 0);
            fg.Controls.Add(Btn("تغيير...", BtnBrowseFolder_Click), 1, 0);
            fg.Controls.Add(Btn("فتح", (s, e) => OpenFolder(releases == null ? settings.ReleasesFolder : releases.Folder)), 2, 0);
            folderGroup.Controls.Add(fg);
            left.Controls.Add(folderGroup, 0, 1);

            // --- إصدار جديد
            var newGroup = new GroupBox { Text = "إصدار جديد", Dock = DockStyle.Fill };
            var ng = NewGrid(2);
            txtNewVersion = new TextBox { RightToLeft = RightToLeft.No };
            txtNewNotes = new TextBox();
            AddRow(ng, Lbl("رقم الإصدار:"), txtNewVersion);
            AddRow(ng, Lbl("ملاحظات:"), txtNewNotes);
            AddRow(ng, null, Btn("طلّع إصدار جديد من الداتابيس الأصلية", BtnNewRelease_Click));
            newGroup.Controls.Add(ng);
            left.Controls.Add(newGroup, 0, 2);

            // --- قائمة الإصدارات
            var listGroup = new GroupBox { Text = "الإصدارات المحفوظة (الأحدث فوق)", Dock = DockStyle.Fill };
            lvReleases = new ListView
            {
                View = View.Details,
                FullRowSelect = true,
                GridLines = true,
                HideSelection = false,
                Dock = DockStyle.Fill,
                RightToLeftLayout = true
            };
            lvReleases.Columns.Add("الإصدار", 110);
            lvReleases.Columns.Add("التاريخ", 125);
            lvReleases.Columns.Add("ملاحظات", 175);
            listGroup.Controls.Add(lvReleases);
            split.Controls.Add(listGroup, 1, 0);

            return page;
        }

        private static TableLayoutPanel NewGrid(int columns)
        {
            var g = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = columns, RowCount = 0, Padding = new Padding(4) };
            for (int i = 0; i < columns; i++)
            {
                g.ColumnStyles.Add(i % 2 == 0
                    ? new ColumnStyle(SizeType.AutoSize)
                    : new ColumnStyle(SizeType.Percent, 100f / (columns / 2)));
            }
            return g;
        }

        private static void AddRow(TableLayoutPanel g, params Control[] cells)
        {
            int row = g.RowCount;
            g.RowCount = row + 1;
            g.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            for (int i = 0; i < cells.Length; i++)
            {
                Control c = cells[i];
                if (c == null) continue;
                if (c is TextBox || c is ComboBox || c is FlowLayoutPanel) c.Dock = DockStyle.Fill;
                g.Controls.Add(c, i, row);
            }
        }

        private static Label Lbl(string text)
        {
            return new Label { Text = text, AutoSize = true, Margin = new Padding(3, 7, 3, 3) };
        }

        private static Button Btn(string text, EventHandler onClick)
        {
            var b = new Button { Text = text, AutoSize = true, Padding = new Padding(6, 2, 6, 2) };
            b.Click += onClick;
            return b;
        }

        private static void UpdateAuthFields(CheckBox windows, TextBox user, TextBox pass)
        {
            user.Enabled = !windows.Checked;
            pass.Enabled = !windows.Checked;
        }

        // =====================================================================
        //  التحميل والحفظ
        // =====================================================================

        private void MainForm_Load(object sender, EventArgs e)
        {
            settings = AppSettings.Load();
            if (string.IsNullOrWhiteSpace(settings.ReleasesFolder))
                settings.ReleasesFolder = AppPaths.DefaultReleasesDir;

            LoadMasterToUi(settings.Master);
            txtReleasesFolder.Text = settings.ReleasesFolder;
            OpenReleaseStore();
            RefreshClientsCombo(settings.LastClient);
            if (cboClients.SelectedItem == null) LoadClientToUi(new DbConnectionInfo { IntegratedSecurity = false });

            Log("البرنامج جاهز. ملفات البرنامج (الإعدادات والسكريبتات والسجل) في: " + AppPaths.BaseDir);
            if (releases.Latest == null)
                Log("مفيش إصدارات محفوظة لسه. ابدأ من تبويب \"الإصدارات\": اكتب بيانات الداتابيس الأصلية واضغط \"طلّع إصدار جديد\".");
        }

        private void MainForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (busy)
            {
                if (!Ask("فيه عملية شغالة دلوقتي. لو قفلت البرنامج ممكن التحديث يقف في النص.\nمتأكد إنك عايز تقفل؟", true))
                {
                    e.Cancel = true;
                    return;
                }
            }
            try
            {
                settings.Master = ReadMasterFromUi();
                settings.Save();
            }
            catch (Exception ex)
            {
                FileLog.Write("settings save on close failed: " + ex.Message);
            }
        }

        private void LoadMasterToUi(DbConnectionInfo m)
        {
            txtMasterServer.Text = m.Server ?? "";
            txtMasterDb.Text = m.Database ?? "";
            txtMasterUser.Text = m.UserName ?? "";
            txtMasterPass.Text = m.Password ?? "";
            chkMasterWindows.Checked = m.IntegratedSecurity;
            UpdateAuthFields(chkMasterWindows, txtMasterUser, txtMasterPass);
        }

        private DbConnectionInfo ReadMasterFromUi()
        {
            return new DbConnectionInfo
            {
                Name = "Master",
                Server = txtMasterServer.Text.Trim(),
                Database = txtMasterDb.Text.Trim(),
                IntegratedSecurity = chkMasterWindows.Checked,
                UserName = txtMasterUser.Text.Trim(),
                Password = txtMasterPass.Text
            };
        }

        private void LoadClientToUi(DbConnectionInfo c)
        {
            txtClientName.Text = c.Name ?? "";
            txtClientServer.Text = c.Server ?? "";
            txtClientDb.Text = c.Database ?? "";
            txtClientUser.Text = c.UserName ?? "";
            txtClientPass.Text = c.Password ?? "";
            chkClientWindows.Checked = c.IntegratedSecurity;
            UpdateAuthFields(chkClientWindows, txtClientUser, txtClientPass);
        }

        private DbConnectionInfo ReadClientFromUi()
        {
            return new DbConnectionInfo
            {
                Name = txtClientName.Text.Trim(),
                Server = txtClientServer.Text.Trim(),
                Database = txtClientDb.Text.Trim(),
                IntegratedSecurity = chkClientWindows.Checked,
                UserName = txtClientUser.Text.Trim(),
                Password = txtClientPass.Text
            };
        }

        private void OpenReleaseStore()
        {
            releases = new ReleaseStore(settings.ReleasesFolder);
            if (releases.LoadError != null)
            {
                Log("⚠ " + releases.LoadError);
                Warn(releases.LoadError);
            }
            RefreshReleases();
            txtNewVersion.Text = releases.SuggestVersion();
            ResetClientState();
        }

        private void RefreshReleases()
        {
            lvReleases.BeginUpdate();
            lvReleases.Items.Clear();
            foreach (ReleaseInfo r in releases.Releases.Reverse())
            {
                var item = new ListViewItem(r.Version);
                item.SubItems.Add(r.CreatedAt.ToString("yyyy-MM-dd HH:mm"));
                item.SubItems.Add(r.Notes ?? "");
                if (!releases.FileExists(r))
                {
                    item.ForeColor = Color.Gray;
                    item.SubItems[2].Text = "(ملف الـ dacpac مش موجود) " + (r.Notes ?? "");
                }
                lvReleases.Items.Add(item);
            }
            lvReleases.EndUpdate();
        }

        private void RefreshClientsCombo(string selectName)
        {
            suppressClientEvents = true;
            try
            {
                cboClients.Items.Clear();
                foreach (DbConnectionInfo c in settings.Clients.OrderBy(x => x.DisplayName, StringComparer.CurrentCultureIgnoreCase))
                    cboClients.Items.Add(c);

                DbConnectionInfo selected = settings.Clients.FirstOrDefault(c =>
                    string.Equals(c.Name, selectName, StringComparison.OrdinalIgnoreCase));
                cboClients.SelectedItem = selected;
                if (selected != null) LoadClientToUi(selected);
            }
            finally
            {
                suppressClientEvents = false;
            }
            ResetClientState();
        }

        // =====================================================================
        //  تبويب الإصدارات
        // =====================================================================

        private void BtnSaveMaster_Click(object sender, EventArgs e)
        {
            settings.Master = ReadMasterFromUi();
            settings.Save();
            Log("اتحفظت بيانات الداتابيس الأصلية.");
        }

        private async void BtnTestMaster_Click(object sender, EventArgs e)
        {
            await RunAsync("بيختبر الاتصال بالداتابيس الأصلية...", async () =>
            {
                DbConnectionInfo m = ReadMasterFromUi();
                m.Validate("الداتابيس الأصلية");
                string cs = m.BuildConnectionString();
                bool hasTable = false;
                await Task.Run(() =>
                {
                    SqlOps.TestConnection(cs);
                    hasTable = VersionTable.Exists(cs);
                });
                settings.Master = m;
                settings.Save();
                string msg = "✔ الاتصال بالداتابيس الأصلية تمام.";
                if (!hasTable) msg += "\nجدول رقم الإصدار (DbSchemaVersion) لسه مش موجود فيها، وهيتضاف أول ما تطلّع إصدار.";
                Log(msg.Replace("\n", " "));
                Info(msg);
            });
        }

        private void BtnBrowseFolder_Click(object sender, EventArgs e)
        {
            using (var dlg = new FolderBrowserDialog())
            {
                dlg.Description = "اختار فولدر الإصدارات (اللي فيه ملفات الـ dacpac)";
                dlg.SelectedPath = Directory.Exists(settings.ReleasesFolder) ? settings.ReleasesFolder : AppPaths.BaseDir;
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                settings.ReleasesFolder = dlg.SelectedPath;
                settings.Save();
                txtReleasesFolder.Text = settings.ReleasesFolder;
                OpenReleaseStore();
                Log("فولدر الإصدارات بقى: " + settings.ReleasesFolder + " (" + releases.Releases.Count + " إصدار)");
            }
        }

        private async void BtnNewRelease_Click(object sender, EventArgs e)
        {
            await RunAsync("بيطلّع إصدار جديد...", async () =>
            {
                DbConnectionInfo master = ReadMasterFromUi();
                master.Validate("الداتابيس الأصلية");
                settings.Master = master;
                settings.Save();

                string version = txtNewVersion.Text.Trim();
                string notes = txtNewNotes.Text.Trim();
                if (!ReleaseStore.IsValidVersionName(version))
                    throw new UserMessageException("رقم الإصدار لازم يكون حروف إنجليزي أو أرقام أو . - _ بس (زي 2026.12.10).");
                if (!releases.IsFree(version))
                    throw new UserMessageException("فيه إصدار بالاسم ده بالفعل: " + version);
                if (releases.LoadError != null)
                    throw new UserMessageException(releases.LoadError);

                string cs = master.BuildConnectionString();
                string dbName = master.Database.Trim();

                // جدول رقم الإصدار لازم يكون في الأصلية علشان يتنقل للعملاء مع التحديث
                bool hasTable = await Task.Run(() => VersionTable.Exists(cs));
                if (!hasTable)
                {
                    if (!Ask("جدول رقم الإصدار (DbSchemaVersion) مش موجود في الداتابيس الأصلية.\n" +
                             "لازم يتضاف علشان يتنقل للعملاء مع التحديث، ومن غيره البرنامج مش هيعرف كل عميل واقف فين.\n\nأضيفه دلوقتي؟"))
                    {
                        Log("اتلغى إصدار الإصدار.");
                        return;
                    }
                    await Task.Run(() => VersionTable.EnsureExists(cs));
                    Log("✔ اتضاف جدول DbSchemaVersion للداتابيس الأصلية.");
                }

                Directory.CreateDirectory(releases.Folder);
                string finalPath = Path.Combine(releases.Folder, version + ".dacpac");
                string tempPath = Path.Combine(Path.GetTempPath(), "DbUpdater_" + Guid.NewGuid().ToString("N") + ".dacpac");

                Log("بيطلّع dacpac (schema بس) من " + dbName + " على " + master.Server + "...");
                var sw = Stopwatch.StartNew();
                try
                {
                    await Task.Run(() => DacOperations.ExtractRelease(cs, dbName, tempPath, version, notes, Log));
                    Log("✔ الـ dacpac طلع في " + FormatDuration(sw.Elapsed));

                    ReleaseInfo previous = releases.Latest;
                    if (previous != null && releases.FileExists(previous))
                    {
                        string prevPath = releases.PathOf(previous);
                        int changes = await Task.Run(() => DacOperations.CountChanges(prevPath, tempPath));
                        Log("عدد التغييرات عن الإصدار " + previous.Version + ": " + changes);
                        if (changes == 0 &&
                            !Ask("مفيش أي تغيير في الداتابيس عن آخر إصدار (" + previous.Version + ").\nتحفظه كإصدار جديد برضه؟"))
                        {
                            Log("ما اتحفظش إصدار جديد (مفيش تغييرات).");
                            return;
                        }
                    }

                    File.Copy(tempPath, finalPath, false);
                }
                finally
                {
                    try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
                }

                releases.Add(new ReleaseInfo
                {
                    Version = version,
                    CreatedAt = DateTime.Now,
                    Notes = notes,
                    FileName = Path.GetFileName(finalPath),
                    SourceServer = master.Server,
                    SourceDatabase = dbName
                });

                RefreshReleases();
                txtNewVersion.Text = releases.SuggestVersion();
                txtNewNotes.Clear();
                ResetClientState();
                Log("✔ الإصدار " + version + " اتحفظ: " + finalPath);
                Info("الإصدار " + version + " اتحفظ.\nأي عميل هتحدثه من دلوقتي هيوصل للإصدار ده.");
            });
        }

        // =====================================================================
        //  تبويب العملاء: الحفظ والاختيار
        // =====================================================================

        private void CboClients_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (suppressClientEvents) return;
            var c = cboClients.SelectedItem as DbConnectionInfo;
            if (c == null) return;
            LoadClientToUi(c);
            settings.LastClient = c.Name;
            ResetClientState();
        }

        private void BtnClientNew_Click(object sender, EventArgs e)
        {
            suppressClientEvents = true;
            cboClients.SelectedIndex = -1;
            suppressClientEvents = false;
            LoadClientToUi(new DbConnectionInfo { IntegratedSecurity = false });
            ResetClientState();
            txtClientName.Focus();
        }

        private void BtnClientSave_Click(object sender, EventArgs e)
        {
            DbConnectionInfo c = ReadClientFromUi();
            if (string.IsNullOrWhiteSpace(c.Name))
            {
                Warn("اكتب اسم العميل الأول.");
                return;
            }
            try
            {
                c.Validate("العميل");
            }
            catch (UserMessageException ex)
            {
                Warn(ex.Message);
                return;
            }

            int index = settings.Clients.FindIndex(x => string.Equals(x.Name, c.Name, StringComparison.OrdinalIgnoreCase));
            if (index >= 0) settings.Clients[index] = c;
            else settings.Clients.Add(c);
            settings.LastClient = c.Name;
            settings.Save();
            RefreshClientsCombo(c.Name);
            Log("اتحفظت بيانات العميل: " + c.Name);
        }

        private void BtnClientDelete_Click(object sender, EventArgs e)
        {
            var c = cboClients.SelectedItem as DbConnectionInfo;
            if (c == null)
            {
                Warn("اختار عميل من القائمة الأول.");
                return;
            }
            if (!Ask("تحذف بيانات العميل \"" + c.DisplayName + "\" من البرنامج؟\n(الداتابيس بتاعته مش هتتلمس)")) return;
            settings.Clients.Remove(c);
            settings.Save();
            RefreshClientsCombo(null);
            LoadClientToUi(new DbConnectionInfo { IntegratedSecurity = false });
            Log("اتحذفت بيانات العميل: " + c.DisplayName);
        }

        private void ResetClientState()
        {
            checkedClientKey = null;
            clientVersion = null;
            prepared = null;
            if (cboSource != null) cboSource.Items.Clear();
            if (lblClientStatus != null)
            {
                lblClientStatus.ForeColor = SystemColors.ControlText;
                lblClientStatus.Text = "اضغط \"فحص العميل\" علشان تعرف هو على أنهي إصدار.";
            }
            UpdateOpenScriptButton();
        }

        private void UpdateOpenScriptButton()
        {
            if (btnOpenScript != null) btnOpenScript.Enabled = !busy && prepared != null && File.Exists(prepared.Path);
        }

        // =====================================================================
        //  تبويب العملاء: الفحص والتجهيز والتحديث
        // =====================================================================

        private async void BtnCheckClient_Click(object sender, EventArgs e)
        {
            await RunAsync("بيفحص العميل...", () => CheckClientAsync(ReadClientFromUi()));
        }

        private async Task CheckClientAsync(DbConnectionInfo client)
        {
            client.Validate("العميل");
            string cs = client.BuildConnectionString();
            string version = null;
            await Task.Run(() =>
            {
                SqlOps.TestConnection(cs);
                version = VersionTable.ReadCurrentVersion(cs);
            });

            checkedClientKey = client.Key;
            clientVersion = version;
            prepared = null;

            ReleaseInfo latest = releases.Latest;
            ReleaseInfo clientRelease = releases.Find(version);

            // --- قائمة "المقارنة من"
            cboSource.Items.Clear();
            var full = new SourceItem { Version = null, Text = "مقارنة كاملة مع داتابيس العميل (أبطأ — أول مرة، أو لو حد عدّل فيها بإيده)" };
            cboSource.Items.Add(full);
            SourceItem toSelect = full;
            foreach (ReleaseInfo r in releases.Releases.Reverse())
            {
                if (latest != null && r == latest) continue;
                if (!releases.FileExists(r)) continue;
                bool isClients = clientRelease != null && r == clientRelease;
                var item = new SourceItem
                {
                    Version = r.Version,
                    Text = "من إصدار " + r.Version + "  (" + r.CreatedAt.ToString("yyyy-MM-dd") + ")" + (isClients ? "   ← ده إصدار العميل" : "")
                };
                cboSource.Items.Add(item);
                if (isClients) toSelect = item;
            }
            cboSource.SelectedItem = toSelect;
            prepared = null;

            // --- الحالة
            string latestText = latest == null ? "مفيش إصدارات محفوظة لسه" : latest.Version;
            if (latest != null && version != null && string.Equals(version, latest.Version, StringComparison.OrdinalIgnoreCase))
            {
                lblClientStatus.ForeColor = OkColor;
                lblClientStatus.Text = "✔ العميل على آخر إصدار (" + version + "). مش محتاج تحديث.";
            }
            else if (version == null)
            {
                lblClientStatus.ForeColor = WarnColor;
                lblClientStatus.Text = "العميل ده ما عليهوش رقم إصدار (أول مرة).   آخر إصدار: " + latestText;
            }
            else
            {
                lblClientStatus.ForeColor = WarnColor;
                lblClientStatus.Text = "العميل على إصدار " + version + "   ←   آخر إصدار: " + latestText;
            }

            Log("فحص " + client.DisplayName + " (" + client.Database + " على " + client.Server + "): " +
                (version == null ? "مالوش رقم إصدار" : "إصدار " + version));

            if (version == null)
                Log("أول تحديث للعميل ده هيكون بمقارنة كاملة (بتاخد وقت) — مرة واحدة بس، وبعد كده هيبقى معروف هو على أنهي إصدار.");
            else if (clientRelease == null)
                Log("⚠ العميل على إصدار " + version + " بس الإصدار ده مش موجود في فولدر الإصدارات، فهنستخدم مقارنة كاملة.");
            else if (!releases.FileExists(clientRelease))
                Log("⚠ ملف الـ dacpac بتاع إصدار " + version + " مش موجود، فهنستخدم مقارنة كاملة.");

            if (latest == null)
                Log("⚠ مفيش إصدارات محفوظة. روح تبويب \"الإصدارات\" وطلّع إصدار الأول.");
        }

        private async void BtnGenerate_Click(object sender, EventArgs e)
        {
            await RunAsync("بيجهّز السكريبت...", async () =>
            {
                PreparedScript p = await GenerateAsync();
                if (p == null) return;
                string msg = "السكريبت جاهز ومتحفظ في:\n" + p.Path;
                if (p.Warnings.Count > 0) msg += "\n\n⚠ فيه " + p.Warnings.Count + " تحذير احتمال فقد داتا، شوفهم في السجل.";
                Info(msg);
            });
        }

        /// <returns>null لو المستخدم لغى.</returns>
        private async Task<PreparedScript> GenerateAsync()
        {
            DbConnectionInfo client = ReadClientFromUi();
            client.Validate("العميل");

            ReleaseInfo latest = releases.Latest;
            if (latest == null)
                throw new UserMessageException("مفيش إصدارات محفوظة لسه.\nروح تبويب \"الإصدارات\" وطلّع أول إصدار من الداتابيس الأصلية.");
            string latestPath = releases.PathOf(latest);
            if (!File.Exists(latestPath))
                throw new UserMessageException("ملف آخر إصدار مش موجود:\n" + latestPath);

            if (checkedClientKey != client.Key)
                await CheckClientAsync(client);

            var source = cboSource.SelectedItem as SourceItem;
            if (source == null)
                throw new UserMessageException("اختار هتقارن من أنهي إصدار.");

            bool upToDate = clientVersion != null && string.Equals(clientVersion, latest.Version, StringComparison.OrdinalIgnoreCase);
            if (source.Version == null && upToDate)
            {
                if (!Ask("العميل على آخر إصدار بالفعل (" + latest.Version + ").\nتعمل مقارنة كاملة برضه علشان تتأكد إن مفيش اختلافات؟"))
                    return null;
            }
            if (source.Version != null && clientVersion != null &&
                !string.Equals(source.Version, clientVersion, StringComparison.OrdinalIgnoreCase))
            {
                if (!Ask("العميل متسجّل عليه إصدار " + clientVersion + "، وانت اخترت المقارنة من إصدار " + source.Version + ".\nمتأكد؟"))
                    return null;
            }
            if (source.Version != null && clientVersion == null)
            {
                if (!Ask("العميل ده ما عليهوش رقم إصدار، وانت اخترت إنه على إصدار " + source.Version + ".\n" +
                         "لو مش متأكد، الأفضل تختار \"مقارنة كاملة\".\n\nتكمل؟"))
                    return null;
            }

            bool drop = chkDropMissing.Checked;
            string cs = client.BuildConnectionString();
            string dbName = client.Database.Trim();
            var sw = Stopwatch.StartNew();
            string script;

            if (source.Version == null)
            {
                Log("بيعمل مقارنة كاملة بين إصدار " + latest.Version + " وداتابيس العميل... دي ممكن تاخد وقت، سيب البرنامج شغال.");
                script = await Task.Run(() => DacOperations.ScriptAgainstDatabase(latestPath, cs, dbName, drop, Log));
            }
            else
            {
                ReleaseInfo fromRelease = releases.Find(source.Version);
                string fromPath = releases.PathOf(fromRelease);
                Log("بيقارن إصدار " + fromRelease.Version + " بإصدار " + latest.Version + " (ملفات بس، من غير ما يلمس داتابيس العميل)...");
                script = await Task.Run(() => DacOperations.ScriptFromPackages(latestPath, fromPath, dbName, drop));
            }
            sw.Stop();

            string dir = Path.Combine(AppPaths.ScriptsDir, AppPaths.SafeFileName(client.DisplayName));
            Directory.CreateDirectory(dir);
            string fileName = AppPaths.SafeFileName((source.Version ?? "full-compare") + "_to_" + latest.Version + "_" +
                                                    DateTime.Now.ToString("yyyyMMdd_HHmmss")) + ".sql";
            string path = Path.Combine(dir, fileName);
            File.WriteAllText(path, script, new UTF8Encoding(true));

            List<string> warnings = DacOperations.FindDataLossWarnings(script);
            prepared = new PreparedScript
            {
                ClientKey = client.Key,
                FromVersion = source.Version,
                ToVersion = latest.Version,
                Path = path,
                Script = script,
                DropMissing = drop,
                Warnings = warnings
            };

            Log("✔ السكريبت اتجهّز في " + FormatDuration(sw.Elapsed) + ": " + path);
            foreach (string w in warnings) Log("⚠ " + w);
            return prepared;
        }

        private async void BtnUpdate_Click(object sender, EventArgs e)
        {
            await RunAsync("بيحدّث العميل...", async () =>
            {
                DbConnectionInfo client = ReadClientFromUi();
                client.Validate("العميل");

                ReleaseInfo latest = releases.Latest;
                var source = cboSource.SelectedItem as SourceItem;
                bool stale = prepared == null
                             || checkedClientKey != client.Key
                             || prepared.ClientKey != client.Key
                             || latest == null
                             || prepared.ToVersion != latest.Version
                             || prepared.DropMissing != chkDropMissing.Checked
                             || source == null
                             || prepared.FromVersion != source.Version;
                if (stale)
                {
                    PreparedScript p = await GenerateAsync();
                    if (p == null) return;
                }
                PreparedScript job = prepared;
                string fromVersion = clientVersion;

                var msg = new StringBuilder();
                msg.AppendLine("هيتم تحديث الداتابيس:");
                msg.AppendLine(client.Database + "   على   " + client.Server);
                msg.AppendLine();
                msg.AppendLine("من إصدار: " + (fromVersion ?? "غير معروف") + (job.FromVersion == null ? "   (مقارنة كاملة)" : ""));
                msg.AppendLine("إلى إصدار: " + job.ToVersion);
                msg.AppendLine();
                msg.AppendLine(chkBackup.Checked ? "هياخد backup الأول." : "⚠ من غير backup!");
                if (job.Warnings.Count > 0)
                {
                    msg.AppendLine();
                    msg.AppendLine("⚠ تحذيرات (احتمال داتا تضيع):");
                    foreach (string w in job.Warnings.Take(8)) msg.AppendLine("• " + w);
                    msg.AppendLine("لو فيه داتا هتضيع فعلًا، التحديث هيوقف لوحده.");
                }
                msg.AppendLine();
                msg.Append("تكمل؟");
                if (!Ask(msg.ToString(), true))
                {
                    Log("اتلغى التحديث.");
                    return;
                }

                string cs = client.BuildConnectionString();
                string dbName = client.Database.Trim();
                var sw = Stopwatch.StartNew();
                string backupPath = null;

                try
                {
                    if (chkBackup.Checked)
                    {
                        SetStatus("بياخد backup...");
                        Log("بياخد backup من " + dbName + "...");
                        backupPath = await Task.Run(() => SqlOps.Backup(cs, dbName, Log));
                        Log("✔ الـ backup اتحفظ على السيرفر في: " + backupPath);
                    }

                    SetStatus("بينفّذ السكريبت...");
                    Dictionary<string, string> vars = await Task.Run(() => SqlOps.GetSqlCmdVariables(cs, dbName));
                    List<SqlBatch> batches = SqlCmdScriptParser.Parse(job.Script, vars);
                    Log("بينفّذ السكريبت (" + batches.Count + " جزء)...");
                    ShowProgress(0, batches.Count);
                    await Task.Run(() => SqlScriptRunner.Execute(cs, batches, Log, ShowProgress));

                    await Task.Run(() => VersionTable.Record(cs, job.ToVersion, fromVersion,
                        job.FromVersion == null ? "DbUpdater - مقارنة كاملة" : "DbUpdater - من إصدار " + job.FromVersion));
                }
                catch (Exception ex)
                {
                    sw.Stop();
                    History.Append(client.DisplayName, client.Server, dbName, fromVersion, job.ToVersion, "فشل",
                        sw.Elapsed, job.Path, backupPath, ex.Message);
                    prepared = null;

                    var se = ex as ScriptExecutionException;
                    if (se == null) throw;

                    Log("✖ الجزء اللي فشل (بيبدأ من سطر " + se.LineNumber + " في السكريبت):" + Environment.NewLine +
                        Truncate(se.BatchText, 2000));
                    var err = new StringBuilder();
                    err.AppendLine("التحديث وقف عند الجزء رقم " + se.BatchNumber + " من السكريبت (سطر " + se.LineNumber + "):");
                    err.AppendLine(se.InnerException == null ? se.Message : se.InnerException.Message);
                    err.AppendLine();
                    err.AppendLine("السكريبت شغال جوه transaction، فأغلب التغييرات بترجع لوحدها.");
                    if (backupPath != null)
                        err.AppendLine("لو الداتابيس بقت في حالة مش مظبوطة، رجّع الـ backup:\n" + backupPath);
                    err.AppendLine();
                    err.Append("لو حد عدّل في داتابيس العميل بإيده، جرّب \"مقارنة كاملة\".");
                    throw new UserMessageException(err.ToString());
                }

                sw.Stop();
                History.Append(client.DisplayName, client.Server, dbName, fromVersion, job.ToVersion, "نجح",
                    sw.Elapsed, job.Path, backupPath, "");

                prepared = null;
                checkedClientKey = null; // الفحص الجاي يقرا الإصدار الجديد
                clientVersion = job.ToVersion;
                cboSource.Items.Clear();
                lblClientStatus.ForeColor = OkColor;
                lblClientStatus.Text = "✔ العميل على آخر إصدار (" + job.ToVersion + "). مش محتاج تحديث.";

                Log("✔ العميل " + client.DisplayName + " اتحدّث لإصدار " + job.ToVersion + " في " + FormatDuration(sw.Elapsed));
                Info("العميل اتحدّث بنجاح لإصدار " + job.ToVersion + "\nالوقت: " + FormatDuration(sw.Elapsed));
            });
        }

        private void BtnOpenScript_Click(object sender, EventArgs e)
        {
            if (prepared == null || !File.Exists(prepared.Path)) return;
            try
            {
                Process.Start(prepared.Path);
            }
            catch
            {
                Process.Start("notepad.exe", "\"" + prepared.Path + "\"");
            }
        }

        private void BtnHistory_Click(object sender, EventArgs e)
        {
            if (!File.Exists(AppPaths.HistoryFile))
            {
                Info("لسه مفيش تحديثات متسجلة.");
                return;
            }
            try
            {
                Process.Start(AppPaths.HistoryFile);
            }
            catch
            {
                Process.Start("notepad.exe", "\"" + AppPaths.HistoryFile + "\"");
            }
        }

        // =====================================================================
        //  أدوات مساعدة
        // =====================================================================

        /// <summary>يشغّل عملية طويلة: يقفل الشاشة، يعرض التقدم، ويعرض أي خطأ بشكل مفهوم.</summary>
        private async Task RunAsync(string statusText, Func<Task> work)
        {
            if (busy) return;
            SetBusy(true, statusText);
            try
            {
                await work();
            }
            catch (UserMessageException ex)
            {
                Log("⚠ " + ex.Message.Replace("\n", " "));
                Warn(ex.Message);
            }
            catch (Exception ex)
            {
                Log("✖ خطأ: " + ex);
                Error(DescribeError(ex));
            }
            finally
            {
                SetBusy(false, null);
            }
        }

        private void SetBusy(bool on, string text)
        {
            busy = on;
            tabs.Enabled = !on;
            progressBar.Style = ProgressBarStyle.Marquee;
            progressBar.Visible = on;
            lblStatus.Text = on ? text : "جاهز";
            UpdateOpenScriptButton();
        }

        private void SetStatus(string text)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action<string>(SetStatus), text);
                return;
            }
            lblStatus.Text = text;
        }

        private void ShowProgress(int done, int total)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action<int, int>(ShowProgress), done, total);
                return;
            }
            progressBar.Style = ProgressBarStyle.Continuous;
            progressBar.Maximum = Math.Max(total, 1);
            progressBar.Value = Math.Min(Math.Max(done, 0), progressBar.Maximum);
            lblStatus.Text = "بينفّذ السكريبت... " + done + " / " + total;
        }

        private void Log(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            if (InvokeRequired)
            {
                BeginInvoke(new Action<string>(Log), message);
                return;
            }
            FileLog.Write(message);
            txtLog.AppendText(DateTime.Now.ToString("HH:mm:ss") + "   " + message + Environment.NewLine);
        }

        private static void OpenFolder(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            Directory.CreateDirectory(path);
            Process.Start("explorer.exe", "\"" + path + "\"");
        }

        private static string FormatDuration(TimeSpan t)
        {
            if (t.TotalHours >= 1) return (int)t.TotalHours + " ساعة و " + t.Minutes + " دقيقة";
            if (t.TotalMinutes >= 1) return (int)t.TotalMinutes + " دقيقة و " + t.Seconds + " ثانية";
            return Math.Max(1, (int)Math.Round(t.TotalSeconds)) + " ثانية";
        }

        private static string Truncate(string text, int max)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= max) return text;
            return text.Substring(0, max) + Environment.NewLine + "...";
        }

        private static string DescribeError(Exception ex)
        {
            var parts = new List<string>();
            for (Exception e = ex; e != null; e = e.InnerException)
            {
                string m = (e.Message ?? "").Trim();
                if (m.Length > 0 && !parts.Contains(m)) parts.Add(m);
            }
            string text = string.Join(Environment.NewLine + Environment.NewLine, parts);
            return Truncate(text, 1800) + Environment.NewLine + Environment.NewLine + "التفاصيل الكاملة في السجل.";
        }

        private const MessageBoxOptions Rtl = MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading;

        private bool Ask(string text, bool defaultNo = false)
        {
            return MessageBox.Show(this, text, "تأكيد", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                       defaultNo ? MessageBoxDefaultButton.Button2 : MessageBoxDefaultButton.Button1, Rtl) == DialogResult.Yes;
        }

        private void Info(string text)
        {
            MessageBox.Show(this, text, "DbUpdater", MessageBoxButtons.OK, MessageBoxIcon.Information, MessageBoxDefaultButton.Button1, Rtl);
        }

        private void Warn(string text)
        {
            MessageBox.Show(this, text, "تنبيه", MessageBoxButtons.OK, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button1, Rtl);
        }

        private void Error(string text)
        {
            MessageBox.Show(this, text, "خطأ", MessageBoxButtons.OK, MessageBoxIcon.Error, MessageBoxDefaultButton.Button1, Rtl);
        }
    }
}
