using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal static class Program
{
    [DllImport("user32.dll")]
    private static extern IntPtr SetProcessDpiAwarenessContext(IntPtr value);

    [STAThread]
    private static void Main(string[] args)
    {
        try { SetProcessDpiAwarenessContext((IntPtr)(-4)); } catch { }
        string title = "WH-Fixture";
        string hex = "#B41E46";
        int x = 160, y = 140, w = 720, h = 420, extra = 0;
        bool borderless = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--borderless") { borderless = true; continue; }
            if (i + 1 >= args.Length) { break; }
            if (args[i] == "--title") { title = args[++i]; }
            else if (args[i] == "--color") { hex = args[++i]; }
            else if (args[i] == "--x") { x = int.Parse(args[++i]); }
            else if (args[i] == "--y") { y = int.Parse(args[++i]); }
            else if (args[i] == "--w") { w = int.Parse(args[++i]); }
            else if (args[i] == "--h") { h = int.Parse(args[++i]); }
            else if (args[i] == "--extra") { extra = int.Parse(args[++i]); }
        }

        Application.EnableVisualStyles();
        var main = MakeForm(title, hex, x, y, w, h, borderless);
        var extras = new List<Form>();
        main.Shown += (s, e) =>
        {
            for (int k = 1; k <= extra; k++)
            {
                var f = MakeForm(title + "-P" + (k + 1), hex, x + ((k % 8) * 24), y + ((k / 8) * 24), w, h, borderless);
                extras.Add(f);
                f.Show();
            }
            main.Activate();
        };
        main.FormClosed += (s, e) =>
        {
            foreach (var f in extras) { if (!f.IsDisposed) { f.Close(); } }
        };
        Application.Run(main);
    }

    private static Form MakeForm(string title, string hex, int x, int y, int w, int h, bool borderless)
    {
        return new Form
        {
            Text = title,
            BackColor = ColorTranslator.FromHtml(hex),
            FormBorderStyle = borderless ? FormBorderStyle.None : FormBorderStyle.Sizable,
            StartPosition = FormStartPosition.Manual,
            Location = new Point(x, y),
            ClientSize = new Size(w, h),
            AutoScaleMode = AutoScaleMode.None,
            ShowInTaskbar = !borderless
        };
    }
}
