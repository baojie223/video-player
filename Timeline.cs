using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

internal sealed class Timeline : Control
{
    private long duration;
    private long position;
    private bool scrubbing;
    public event Action<long> SeekRequested;
    public bool IsScrubbing { get { return scrubbing; } }
    public long Position { get { return position; } }
    private int Inset { get { return Math.Max(6, Height / 4); } }

    public Timeline()
    {
        DoubleBuffered = true;
        AccessibleName = "播放进度";
        AccessibleRole = AccessibleRole.Slider;
        BackColor = PlayerWindow.SidebarColor;
        Cursor = Cursors.Hand;
        TabStop = false;
    }

    public void UpdatePosition(long time, long length)
    {
        if (scrubbing || (position == time && duration == length)) return;
        duration = length;
        position = time;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        int width = Math.Max(1, Width - 2 * Inset);
        int y = Height / 2;
        float x = Inset + (duration > 0 ? width * (float)position / duration : 0);
        using (var rail = new Pen(Color.FromArgb(59, 71, 85), Math.Max(3, Height / 7f)))
        using (var fill = new Pen(PlayerWindow.AccentColor, rail.Width))
        using (var knob = new SolidBrush(PlayerWindow.AccentColor))
        {
            rail.StartCap = rail.EndCap = fill.StartCap = fill.EndCap = LineCap.Round;
            e.Graphics.DrawLine(rail, Inset, y, Inset + width, y);
            if (duration > 0)
            {
                e.Graphics.DrawLine(fill, Inset, y, x, y);
                int radius = Math.Max(4, Height / 5);
                e.Graphics.FillEllipse(knob, x - radius, y - radius, 2 * radius, 2 * radius);
            }
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!Enabled || duration <= 0 || e.Button != MouseButtons.Left) return;
        scrubbing = true;
        Capture = true;
        Preview(e.X);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (scrubbing) Preview(e.X);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!scrubbing || e.Button != MouseButtons.Left) return;
        Preview(e.X);
        scrubbing = false;
        Capture = false;
        if (SeekRequested != null) SeekRequested(position);
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        if (!Capture) scrubbing = false;
        base.OnMouseCaptureChanged(e);
    }

    private void Preview(int x)
    {
        double fraction = (double)(x - Inset) / Math.Max(1, Width - 2 * Inset);
        position = (long)(Math.Max(0, Math.Min(1, fraction)) * duration);
        Invalidate();
    }
}
