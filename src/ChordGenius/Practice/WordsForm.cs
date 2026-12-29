namespace ChordGenius.Practice;

/// <summary>A place to paste the words of a song.</summary>
internal sealed class WordsForm : Form
{
    private readonly TextBox box = new() { Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true, Dock = DockStyle.Fill, Font = new Font("Segoe UI", 11f), MaxLength = 200_000 };

    public WordsForm(string song, string words)
    {
        Text = $"Words of {song}";
        ClientSize = new Size(620, 720);
        MinimumSize = new Size(420, 360);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = MaximizeBox = false;
        Padding = new Padding(12);
        Font = new Font("Segoe UI", 10f);

        var explain = new Label
        {
            Dock = DockStyle.Top, AutoSize = false, Height = 64,
            Text = "One line of the song on each line. ChordGenius works out which word belongs to which note. Things like [Chorus] and empty lines are skipped. The words stay on this computer.",
        };
        var ok = new Button { Text = "Save", DialogResult = DialogResult.OK, AutoSize = true, Padding = new Padding(12, 4, 12, 4) };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true, Padding = new Padding(12, 4, 12, 4) };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(0, 10, 0, 0) };
        buttons.Controls.AddRange([cancel, ok]);
        box.Text = words.ReplaceLineEndings(Environment.NewLine);
        Controls.AddRange([box, explain, buttons]);
        CancelButton = cancel; // no AcceptButton: Enter begins a new line
        Shown += (_, _) => { box.Select(0, 0); box.Focus(); };
    }

    public string Words => box.Text.ReplaceLineEndings("\n").Trim();
}
