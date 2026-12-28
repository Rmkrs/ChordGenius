namespace ChordGenius;

/// <summary>Where a window was: its normal position and size, and whether it was maximised.</summary>
internal sealed record WindowPlace(int X, int Y, int Width, int Height, bool Maximized)
{
    /// <summary>Puts a window back where it was and reports every later change. Call before the window is shown.</summary>
    public static void Remember(Form form, WindowPlace? saved, Action<WindowPlace> save)
    {
        var sizable = form.FormBorderStyle == FormBorderStyle.Sizable;
        if (saved is not null && saved.IsVisible)
        {
            form.StartPosition = FormStartPosition.Manual;
            void Restore()
            {
                form.Location = new Point(saved.X, saved.Y);
                if (sizable) form.Size = new Size(saved.Width, saved.Height);
            }
            Restore();
            // Moving to a monitor with another scale resizes the window by itself, so set it once more
            form.Load += (_, _) =>
            {
                Restore();
                if (saved.Maximized) form.WindowState = FormWindowState.Maximized;
            };
        }

        var last = saved;
        void Check()
        {
            if (!form.Visible || form.WindowState == FormWindowState.Minimized || form.FormBorderStyle == FormBorderStyle.None) return;
            var maximized = form.WindowState == FormWindowState.Maximized;
            var bounds = maximized ? form.RestoreBounds : form.Bounds;
            var now = new WindowPlace(bounds.X, bounds.Y, bounds.Width, bounds.Height, maximized);
            if (now == last) return;
            last = now;
            save(now);
        }
        form.Shown += (_, _) =>
        {
            form.ResizeEnd += (_, _) => Check(); // also after moving
            form.Resize += (_, _) => { if (last is null || last.Maximized != (form.WindowState == FormWindowState.Maximized)) Check(); };
            form.FormClosing += (_, _) => Check();
        };
    }

    /// <summary>The monitor it was on may be gone.</summary>
    private bool IsVisible => Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(new Rectangle(X + 20, Y + 5, Math.Max(60, Width - 40), 25)));
}
