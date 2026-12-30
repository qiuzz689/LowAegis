using System;
using System.Drawing;
using System.Windows.Forms;
using LowAegis.Core;
using LowAegis.App;

namespace LowAegis.App.Pages;

/// <summary>日志页: 订阅 L.Message 输出</summary>
public sealed class LogPage : UserControl
{
    private readonly TextBox _box = new()
    {
        Multiline = true,
        ReadOnly = true,
        Dock = DockStyle.Fill,
        ScrollBars = ScrollBars.Vertical,
        BackColor = Color.FromArgb(24, 24, 28),
        ForeColor = Color.LightGray,
        Font = new Font("Consolas", 9f),
    };

    public LogPage(Form host)
    {
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 42, Padding = new Padding(4) };
        var clear = new Button { Text = "清空", Width = 76 };
        clear.Click += (_, _) => _box.Clear();
        var export = new Button { Text = "导出日志", Width = 88 };
        export.Click += (_, _) => Export();
        top.Controls.Add(clear);
        top.Controls.Add(export);

        Controls.Add(_box);
        Controls.Add(top);
        var hint = new Label
        {
            Text = "日志：所有调度动作与异常记录，排查问题先看这里。",
            Dock = DockStyle.Top, Height = 26, Padding = new Padding(4, 6, 0, 0), Tag = "dim",
        };
        Controls.Add(hint);
        _box.BringToFront();

        L.Message += OnMessage;
        Theme.Apply(this);
    }

    private void OnMessage(string msg)
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(() => OnMessage(msg)); } catch { /* 关闭中 */ }
            return;
        }
        _box.AppendText(msg + Environment.NewLine);
        if (_box.TextLength > 200_000) _box.Clear();
    }

    private void Export()
    {
        using var dlg = new SaveFileDialog
        {
            Filter = "文本|*.txt",
            FileName = $"lowaegis-{DateTime.Now:yyyyMMdd-HHmmss}.txt",
        };
        if (dlg.ShowDialog() == DialogResult.OK)
        {
            System.IO.File.WriteAllText(dlg.FileName, _box.Text);
            L.Info("日志已导出: " + dlg.FileName);
        }
    }
}
