using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ReplayLite.UI
{
    /// <summary>업데이트 확인 창: GitHub 최신 릴리스와 비교 · 새 버전이면 변경 내역과 '받아서 설치'</summary>
    public sealed class UpdateForm : ThemedForm
    {
        readonly Label _head, _sub, _status;
        readonly RichTextBox _notes;
        readonly TButton _install, _page, _close;
        UpdateCheck.Release _r;
        CancellationTokenSource _cts;

        public UpdateForm(UpdateCheck.Release known = null)
        {
            T.DpiScale = T.FormScale(this);
            var t = T.Cur;
            Text = "ReNow 업데이트";
            Subtitle = "v" + UpdateCheck.CurrentText;
            ShowMinMax = false;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            ClientSize = new Size(T.Dpi(620), T.Dpi(460));
            MinimumSize = new Size(T.Dpi(440), T.Dpi(200));
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, BackColor = t.Window, Padding = new Padding(T.Dpi(24), T.Dpi(16), T.Dpi(24), T.Dpi(14)) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _head = new Label { AutoSize = true, Font = t.Header, ForeColor = t.Text, BackColor = Color.Transparent, Margin = new Padding(0, 0, 0, T.Dpi(4)) };
            _sub = new Label { AutoSize = true, ForeColor = t.SubText, BackColor = Color.Transparent, Margin = new Padding(0, 0, 0, T.Dpi(10)) };
            _notes = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = t.Window, ForeColor = t.Text, Font = t.Font, DetectUrls = true, Visible = false };
            _notes.LinkClicked += (s, e) => Open(e.LinkText);
            _install = new TButton("받아서 설치", BtnKind.Primary, "") { Visible = false };
            _page = new TButton("GitHub 에서 보기", BtnKind.Normal, "");
            _close = new TButton("닫기", BtnKind.Normal, "");
            _status = new Label { AutoSize = true, ForeColor = t.SubText, BackColor = Color.Transparent, Margin = new Padding(T.Dpi(8), T.Dpi(8), 0, 0) };
            var bar = L.Row(_install, _page, _close, _status);
            foreach (Control b in bar.Controls) b.Margin = new Padding(0, T.Dpi(10), T.Dpi(6), 0);
            root.Controls.Add(_head, 0, 0);
            root.Controls.Add(_sub, 0, 1);
            root.Controls.Add(_notes, 0, 2);
            root.Controls.Add(bar, 0, 3);
            Controls.Add(root);

            _install.Click += async (s, e) => await Install();
            _page.Click += (s, e) => Open(_r?.Url ?? UpdateCheck.RepoUrl + "/releases");
            _close.Click += (s, e) => Close();
            FormClosed += (s, e) => _cts?.Cancel();
            if (known != null) Shown += (s, e) => ShowResult(known);
            else Shown += async (s, e) => await Check();
        }

        static void Open(string url) { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { } }

        async Task Check()
        {
            _head.Text = I18n.T("업데이트 확인 중…");
            _sub.Text = I18n.T("GitHub 저장소: ") + UpdateCheck.RepoUrl; Fit();
            var r = await UpdateCheck.Latest();
            if (IsDisposed) return;
            ShowResult(r);
        }

        /// <summary>변경 내역이 없으면 창을 내용 높이로 줄임 (빈 자리 없이)</summary>
        void Fit()
        {
            if (_notes.Visible) { if (ClientSize.Height < T.Dpi(400)) ClientSize = new Size(ClientSize.Width, T.Dpi(460)); return; }
            var root = _notes.Parent;
            int h = root.Padding.Vertical + _head.Height + _head.Margin.Vertical + _sub.Height + _sub.Margin.Vertical + _install.Parent.Height + _install.Parent.Margin.Vertical + T.Dpi(8);
            ClientSize = new Size(ClientSize.Width, Math.Max(T.Dpi(150), h));
        }

        void ShowResult(UpdateCheck.Release r)
        {
            _r = r;
            string cur = UpdateCheck.CurrentText;
            if (r.Error != null)
            {
                _head.Text = I18n.T("업데이트를 확인하지 못했습니다");
                _sub.Text = I18n.T(r.Error) + "\n" + I18n.T("지금 버전: v") + cur;
                Fit();
                return;
            }
            string latest = r.Ver.ToString(3);
            if (r.Newer)
            {
                _head.Text = I18n.T("새 버전이 있습니다: v") + latest;
                _sub.Text = I18n.T("지금 버전: v") + cur + "  ·  " + I18n.T("GitHub 릴리스 ") + r.Tag;
                // 포터블: 설치 프로그램은 다른 폴더 · 다른 설정으로 깔리므로 zip 을 받게 한다
                if (Brand.PortableDir != null) { _sub.Text += "\n" + I18n.T("포터블 판입니다: Portable zip 을 받아 이 폴더에 덮어쓰면 설정이 그대로 남습니다"); _sub.MaximumSize = new Size(T.Dpi(570), 0); }
                else _install.Visible = r.SetupUrl != null;
                if (r.Notes.Trim().Length > 0) { ChangelogForm.Render(_notes, r.Notes); _notes.Visible = true; }
            }
            else
            {
                _head.Text = I18n.T("최신 버전입니다");
                _sub.Text = I18n.T("지금 버전: v") + cur + "  ·  " + I18n.T("GitHub 최신 릴리스: v") + latest;
            }
            Fit();
        }

        async Task Install()
        {
            if (_r == null) return;
            _install.Enabled = false;
            _cts = new CancellationTokenSource();
            try
            {
                string path = await UpdateCheck.Download(_r, p => BeginInvoke((Action)(() => _status.Text = I18n.T("받는 중… ") + p + "%")), _cts.Token);
                if (IsDisposed) return;
                _status.Text = I18n.T("설치 프로그램을 엽니다 · ReNow 는 설치하는 동안 닫힙니다");
                Log.Write("업데이트: " + _r.Tag + " 설치 프로그램 실행 " + path);
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(path) });
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (IsDisposed) return;
                _status.Text = I18n.T("받지 못했습니다: ") + ex.Message;
                _install.Enabled = true;
            }
        }
    }
}
