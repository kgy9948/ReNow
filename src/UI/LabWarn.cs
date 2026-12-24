using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ReplayLite.UI
{
    /// <summary>
    /// 실험실 시스템 튜닝을 켤 때의 경고 창: 무엇을 바꾸는지 · 생길 수 있는 문제 · 되돌리는 법을 보여 주고
    /// '이해했고 켭니다' 를 눌러야 true. 위험이 큰 것은 문구를 직접 입력해야 버튼이 눌림.
    /// </summary>
    public static class LabWarn
    {
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        /// <param name="changes">바꾸는 값 (키 › 이름: 지금 → 새 값), 줄마다</param>
        /// <param name="typed">입력해야 하는 문구 (null = 버튼만)</param>
        public static bool Ask(IWin32Window owner, string title, string changes, string risks, string undo, string typed)
        {
            var t = T.Cur;
            using (var f = new Form
            {
                Text = "Rewynd — " + I18n.T(title), StartPosition = FormStartPosition.CenterParent,
                FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false,
                BackColor = t.Window, ForeColor = t.Text, Font = t.Font, KeyPreview = true,
                ClientSize = new Size(T.Dpi(620), T.Dpi(200)), AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink
            })
            {
                try { f.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
                if (t.Dark) f.HandleCreated += (s, e) => { try { int on = 1; DwmSetWindowAttribute(f.Handle, 20, ref on, 4); } catch { } };
                f.KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) f.DialogResult = DialogResult.Cancel; };
                int w = T.Dpi(580);
                var root = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(T.Dpi(20), T.Dpi(16), T.Dpi(20), T.Dpi(8)), BackColor = t.Window };
                Label Lbl(string s, Color c, Font font = null, int top = 0) =>
                    new Label { Text = s, AutoSize = true, MaximumSize = new Size(w, 0), ForeColor = c, BackColor = t.Window, Font = font ?? t.Font, Margin = new Padding(0, T.Dpi(top), 0, T.Dpi(4)) };

                root.Controls.Add(Lbl("⚠ " + I18n.T("Windows 시스템 설정을 바꾸는 실험 기능입니다"), t.Warn, t.CardTitle));
                root.Controls.Add(Lbl(I18n.T(title), t.Text, t.Bold, 2));
                root.Controls.Add(Lbl(I18n.T("바꾸는 값"), t.SubText, t.Bold, 8));
                var ch = Lbl(changes, t.Text); ch.Font = new Font("Consolas", t.Font.Size); root.Controls.Add(ch);
                root.Controls.Add(Lbl(I18n.T("생길 수 있는 문제"), t.SubText, t.Bold, 8));
                root.Controls.Add(Lbl(I18n.T(risks), t.Text));
                root.Controls.Add(Lbl(I18n.T("되돌리는 법"), t.SubText, t.Bold, 8));
                root.Controls.Add(Lbl(I18n.T(undo), t.Text));

                var ok = new TButton(I18n.T("이해했고 켭니다"), BtnKind.Danger);
                var cancel = new TButton(I18n.T("취소"), BtnKind.Normal);
                ok.Click += (s, e) => f.DialogResult = DialogResult.OK;
                cancel.Click += (s, e) => f.DialogResult = DialogResult.Cancel;
                if (typed != null)
                {
                    root.Controls.Add(Lbl(I18n.T("계속하려면 아래 칸에 다음 문구를 그대로 입력하세요: ") + typed, t.Warn, t.Bold, 10));
                    var box = new TInput(T.Dpi(260)) { Margin = new Padding(0, T.Dpi(2), 0, T.Dpi(6)) };
                    ok.Enabled = false;
                    box.Box.TextChanged += (s, e) => ok.Enabled = box.Text.Trim() == typed;
                    root.Controls.Add(box);
                }
                var bar = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Width = w, MinimumSize = new Size(w, 0), Margin = new Padding(0, T.Dpi(12), 0, T.Dpi(8)), BackColor = t.Window };
                cancel.Margin = new Padding(T.Dpi(8), 0, 0, 0);
                bar.Controls.Add(cancel); bar.Controls.Add(ok);
                root.Controls.Add(bar);
                f.Controls.Add(root);
                f.AcceptButton = null; f.CancelButton = null;
                f.Shown += (s, e) => cancel.Focus();   // 기본은 '취소' 쪽
                return f.ShowDialog(owner) == DialogResult.OK;
            }
        }
    }
}
