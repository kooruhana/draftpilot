using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DraftPilot
{
    internal sealed class ResultGrid : DataGridView
    {
        public ResultGrid() { DoubleBuffered = true; }
    }

    internal sealed class RoleTab : Button
    {
        private readonly int position;
        public RoleTab(int position) { this.position = position; }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float scale = g.DpiX / 96f;
            g.Clear(BackColor);
            int width = TextRenderer.MeasureText(Text, Font).Width;
            int size = (int)(16 * scale);
            int start = (Width - width - size - 6) / 2;
            var state = g.Save();
            g.TranslateTransform(start, (Height - size) / 2);
            g.ScaleTransform(size / 24f, size / 24f);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(ForeColor, 2.5f))
            {
                if (position == 0 || position == 3)
                {
                    if (position == 3) { g.TranslateTransform(24, 24); g.RotateTransform(180); }
                    g.DrawLines(pen, new[] { new Point(3,20), new Point(3,3), new Point(20,3) });
                    g.DrawRectangle(pen, 9, 9, 7, 7);
                }
                else if (position == 1)
                    g.DrawLines(pen, new[] { new Point(3,6), new Point(10,15), new Point(9,3), new Point(15,17), new Point(21,8), new Point(14,21), new Point(10,20) });
                else if (position == 2)
                {
                    g.DrawLine(pen, 3,20,20,3); g.DrawLine(pen, 7,21,21,7);
                    g.DrawLines(pen, new[] { new Point(3,9),new Point(3,3),new Point(9,3) });
                }
                else
                {
                    g.DrawLines(pen,new[] {new Point(2,6),new Point(9,9),new Point(12,17),new Point(16,9),new Point(22,6)});
                    g.DrawLine(pen,12,13,12,21);
                }
            }
            g.Restore(state);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(start+size+6, 0, width+3, Height), ForeColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            if (Tag is bool && (bool)Tag)
                using (var brush = new SolidBrush(ForeColor)) g.FillRectangle(brush, 0, Height-2, Width, 2);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, ClientRectangle);
        }
    }

    internal sealed class ChampionPoolList : CheckedListBox
    {
        private readonly ChampionArt art;
        public ChampionPoolList(ChampionArt art) { this.art = art; }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            base.OnDrawItem(e);
            if (e.Index < 0 || e.Index >= Items.Count) return;
            var hero = (Champion)Items[e.Index];
            int inset = (int)(22 * e.Graphics.DpiX / 96);
            var bounds = new Rectangle(e.Bounds.Left + inset, e.Bounds.Top, Math.Max(0, e.Bounds.Width-inset), e.Bounds.Height);
            bool selected = (e.State & DrawItemState.Selected) != 0;
            using (var bg = new SolidBrush(selected ? SystemColors.Highlight : BackColor))
                e.Graphics.FillRectangle(bg, bounds);
            var face = art.Face(hero.Id);
            int size = Math.Max(1, bounds.Height - 2);
            if (face != null) e.Graphics.DrawImage(face, bounds.X, bounds.Y+1, size, size);
            bounds.X += size + 5;
            bounds.Width = Math.Max(0,bounds.Width-size-5);
            TextRenderer.DrawText(e.Graphics, hero.DisplayName, Font, bounds, selected ? SystemColors.HighlightText : ForeColor,
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }
    }

    internal sealed class EnemyCard : Panel
    {
        private readonly ChampionArt art;
        private readonly Font title = new Font("Microsoft YaHei UI", 16, FontStyle.Bold);
        private readonly Font small = new Font("Microsoft YaHei UI", 9);
        private readonly Font english = new Font("Georgia", 12, FontStyle.Italic);
        public Champion Enemy;
        public string Role;

        public EnemyCard(ChampionArt art) { this.art = art; DoubleBuffered = true; }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (Enemy == null || Width < 2 || Height < 2) return;
            var g = e.Graphics;
            var bounds = ClientRectangle;
            var bg = art.Banner(Enemy.Id);
            if (bg != null) g.DrawImage(bg, bounds);
            using (var overlay = new LinearGradientBrush(bounds, Color.FromArgb(252,13,29,38), Color.FromArgb(30,9,20,28), 0f))
                g.FillRectangle(overlay,bounds);
            float scale = g.DpiX / 96f;
            int size = (int)(48 * scale), x = (int)(17 * scale), y = (Height-size)/2;
            var faceRect = new Rectangle(x,y,size,size);
            var face = art.Face(Enemy.Id);
            if (face != null)
            {
                var state = g.Save();
                using (var path = new GraphicsPath()) { path.AddEllipse(faceRect); g.SetClip(path); g.DrawImage(face, faceRect); }
                g.Restore(state);
            }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var gold = Color.FromArgb(204,177,119);
            using (var pen = new Pen(gold, 2*scale)) g.DrawEllipse(pen,faceRect);
            x += size + (int)(12*scale);
            TextRenderer.DrawText(g,UiText.EnemyPrefix + Role,small,new Point(x,y-1),gold,TextFormatFlags.NoPadding);
            var name = Enemy.DisplayName;
            var pos = new Point(x, y+(int)(18*scale));
            TextRenderer.DrawText(g,name,title,pos,ForeColor,TextFormatFlags.NoPadding);
            int nameWidth = TextRenderer.MeasureText(g,name,title,Size.Empty,TextFormatFlags.NoPadding).Width;
            if (name != Enemy.English)
                TextRenderer.DrawText(g,Enemy.English,english,new Point(pos.X+nameWidth+8,pos.Y+(int)(6*scale)),Color.Gainsboro,TextFormatFlags.NoPadding);
            using (var pen = new Pen(Color.FromArgb(110,98,70))) g.DrawRectangle(pen,0,0,Width-1,Height-1);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { title.Dispose(); small.Dispose(); english.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
