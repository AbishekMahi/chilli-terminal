using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

// The two small windows of the setup, in the colours of the program.
abstract class PageForm : Form
{
    static readonly Color Bg = Color.FromArgb(17, 17, 17),
        Fg = Color.FromArgb(230, 230, 230),
        Muted = Color.FromArgb(160, 160, 160),
        Accent = Color.FromArgb(232, 133, 95);
    readonly TableLayoutPanel page = new TableLayoutPanel
    {
        Dock = DockStyle.Fill,
        ColumnCount = 1,
        Padding = new Padding(28, 24, 28, 20),
    };
    protected FlowLayoutPanel Buttons;

    protected PageForm(string title)
    {
        Text = title;
        BackColor = Bg;
        ForeColor = Fg;
        Font = new Font("Segoe UI", 10);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(520, 300);
        try
        {
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        }
        catch { } // then the usual icon of Windows
        Controls.Add(page);
    }

    // a new page: a title, one line in white, the others in grey
    protected void Page(string head, params string[] lines)
    {
        page.SuspendLayout();
        foreach (Control c in page.Controls.Cast<Control>().ToArray())
            c.Dispose();
        page.Controls.Clear();
        page.RowStyles.Clear();
        int width = page.ClientSize.Width - page.Padding.Horizontal;
        page.Controls.Add(
            new Label
            {
                Text = head,
                Font = new Font("Segoe UI", 15, FontStyle.Bold),
                AutoSize = true,
                MaximumSize = new Size(width, 0),
                Margin = new Padding(0, 0, 0, 10),
            }
        );
        for (int i = 0; i < lines.Length; i++)
            page.Controls.Add(
                new Label
                {
                    Text = lines[i],
                    AutoSize = true,
                    MaximumSize = new Size(width, 0),
                    Margin = new Padding(0, 0, 0, 10),
                    ForeColor = i == 0 ? Fg : Muted,
                    UseMnemonic = false,
                }
            );
        Buttons = null;
        page.ResumeLayout();
    }

    protected T Put<T>(T c)
        where T : Control
    {
        page.Controls.Add(c);
        return c;
    }

    protected Button Add(string text, bool main, Action act)
    {
        if (Buttons == null)
        {
            page.Controls.Add(new Panel { Height = 1, Dock = DockStyle.Fill });
            page.RowStyles.Clear();
            for (int i = 0; i < page.Controls.Count - 1; i++)
                page.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Buttons = Put(new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0) });
        }
        var button = new Button
        {
            Text = text,
            AutoSize = true,
            FlatStyle = FlatStyle.Flat,
            BackColor = main ? Accent : Bg,
            ForeColor = main ? Color.FromArgb(26, 13, 7) : Fg,
            Font = new Font("Segoe UI", 10, main ? FontStyle.Bold : FontStyle.Regular),
            Padding = new Padding(8, 3, 8, 3),
            Margin = new Padding(0, 0, 8, 0),
            UseVisualStyleBackColor = false,
        };
        button.FlatAppearance.BorderColor = main ? Accent : Color.FromArgb(80, 80, 80);
        button.Click += (s, e) => act();
        Buttons.Controls.Add(button);
        if (main)
        {
            AcceptButton = button;
            if (page.Parent == this)
                ActiveControl = button;
        }
        return button;
    }

    protected bool Busy; // the window stays open until the work is done

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (Busy)
            e.Cancel = true;
        base.OnFormClosing(e);
    }

    // job runs on a thread of its own, then on the window's thread, with the error or null
    protected void Work(Action job, Action<Exception> then)
    {
        Busy = true;
        var thread = new Thread(() =>
        {
            Exception error = null;
            try
            {
                job();
            }
            catch (Exception ex)
            {
                error = ex;
            }
            BeginInvoke(
                new Action(() =>
                {
                    Busy = false;
                    then(error);
                })
            );
        })
        {
            IsBackground = true,
        };
        thread.SetApartmentState(ApartmentState.STA); // the shortcut needs it
        thread.Start();
    }
}

sealed class SetupForm : PageForm
{
    readonly Install install;

    public SetupForm(Install install)
        : base("Chilli " + install.New + " setup")
    {
        this.install = install;
        Load += (s, e) =>
        {
            if (install.Old == null)
                Page(
                    "Install Chilli " + install.New,
                    "A terminal that keeps your AI agent sessions running, even when its window is closed.",
                    "It is installed for you only and needs no administrator. You can remove it in Windows Settings > Apps.\r\n\r\nFolder: "
                        + Install.Root
                );
            else
                Page(
                    (
                        install.Old == install.New
                            ? "Install Chilli " + install.New + " again"
                            : "Change Chilli " + install.Old + " to " + install.New
                    ),
                    "Your sessions keep running while this happens, and your settings stay.",
                    "Version " + install.Old + " is kept, so you can go back."
                );
            Add(
                install.Old == null ? "Install"
                    : install.Old == install.New ? "Install again"
                    : "Update",
                true,
                Go
            );
            Add("Cancel", false, Close);
        };
    }

    void Go()
    {
        Page("Copying files…", "This takes a few seconds.");
        var bar = Put(
            new ProgressBar
            {
                Width = 440,
                Height = 8,
                Style = ProgressBarStyle.Continuous,
            }
        );
        Work(
            () =>
                install.Run(p =>
                    BeginInvoke(
                        new Action(() =>
                        {
                            if (!bar.IsDisposed)
                                bar.Value = Math.Min(100, p);
                        })
                    )
                ),
            error =>
            {
                if (error != null)
                    Failed(error);
                else if (Install.OpenWindows().Count > 0)
                    ReadyToReopen();
                else
                    Ready();
            }
        );
    }

    void Failed(Exception error)
    {
        Page(
            "That did not work",
            error.Message,
            install.Old == null ? "Nothing was installed." : "Version " + install.Old + " still works as before."
        );
        Add("Try again", true, Go);
        Add("Close", false, Close);
    }

    void Ready()
    {
        Page("Chilli " + install.New + " is ready", "You find it in the Start menu as \"Chilli\".");
        Add(
            "Open Chilli",
            true,
            () =>
            {
                Install.Open();
                Close();
            }
        );
        Add("Close", false, Close);
    }

    void ReadyToReopen()
    {
        Page(
            "Chilli " + install.New + " is ready",
            "The Chilli window that is open now is still the old version. Reopen it to use the new one.",
            "Only the window closes. Your sessions keep running and come back in it."
        );
        Add("Reopen the window", true, Reopen);
        Add("Later", false, Close);
    }

    void Reopen()
    {
        Page("Reopening…", "If Chilli asks about unsaved files, answer there first.");
        bool reopened = false;
        Work(
            () => reopened = Install.Reopen(),
            error =>
            {
                if (reopened)
                {
                    Close();
                    return;
                }
                Page("The old window is still open", "Close it when you are ready, then start Chilli from the Start menu.");
                Add("Close", true, Close);
            }
        );
    }
}

sealed class UninstallForm : PageForm
{
    readonly Uninstall uninstall;

    public UninstallForm(Uninstall uninstall)
        : base("Remove Chilli")
    {
        this.uninstall = uninstall;
        Load += (s, e) =>
        {
            bool running = this.uninstall.Running().Count > 0;
            Page(
                "Remove Chilli?",
                running
                    ? "Chilli is running. All sessions in it will end, and programs running in them stop."
                    : "The program and its Start menu entry are removed.",
                "Your projects and files are not touched."
            );
            var data = Put(
                new CheckBox
                {
                    Text = "Also delete my Chilli settings and launchers",
                    AutoSize = true,
                    FlatStyle = FlatStyle.Flat,
                    Margin = new Padding(0, 0, 0, 10),
                }
            );
            Add(running ? "End sessions and remove" : "Remove", true, () => Go(data.Checked));
            Add("Cancel", false, Close);
        };
    }

    void Go(bool deleteData)
    {
        Page("Removing…", "This takes a few seconds.");
        List<string> left = null;
        Work(
            () => left = uninstall.Run(deleteData),
            error =>
            {
                if (error != null || left.Count > 0)
                    Page(
                        "Chilli was removed, but not completely",
                        "These could not be deleted. A restart of Windows usually frees them:",
                        error != null ? error.Message : string.Join("\r\n", left.Take(4))
                    );
                else
                    Page(
                        "Chilli was removed",
                        deleteData ? "Your Chilli settings were deleted too." : "Your settings were kept, in case you install it again."
                    );
                Add("Close", true, Close);
            }
        );
    }
}
