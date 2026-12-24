using System;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

// Microsoft's WebView2, which draws Chilli's window, is missing or does not start: one plain page with the official
// link instead of an error box. It uses Windows controls, because the normal page cannot be shown.
partial class MainForm
{
    const string WebView2Page = "https://developer.microsoft.com/microsoft-edge/webview2/consumer/";
    const int NonClientButtonDown = 0xA1,
        OnCaption = 2,
        MissingMargin = 20,
        MissingMinWidth = 240,
        MissingMaxWidth = 560;
    Panel wvMissing;

    void ShowWebViewMissing(Exception ex)
    {
        bool missing = ex is WebView2RuntimeNotFoundException;
        if (!missing)
            try
            {
                missing = string.IsNullOrEmpty(CoreWebView2Environment.GetAvailableBrowserVersionString());
            }
            catch
            {
                missing = true;
            }
        wvMissing?.Dispose();
        wv.Visible = false;
        Color fg = Color.FromArgb(230, 230, 230),
            muted = Color.FromArgb(160, 160, 160),
            accent = Color.FromArgb(232, 133, 95);
        var page = wvMissing = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = BackColor,
            AutoScroll = true,
            AccessibleName = "Chilli needs WebView2",
        };
        // the window has no title bar of its own, so the page moves it
        page.MouseDown += (s, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                ReleaseCapture();
                SendMessage(Handle, NonClientButtonDown, (IntPtr)OnCaption, IntPtr.Zero);
            }
        };
        var col = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            BackColor = Color.Transparent,
        };
        Label Text(string t, float size, Color c, FontStyle st = FontStyle.Regular)
        {
            var l = new Label
            {
                Text = t,
                AutoSize = true,
                ForeColor = c,
                Font = new Font("Segoe UI", size, st),
                Margin = new Padding(0, 0, 0, 12),
                UseMnemonic = false,
            };
            col.Controls.Add(l);
            return l;
        }
        Text(missing ? "One Windows part is missing" : "Chilli could not draw its window", 16, fg, FontStyle.Bold);
        Text(
            missing
                ? "Chilli needs Microsoft Edge WebView2 to draw its window. It is free, comes from Microsoft and is already part of most PCs, but not of this one."
                : "Microsoft Edge WebView2, which draws Chilli's window, did not start. Close Chilli and open it again. If that does not help, install WebView2 again.",
            10.5f,
            fg
        );
        Text("1.  Open Microsoft's page and install WebView2.\r\n2.  Come back here and press \"Try again\".", 10.5f, fg);
        var row = new FlowLayoutPanel
        {
            AutoSize = true,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 4, 0, 14),
        };
        Button Btn(string t, bool main, Action act)
        {
            var b = new Button
            {
                Text = t,
                AutoSize = true,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 10, main ? FontStyle.Bold : FontStyle.Regular),
                Padding = new Padding(8, 4, 8, 4),
                Margin = new Padding(0, 0, 8, 8),
                BackColor = main ? accent : BackColor,
                ForeColor = main ? Color.FromArgb(26, 13, 7) : fg,
                UseVisualStyleBackColor = false,
            };
            b.FlatAppearance.BorderColor = main ? accent : Color.FromArgb(70, 70, 70);
            b.Click += (s, e) => act();
            row.Controls.Add(b);
            return b;
        }
        var go = Btn("Open Microsoft's page", true, () => OpenExternal(WebView2Page));
        Btn(
            "Try again",
            false,
            async () =>
            {
                page.Dispose();
                if (wvMissing == page)
                    wvMissing = null;
                wv.Visible = true;
                await InitAsync();
            }
        );
        Btn("Close Chilli", false, Close);
        col.Controls.Add(row);
        Text(WebView2Page, 9, muted);
        if (!missing)
            Text("Details: " + ex.Message, 9, muted);
        page.Controls.Add(col);
        Controls.Add(page);
        page.BringToFront();
        void Place()
        {
            int w = Math.Clamp(page.ClientSize.Width - 2 * MissingMargin, MissingMinWidth, MissingMaxWidth);
            row.MaximumSize = new Size(w, 0);
            foreach (Control c in col.Controls)
                if (c is Label)
                    c.MaximumSize = new Size(w, 0);
            col.Location = new Point(
                Math.Max(MissingMargin, (page.ClientSize.Width - w) / 2),
                Math.Max(MissingMargin, (page.ClientSize.Height - col.PreferredSize.Height) / 2)
            );
        }
        page.Resize += (s, e) => Place();
        Place();
        go.Select();
    }
}
