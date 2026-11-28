using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Drawing;
using System.Globalization;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DraftPilot
{
    internal sealed class PickWindow : Form
    {
        private const int HotkeyId = 1;
        private const int HotkeyMessage = 0x0312;
        private static readonly uint[] HotkeyCodes = { 0x79, 0x78, 0x77 };
        private static readonly Color Background = Color.FromArgb(11, 22, 29);
        private static readonly Color Surface = Color.FromArgb(17, 32, 41);
        private static readonly Color TextColor = Color.FromArgb(238, 234, 219);
        private static readonly Color Muted = Color.FromArgb(155, 173, 191);
        private static readonly Color Accent = Color.FromArgb(135, 201, 182);
        private static readonly Color Gold = Color.FromArgb(224, 199, 144);
        private static string[] RoleLabels => UiText.Roles;
        private Action applyLabels;
        private readonly Button languageButton = MakeButton("");

        private readonly LocalData storage;
        private readonly Preferences preferences;
        private readonly NotifyIcon tray;
        private readonly System.Windows.Forms.Timer heartbeat;
        private readonly TextBox search = new TextBox();
        private readonly ListBox suggestions = new ListBox();
        private readonly DataGridView grid = new ResultGrid();
        private readonly ChampionArt art = new ChampionArt();
        private readonly EnemyCard enemyCard;
        private readonly RowStyle enemyRow = new RowStyle(SizeType.Absolute, 0);
        private readonly Font championFont = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold);
        private readonly Font secondaryFont = new Font("Segoe UI", 8.5f);
        private readonly Font rateFont = new Font("Segoe UI Semibold", 12.75f, FontStyle.Regular);
        private readonly ToolTip details = new ToolTip();
        private readonly Label viewLabel = new Label();
        private readonly Label status = new Label();
        private readonly LinkLabel source = new LinkLabel();
        private readonly Button[] roleButtons = new Button[Roles.Keys.Length];
        private readonly CheckBox poolOnly = new CheckBox();
        private readonly ContextMenuStrip dataMenu = new ContextMenuStrip();
        private readonly ChampionCatalog catalog = new ChampionCatalog();
        private readonly OpggClient api = new OpggClient();
        private readonly Dictionary<string, StatPage> pages = new Dictionary<string, StatPage>();
        private readonly Dictionary<string, CancellationTokenSource> requests = new Dictionary<string, CancellationTokenSource>();
        private readonly Dictionary<string, string> errors = new Dictionary<string, string>();
        private string shownRole;
        private Champion shownOpponent;
        private StatPage shownLane, shownCounters, shownGuide;
        private string[] shownPool;
        private bool shownPoolOnly;
        private Champion opponent;
        private bool settingSearch;
        private bool exiting;
        private bool started;
        private bool dialogOpen;
        private string hotkeyLabel;
        private int hotkeyError;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr window, int id);
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr parameter, string text);

        public PickWindow(LocalData storage)
        {
            this.storage = storage;
            preferences = storage.ReadPreferences();
            UiText.English = preferences.language == "en";
            Text = "DraftPilot";
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;
            FormBorderStyle = FormBorderStyle.None;
            ClientSize = new Size(680, 641);
            Padding = new Padding(4);
            enemyCard = new EnemyCard(art);
            MinimumSize = new Size(590, 440);
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Microsoft YaHei UI", 10F);
            BackColor = Background;
            ForeColor = TextColor;
            TopMost = preferences.topmost;

            BuildLayout();
            var trayMenu = new ContextMenuStrip();
            trayMenu.Items.Add(UiText.Open, null, (sender, args) => ShowForSearch());
            trayMenu.Items.Add(UiText.Exit, null, (sender, args) => { exiting = true; Close(); });
            tray = new NotifyIcon { Icon = Icon, Text = "DraftPilot", Visible = true, ContextMenuStrip = trayMenu };
            tray.DoubleClick += (sender, args) => ShowForSearch();
            heartbeat = new System.Windows.Forms.Timer { Interval = 30000 };
            heartbeat.Tick += async (sender, args) =>
            {
                if (Visible && (Expired(LaneKey) || (opponent != null && (Expired(EnemyKey) || Expired(GuideKey))))) await RefreshAsync();
            };
            Shown += async (sender, args) =>
            {
                started = true;
                FocusSearch();
                heartbeat.Start();
                await RefreshAsync();
            };
        }

        public async void ShowForSearch()
        {
            if (dialogOpen || IsDisposed) return;
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            if (!Visible) Show();
            Activate();
            SetForegroundWindow(Handle);
            FocusSearch();
            if (started) await RefreshAsync();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // MOD_CONTROL | MOD_SHIFT | MOD_NOREPEAT
            for (var index = 0; index < HotkeyCodes.Length; index++)
            {
                if (RegisterHotKey(Handle, HotkeyId, 0x4006, HotkeyCodes[index]))
                {
                    hotkeyLabel = "Ctrl+Shift+F" + (10 - index);
                    if (tray != null) tray.Text = "DraftPilot · " + hotkeyLabel;
                    return;
                }
                hotkeyError = Marshal.GetLastWin32Error();
            }
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (hotkeyLabel != null) UnregisterHotKey(Handle, HotkeyId);
            hotkeyLabel = null;
            base.OnHandleDestroyed(e);
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == HotkeyMessage && message.WParam.ToInt32() == HotkeyId)
            {
                if (dialogOpen) return;
                if (Visible && ContainsFocus) Hide();
                else ShowForSearch();
                return;
            }
            base.WndProc(ref message);
            if (message.Msg == 0x84 && message.Result.ToInt32() == 1)
            {
                var p = PointToClient(new Point(unchecked((int)message.LParam.ToInt64())));
                bool left = p.X < Padding.Left, right = p.X >= Width - Padding.Right;
                bool top = p.Y < Padding.Top, bottom = p.Y >= Height - Padding.Bottom;
                if (left || right || top || bottom)
                    message.Result = (IntPtr)(top ? (left ? 13 : right ? 14 : 12) :
                        bottom ? (left ? 16 : right ? 17 : 15) : left ? 10 : 11);
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing && !exiting)
            {
                e.Cancel = true;
                Hide();
            }
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            heartbeat.Dispose();
            var pending = requests.Values.ToArray();
            requests.Clear();
            foreach (var request in pending) request.Cancel();
            api.Dispose();
            tray.Visible = false;
            tray.ContextMenuStrip.Dispose();
            tray.Dispose();
            dataMenu.Dispose();
            details.Dispose();
            art.Dispose();
            championFont.Dispose();
            secondaryFont.Dispose();
            rateFont.Dispose();
            base.OnFormClosed(e);
        }

        protected override bool ProcessCmdKey(ref Message message, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                if (suggestions.Visible) suggestions.Visible = false;
                else Hide();
                return true;
            }
            if (keyData == (Keys.Control | Keys.F)) { FocusSearch(); return true; }
            return base.ProcessCmdKey(ref message, keyData);
        }

        private void BuildLayout()
        {
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 8, Padding = new Padding(14, 0, 14, 0) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (var height in new[] { 48, 44, 48 }) layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(enemyRow);
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 39));
            Controls.Add(layout);

            var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 7, Margin = Padding.Empty };
            foreach (var width in new[] { 38, 137 }) header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, width));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (var width in new[] { 53, 64, 32, 32 }) header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, width));
            var logo = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, Margin = new Padding(0, 9, 6, 9), Image = Icon.ToBitmap() };
            var brand = new Label { Text = "DraftPilot", AutoEllipsis = true, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Georgia",14,FontStyle.Bold), ForeColor = Gold };
            var title = new Label { Text = UiText.Title, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Muted };
            header.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            header.Controls.Add(logo,0,0); header.Controls.Add(brand,1,0); header.Controls.Add(title,2,0);
            foreach (Control drag in new Control[] { header, logo, brand, title })
                drag.MouseDown += (sender, args) => { if (args.Button == MouseButtons.Left) { ((Control)sender).Capture = false; SendMessage(Handle, 0xA1, (IntPtr)2, null); } };
            var pin = new CheckBox { Text = UiText.Pin, Checked = TopMost, Dock = DockStyle.Fill, ForeColor = Muted };
            pin.CheckedChanged += (sender, args) => { TopMost = preferences.topmost = pin.Checked; PersistPreferences(); };
            header.Controls.Add(languageButton,3,0);
            languageButton.Click += (sender, args) => SwitchLanguage();
            header.Controls.Add(pin,4,0);
            var minimize = MakeButton("−");
            minimize.AccessibleName = UiText.Minimize; minimize.Click += (sender, args) => WindowState = FormWindowState.Minimized;
            var close = MakeButton("×");
            close.AccessibleName = UiText.Hide; close.Click += (sender, args) => Hide();
            header.Controls.Add(minimize,5,0); header.Controls.Add(close,6,0);
            layout.Controls.Add(header,0,0);

            var roles = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = roleButtons.Length, Margin = new Padding(0, 0, 0, 7) };
            for (var index = 0; index < roleButtons.Length; index++)
            {
                var role = Roles.Keys[index];
                roles.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20));
                var button = new RoleTab(index) { Text = RoleLabels[index], Dock = DockStyle.Fill, AccessibleName = RoleLabels[index], FlatStyle = FlatStyle.Flat };
                button.FlatAppearance.BorderSize = 0;
                button.Margin = new Padding(0, 0, index == roleButtons.Length - 1 ? 0 : 5, 0);
                button.Click += async (sender, args) =>
                {
                    preferences.role = role;
                    PersistPreferences();
                    Render();
                    FocusSearch();
                    await RefreshAsync();
                };
                roleButtons[index] = button;
                roles.Controls.Add(button, index, 0);
            }
            layout.Controls.Add(roles, 0, 1);

            var query = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, BackColor = Surface, Margin = new Padding(0, 5, 0, 8), Padding = new Padding(8, 2, 4, 2) };
            query.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            query.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 61));
            search.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            search.Margin = new Padding(2, 0, 5, 0);
            search.Font = new Font(Font.FontFamily, 12F);
            search.ForeColor = TextColor;
            search.BackColor = Surface;
            search.BorderStyle = BorderStyle.None;
            search.AccessibleName = UiText.Opponent;
            search.HandleCreated += (sender, args) => SendMessage(search.Handle, 0x1501, new IntPtr(1), UiText.Search);
            search.TextChanged += (sender, args) => UpdateSuggestions();
            search.KeyDown += SearchKeyDown;
            query.Controls.Add(search, 0, 0);
            var clear = MakeButton(UiText.Clear);
            clear.Click += (sender, args) => SelectOpponent(null);
            var hint = new Label { Text = "Ctrl + F", Font = secondaryFont, ForeColor = Muted, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter };
            query.Controls.Add(hint, 1, 0);
            enemyCard.Dock = DockStyle.Fill;
            enemyCard.Margin = new Padding(0, 0, 0, 3);
            clear.Dock = DockStyle.None;
            clear.Size = new Size(52, 26);
            clear.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            enemyCard.Controls.Add(clear);
            enemyCard.Resize += (sender, args) => clear.Location = new Point(enemyCard.Width - clear.Width - 8, enemyCard.Height - clear.Height - 6);
            layout.Controls.Add(enemyCard, 0, 4);
            layout.Controls.Add(query, 0, 2);

            suggestions.Dock = DockStyle.Fill;
            suggestions.Margin = Padding.Empty;
            suggestions.Height = 124;
            suggestions.IntegralHeight = false;
            suggestions.BackColor = Surface;
            suggestions.ForeColor = TextColor;
            suggestions.BorderStyle = BorderStyle.FixedSingle;
            suggestions.DrawMode = DrawMode.OwnerDrawFixed;
            suggestions.ItemHeight = Math.Max(28, Font.Height + 10);
            suggestions.DrawItem += (sender, args) =>
            {
                if (args.Index < 0) return;
                var hero = (Champion)suggestions.Items[args.Index];
                args.DrawBackground();
                int size = args.Bounds.Height - 4;
                var face = art.Face(hero.Id);
                if (face != null) args.Graphics.DrawImage(face, args.Bounds.Left+4, args.Bounds.Top+2, size, size);
                var textBounds = args.Bounds;
                textBounds.X += size + 12;
                textBounds.Width -= size + 12;
                TextRenderer.DrawText(args.Graphics, hero.DisplayName == hero.English ? hero.English : hero.DisplayName + "   " + hero.English, Font, textBounds,
                    args.ForeColor, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                args.DrawFocusRectangle();
            };
            suggestions.Visible = false;
            suggestions.MouseClick += (sender, args) =>
            {
                var selected = suggestions.IndexFromPoint(args.Location);
                if (selected >= 0 && selected < suggestions.Items.Count) SelectOpponent((Champion)suggestions.Items[selected]);
            };
            layout.Controls.Add(suggestions, 0, 3);

            var tools = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Margin = Padding.Empty };
            tools.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            tools.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
            tools.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));

            viewLabel.Dock = DockStyle.Fill;
            viewLabel.TextAlign = ContentAlignment.MiddleLeft;
            viewLabel.Font = new Font(Font.FontFamily, 12F, FontStyle.Bold);
            tools.Controls.Add(viewLabel, 0, 0);
            poolOnly.Text = UiText.OnlyPool;
            poolOnly.Dock = DockStyle.Fill;
            poolOnly.ForeColor = Muted;
            poolOnly.CheckedChanged += (sender, args) => Render();
            tools.Controls.Add(poolOnly, 1, 0);
            var editPool = MakeButton(UiText.EditPool);
            editPool.Margin = new Padding(2, 5, 3, 5);
            editPool.Click += (sender, args) => EditPool();
            tools.Controls.Add(editPool, 2, 0);
            var data = MakeButton(UiText.Data);
            data.Margin = new Padding(2, 5, 0, 5);
            dataMenu.Items.Add(UiText.Refresh, null, async (sender, args) => await RefreshAsync(true));
            dataMenu.Items.Add(UiText.AboutMenu, null, (sender, args) => ShowAbout());
            data.Click += (sender, args) => dataMenu.Show(data, new Point(0, data.Height));

            layout.Controls.Add(tools, 0, 5);

            ConfigureGrid();
            layout.Controls.Add(grid, 0, 6);

            var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 57));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 67));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.Controls.Add(data, 1, 0);
            source.TextAlign = ContentAlignment.MiddleLeft;
            source.Dock = DockStyle.Fill;
            source.LinkColor = Accent;
            source.VisitedLinkColor = Accent;
            source.Text = "OP.GG";
            source.Links.Clear();
            source.LinkClicked += (sender, args) =>
            {
                try { Process.Start(new ProcessStartInfo("https://op.gg/lol/champions") { UseShellExecute = true }); }
                catch (System.ComponentModel.Win32Exception) { SetStatus(UiText.LinkError); }
            };
            footer.Controls.Add(source, 0, 0);
            status.Dock = DockStyle.Fill;
            status.ForeColor = Muted;
            status.Font = new Font(Font.FontFamily, 8.5F);
            status.TextAlign = ContentAlignment.MiddleRight;
            footer.Controls.Add(status, 2, 0);
            layout.Controls.Add(footer, 0, 7);
            applyLabels = () =>
            {
                languageButton.Text = UiText.English ? "中文" : "EN";
                languageButton.AccessibleName = UiText.English ? "切换到中文" : "Switch to English";
                title.Text = UiText.Title;
                pin.Text = UiText.Pin;
                minimize.AccessibleName = UiText.Minimize;
                close.AccessibleName = UiText.Hide;
                for (int i = 0; i < roleButtons.Length; i++)
                    roleButtons[i].AccessibleName = roleButtons[i].Text = RoleLabels[i];
                search.AccessibleName = UiText.Opponent;
                if (search.IsHandleCreated) SendMessage(search.Handle, 0x1501, new IntPtr(1), UiText.Search);
                clear.Text = UiText.Clear;
                poolOnly.Text = UiText.OnlyPool;
                editPool.Text = UiText.EditPool;
                data.Text = UiText.Data;
                dataMenu.Items[0].Text = UiText.Refresh;
                dataMenu.Items[1].Text = UiText.AboutMenu;
                grid.Columns["pool"].HeaderText = UiText.Pool;
                grid.Columns["champion"].HeaderText = UiText.Champion;
                grid.Columns["win"].HeaderText = UiText.LaneRate;
                grid.Columns["direction"].HeaderText = UiText.Matchup;
                grid.Columns["matchup"].HeaderText = UiText.PickRate;
            };
            applyLabels();
            SetStatus(UiText.Reading);
            Render();
        }

        private void SwitchLanguage()
        {
            UiText.English = !UiText.English;
            preferences.language = UiText.English ? "en" : "zh";
            var selectedSuggestion = suggestions.SelectedItem;
            applyLabels();
            tray.ContextMenuStrip.Items[0].Text = UiText.Open;
            tray.ContextMenuStrip.Items[1].Text = UiText.Exit;
            shownRole = null;
            Render();
            if (selectedSuggestion != null && suggestions.Items.Contains(selectedSuggestion)) suggestions.SelectedItem = selectedSuggestion;
            suggestions.Invalidate();
            search.Focus();
            PersistPreferences();
        }

        private void ConfigureGrid()
        {
            grid.Dock = DockStyle.Fill;
            grid.Margin = Padding.Empty;
            grid.BackgroundColor = Surface;
            grid.BorderStyle = BorderStyle.None;
            grid.GridColor = Background;
            grid.RowHeadersVisible = false;
            grid.ReadOnly = true;
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.AllowUserToResizeRows = false;
            grid.AllowUserToResizeColumns = false;
            grid.MultiSelect = false;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.EnableHeadersVisualStyles = false;
            grid.ColumnHeadersHeight = 33;
            grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            grid.RowTemplate.Height = 54;
            grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(19,35,44);
            grid.CellPainting += PaintChampion;
            grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle { ForeColor = Muted, BackColor = Surface };
            grid.DefaultCellStyle = new DataGridViewCellStyle
            {
                ForeColor = TextColor, BackColor = Surface, SelectionForeColor = TextColor,
                SelectionBackColor = Color.FromArgb(39, 69, 78), Padding = new Padding(3, 0, 3, 0)
            };
            var favorite = new DataGridViewTextBoxColumn
            {
                Name = "pool", HeaderText = UiText.Pool, Width = 48, SortMode = DataGridViewColumnSortMode.NotSortable,
                DefaultCellStyle = new DataGridViewCellStyle { ForeColor = Gold, Alignment = DataGridViewContentAlignment.MiddleCenter }
            };
            grid.Columns.Add(favorite);
            AddColumn("champion", UiText.Champion, 130).AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            AddColumn("tier", "Tier", 52);
            AddColumn("win", UiText.LaneRate, 104);
            AddColumn("direction", UiText.Matchup, 103);
            AddColumn("matchup", UiText.PickRate, 105);
            AddColumn("games", UiText.Games, 94);
            foreach (var key in new[] { "win", "matchup", "games" })
            {
                var c = grid.Columns[key];
                c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
                c.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleRight;
                if (key != "games") c.DefaultCellStyle.Font = rateFont;
            }
            grid.CellClick += (sender, args) =>
            {
                if (args.ColumnIndex == favorite.Index && args.RowIndex >= 0) TogglePool(grid.Rows[args.RowIndex]);
            };
            grid.KeyDown += (sender, args) =>
            {
                if (args.KeyCode == Keys.Space && grid.CurrentRow != null)
                {
                    args.SuppressKeyPress = true;
                    TogglePool(grid.CurrentRow);
                }
            };
        }

        private void PaintChampion(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex != grid.Columns["champion"].Index) return;
            var id = grid.Rows[e.RowIndex].Tag as string;
            var hero = id == null ? null : catalog.Find(id);
            if (hero == null) return;
            e.PaintBackground(e.ClipBounds, true);
            var b = e.CellBounds;
            var g = e.Graphics;
            int size = Math.Min(b.Height - 6, (int)(37 * g.DpiX / 96));
            var rect = new Rectangle(b.X + 4, b.Y + (b.Height-size)/2, size, size);
            var face = art.Face(id);
            if (face != null) g.DrawImage(face, rect);
            using (var pen = new Pen(Color.FromArgb(118,103,73))) g.DrawRectangle(pen, rect);
            int x = rect.Right + 9;
            var flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter;
            var nameBox = new Rectangle(x, rect.Top, Math.Max(0,b.Right-x-4), UiText.English ? size : (int)(size*.59));
            TextRenderer.DrawText(g,hero.DisplayName,championFont,nameBox,TextColor,flags);
            if (hero.DisplayName != hero.English)
                TextRenderer.DrawText(g,hero.English,secondaryFont,new Rectangle(x,nameBox.Bottom,nameBox.Width,Math.Max(1,rect.Bottom-nameBox.Bottom)),Muted,flags);
            e.Paint(e.ClipBounds, DataGridViewPaintParts.Border | DataGridViewPaintParts.Focus);
            e.Handled = true;
        }

        private DataGridViewTextBoxColumn AddColumn(string key, string title, int width)
        {
            var column = new DataGridViewTextBoxColumn
            { Name = key, HeaderText = title, Width = width, SortMode = DataGridViewColumnSortMode.NotSortable };
            grid.Columns.Add(column);
            return column;
        }

        private static Button MakeButton(string text)
        {
            var button = new Button
            { Text = text, Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat, BackColor = Surface, ForeColor = TextColor, Margin = Padding.Empty };
            button.FlatAppearance.BorderSize = 0;
            return button;
        }

        private string LaneKey { get { return preferences.role + "/lane"; } }
        private string EnemyKey { get { return preferences.role + "/" + (opponent == null ? "lane" : opponent.Id); } }
        private string GuideKey { get { return EnemyKey + "/guide"; } }

        private bool Expired(string key)
        {
            StatPage page;
            return pages.TryGetValue(key, out page) && !page.IsFresh;
        }

        private StatPage Fresh(string key)
        {
            StatPage page;
            return pages.TryGetValue(key, out page) && page.IsFresh ? page : null;
        }

        private void Render()
        {
            for (var i = 0; i < roleButtons.Length; i++)
            {
                var selected = Roles.Keys[i] == preferences.role;
                roleButtons[i].Tag = selected;
                roleButtons[i].BackColor = selected ? Color.FromArgb(45,48,42) : Surface;
                roleButtons[i].ForeColor = selected ? Gold : Muted;
            }
            bool duel = opponent != null;
            var lane = Fresh(LaneKey);
            var counters = duel ? Fresh(EnemyKey) : null;
            var guide = duel ? Fresh(GuideKey) : null;
            enemyCard.Enemy = opponent;
            enemyCard.Role = RoleLabels[Array.IndexOf(Roles.Keys,preferences.role)];
            enemyRow.Height = duel ? Math.Max(60, roleButtons[0].Height * 2.5f) : 0;
            enemyCard.Visible = duel;
            enemyCard.Invalidate();
            RenderGrid(lane, counters, guide);
            details.SetToolTip(source, "OP.GG" + (lane == null ? "" : UiText.LaneTime + lane.LocalTime) +
                (guide == null ? "" : UiText.GuideTime + guide.LocalTime) +
                (counters == null ? "" : UiText.PicksTime + counters.LocalTime));
            source.Links.Clear();
            source.Links.Add(0, 5);
            string laneError, enemyError, guideError;
            errors.TryGetValue(LaneKey, out laneError);
            errors.TryGetValue(EnemyKey, out enemyError);
            errors.TryGetValue(GuideKey, out guideError);
            string message;
            if (duel && guideError != null) message = UiText.GuideError + UiText.Error(guideError);
            else if (duel && enemyError != null) message = UiText.PicksError + UiText.Error(enemyError);
            else if (laneError != null) message = UiText.LaneError + UiText.Error(laneError);
            else if (requests.ContainsKey(EnemyKey) || requests.ContainsKey(GuideKey) || requests.ContainsKey(LaneKey)) message = UiText.Loading;
            else if (guide != null && guide.rows.Length == 0 && counters != null && counters.rows.Length == 0)
                message = UiText.NoSamples;
            else message = "";
            SetStatus(message);
            if (!duel && search.Text.Trim().Length > 0) UpdateSuggestions();
        }

        private void RenderGrid(StatPage lane, StatPage counters, StatPage guide)
        {
            string[] poolIds;
            preferences.pools.TryGetValue(preferences.role, out poolIds);
            if (shownRole == preferences.role && shownOpponent == opponent && shownLane == lane &&
                shownCounters == counters && shownGuide == guide && shownPool == poolIds && shownPoolOnly == poolOnly.Checked) return;
            shownRole = preferences.role;
            shownOpponent = opponent;
            shownLane = lane;
            shownCounters = counters;
            shownGuide = guide;
            shownPool = poolIds;
            shownPoolOnly = poolOnly.Checked;
            bool duel = opponent != null;
            viewLabel.Text = duel ? UiText.Suggestions : UiText.Ranking;
            grid.Columns["win"].Visible = !duel;
            grid.Columns["direction"].Visible = grid.Columns["matchup"].Visible = duel;
            grid.Columns["games"].HeaderText = duel ? UiText.MatchGames : UiText.LaneGames;
            grid.Rows.Clear();
            var pool = preferences.Pool(preferences.role);
            var picks = PickRow.Build(catalog, lane, counters, opponent, pool, guide).ToArray();
            if (duel && (guide != null || counters != null))
                viewLabel.Text += " · " + picks.Count(r => r.Matchup != null) + UiText.CountSuffix;
            foreach (var row in picks)
            {
                if (poolOnly.Checked && !row.InPool) continue;
                var match = row.Matchup;
                string direction = row.Recommendation != null ? (row.Recommendation.favorable == true ? UiText.Strong : UiText.Weak) :
                    row.Guide != null ? UiText.Stats : guide != null && counters != null ? UiText.NoData : "—";
                var stat = duel ? match : row.Lane;
                var index = grid.Rows.Add(row.InPool ? "★" : "☆", row.Champion.DisplayName,
                    row.Lane == null || !row.Lane.tier.HasValue ? "—" : "T" + row.Lane.tier,
                    row.Lane == null ? "—" : Rate(row.Lane.rate), direction,
                    match == null ? "—" : Rate(match.rate), stat == null ? "—" : stat.games.ToString("N0"));
                var cells = grid.Rows[index].Cells;
                grid.Rows[index].Tag = row.Champion.Id;
                cells["champion"].ToolTipText = UiText.English ? row.Champion.English : row.Champion.English + "  " + row.Champion.Alias;
                cells["tier"].ToolTipText = UiText.TierTip;
                if (match != null)
                    cells["matchup"].ToolTipText = row.Guide != null ? UiText.GuideTip : UiText.ShortlistTip;
                if (row.Recommendation != null)
                    cells["direction"].Style.ForeColor = row.Recommendation.favorable == true ? Accent : Color.LightSalmon;
            }
            grid.ClearSelection();
            if (poolOnly.Checked && grid.Rows.Count == 0 && (lane != null || counters != null || guide != null))
                viewLabel.Text += UiText.NoPool;
        }

        private static string Rate(double fraction)
        {
            return (100 * fraction).ToString("0.00", CultureInfo.InvariantCulture) + "%";
        }

        private void TogglePool(DataGridViewRow row)
        {
            var id = row.Tag as string;
            if (id == null) return;
            var pool = preferences.Pool(preferences.role);
            if (!pool.Add(id)) pool.Remove(id);
            preferences.SetPool(preferences.role, pool);
            PersistPreferences();
            Render();
        }

        private void EditPool()
        {
            var role = preferences.role;
            var pool = preferences.Pool(role);
            using (var dialog = new Form
            {
                Text = RoleLabels[Array.IndexOf(Roles.Keys, role)] + UiText.PoolSuffix, Font = Font,
                StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(310, 410),
                MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, Padding = new Padding(10), BackColor = Background, ForeColor = TextColor, Icon = Icon
            })
            {
                var filter = new TextBox { Dock = DockStyle.Top, AccessibleName = UiText.PoolSearch, BackColor = Surface, ForeColor = TextColor };
                filter.HandleCreated += (sender, args) => SendMessage(filter.Handle, 0x1501, new IntPtr(1), UiText.NameSearch);
                var list = new ChampionPoolList(art) { Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false, BackColor = Surface, ForeColor = TextColor };
                var save = new Button { Text = UiText.Save, Dock = DockStyle.Bottom, DialogResult = DialogResult.OK };
                dialog.Controls.Add(list);
                dialog.Controls.Add(filter);
                dialog.Controls.Add(save);
                bool filtering = false;
                Action populate = () =>
                {
                    filtering = true;
                    list.BeginUpdate();
                    list.Items.Clear();
                    foreach (var c in catalog.All.Where(c => c.Matches(filter.Text.Trim())).OrderByDescending(c => pool.Contains(c.Id)).ThenBy(c => c.DisplayName))
                        list.Items.Add(c, pool.Contains(c.Id));
                    list.EndUpdate();
                    filtering = false;
                };
                list.ItemCheck += (sender, args) =>
                {
                    if (filtering) return;
                    var id = ((Champion)list.Items[args.Index]).Id;
                    if (args.NewValue == CheckState.Checked) pool.Add(id);
                    else pool.Remove(id);
                };
                filter.TextChanged += (sender, args) => populate();
                populate();
                dialog.Shown += (sender, args) => filter.Focus();
                dialogOpen = true;
                try { if (dialog.ShowDialog(this) != DialogResult.OK) return; }
                finally { dialogOpen = false; }
                preferences.SetPool(role, pool);
                PersistPreferences();
                Render();
            }
        }

        private void FocusSearch()
        {
            search.Focus();
            search.SelectAll();
        }

        private void UpdateSuggestions()
        {
            if (settingSearch) return;
            if (opponent != null) { opponent = null; CancelOtherRequests(); Render(); return; }
            var query = search.Text.Trim();
            suggestions.Items.Clear();
            if (query.Length > 0)
            {
                var matches = catalog.All.Where(champion => champion.Matches(query))
                    .OrderByDescending(champion => champion.Name == query || champion.English.Equals(query, StringComparison.OrdinalIgnoreCase))
                    .ThenByDescending(champion => champion.Name.StartsWith(query, StringComparison.OrdinalIgnoreCase) ||
                        champion.English.StartsWith(query, StringComparison.OrdinalIgnoreCase))
                    .ThenBy(champion => champion.DisplayName).Take(12).Cast<object>().ToArray();
                suggestions.Items.AddRange(matches);
            }
            if (suggestions.Items.Count > 0)
            {
                suggestions.Height = Math.Min(suggestions.Items.Count, 6) * suggestions.ItemHeight + 4;
                suggestions.SelectedIndex = 0;
            }
            suggestions.Visible = suggestions.Items.Count > 0;
        }

        private void SearchKeyDown(object sender, KeyEventArgs e)
        {
            if (opponent != null && search.TextLength == 0 && (e.KeyCode == Keys.Back || e.KeyCode == Keys.Delete))
            {
                SelectOpponent(null);
                e.SuppressKeyPress = true;
                return;
            }
            if (!suggestions.Visible) return;
            if (e.KeyCode == Keys.Enter && suggestions.SelectedItem is Champion)
                SelectOpponent((Champion)suggestions.SelectedItem);
            else if (e.KeyCode == Keys.Down || e.KeyCode == Keys.Up)
                suggestions.SelectedIndex = Math.Max(0, Math.Min(suggestions.Items.Count - 1,
                    suggestions.SelectedIndex + (e.KeyCode == Keys.Down ? 1 : -1)));
            else return;
            e.SuppressKeyPress = true;
        }

        private async void SelectOpponent(Champion champion)
        {
            opponent = champion;
            settingSearch = true;
            search.Clear();
            settingSearch = false;
            suggestions.Visible = false;
            Render();
            FocusSearch();
            await RefreshAsync();
        }

        private void CancelOtherRequests()
        {
            foreach (var pair in requests.ToArray())
            {
                if (pair.Key == LaneKey || (opponent != null && (pair.Key == EnemyKey || pair.Key == GuideKey))) continue;
                requests.Remove(pair.Key);
                pair.Value.Cancel();
            }
        }

        private Task RefreshAsync(bool force = false)
        {
            CancelOtherRequests();
            var lane = LoadAsync(preferences.role, null, force);
            if (opponent == null) return lane;
            return Task.WhenAll(lane, LoadAsync(preferences.role, opponent, force, true), LoadAsync(preferences.role, opponent, force));
        }

        private async Task LoadAsync(string role, Champion enemy, bool force, bool guide = false)
        {
            var key = role + "/" + (enemy == null ? "lane" : enemy.Id) + (guide ? "/guide" : "");
            if (requests.ContainsKey(key) || (!force && Fresh(key) != null && !errors.ContainsKey(key))) return;
            bool readDisk = !pages.ContainsKey(key);
            if (Expired(key)) pages.Remove(key);
            using (var cancel = new CancellationTokenSource())
            {
                requests.Add(key, cancel);
                errors.Remove(key);
                Render();
                try
                {
                    if (readDisk)
                    {
                        var disk = await Task.Run(() => storage.ReadPage(role, enemy == null ? null : enemy.Id, guide));
                        if (cancel.IsCancellationRequested || IsDisposed) return;
                        if (disk != null)
                        {
                            pages[key] = disk;
                            if (!force) return;
                            Render();
                        }
                    }
                    var page = await (guide ? api.FetchGuideAsync(role, enemy, cancel.Token) : api.FetchAsync(role, enemy, cancel.Token));
                    if (cancel.IsCancellationRequested || IsDisposed) return;
                    pages[key] = page;
                    try { storage.SavePage(page); }
                    catch (Exception error) when (LocalData.IsInputError(error)) { /* This session can still use the result. */ }
                }
                catch (Exception error) when (LocalData.IsInputError(error))
                {
                    if (!cancel.IsCancellationRequested && !IsDisposed)
                        errors[key] = error is InvalidDataException ? error.Message : "Check your connection and refresh.";
                }
                finally
                {
                    CancellationTokenSource current;
                    if (requests.TryGetValue(key, out current) && current == cancel)
                    {
                        requests.Remove(key);
                        if (!IsDisposed && !Disposing) Render();
                    }
                }
            }
        }

        private void ShowAbout()
        {
            dialogOpen = true;
            try
            {
                MessageBox.Show(this,
                    UiText.About,
                    UiText.AboutTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            finally { dialogOpen = false; }
        }

        private void SetStatus(string message)
        {
            var shortcut = !IsHandleCreated ? "Ctrl+Shift+F10" : hotkeyLabel;
            status.Text = (string.IsNullOrEmpty(message) ? "" : message + "  ·  ") + (shortcut ?? UiText.HotkeyError + hotkeyError + UiText.TrayFallback);
        }

        private void PersistPreferences()
        {
            try { storage.SavePreferences(preferences); }
            catch (Exception error) when (LocalData.IsInputError(error)) { SetStatus(UiText.SaveError); }
        }
    }
}
