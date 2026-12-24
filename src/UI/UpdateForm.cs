using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ReplayLite.UI
{
    /// <summary>ReNow 업데이트 창: 새 버전 확인 → ReNow 변경 내역 → 받아서 설치 → 다시 열기. 모두 앱 안에서 하고 브라우저를 열지 않는다</summary>
    public sealed class UpdateForm : ThemedForm
    {
        readonly TrayApp _app;
        readonly Label _head, _sub, _status;
        readonly RichTextBox _notes;
        readonly TProgress _bar;
        readonly TButton _install, _close;
        UpdateCheck.Release _r;
        CancellationTokenSource _cts;
        string _file;      // 받아 둔 파일
        bool _busy, _recShown;

        /// <summary>도우미를 띄웠음 → 부른 쪽이 ReNow 를 끝낸다</summary>
        public bool Installing { get; private set; }

        public UpdateForm(TrayApp app, UpdateCheck.Release known = null)
        {
            _app = app;
            T.DpiScale = T.FormScale(this);
            var t = T.Cur;
            Text = "Rewynd 업데이트";
            Subtitle = "v" + UpdateCheck.CurrentText;
            ShowMinMax = false;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            ClientSize = new Size(T.Dpi(620), T.Dpi(460));
            MinimumSize = new Size(T.Dpi(440), T.Dpi(200));
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, BackColor = t.Window, Padding = new Padding(T.Dpi(24), T.Dpi(16), T.Dpi(24), T.Dpi(14)) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < 6; i++) root.RowStyles.Add(i == 2 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
            _head = new Label { AutoSize = true, Font = t.Header, ForeColor = t.Text, BackColor = Color.Transparent, Margin = new Padding(0, 0, 0, T.Dpi(4)) };
            _sub = new Label { AutoSize = true, ForeColor = t.SubText, BackColor = Color.Transparent, Margin = new Padding(0, 0, 0, T.Dpi(10)) };
            _notes = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = t.Window, ForeColor = t.Text, Font = t.Font, DetectUrls = false, Visible = false };
            _bar = new TProgress(570) { Margin = new Padding(0, T.Dpi(12), 0, 0), Visible = false };
            _status = new Label { AutoSize = true, ForeColor = t.SubText, BackColor = Color.Transparent, Margin = new Padding(0, T.Dpi(8), 0, 0), Visible = false };
            _install = new TButton("받아서 설치", BtnKind.Primary, "\uE896") { Visible = false };
            _close = new TButton("닫기", BtnKind.Normal, "\uE711");
            var bar = L.Row(_install, _close);
            foreach (Control b in bar.Controls) b.Margin = new Padding(0, T.Dpi(10), T.Dpi(6), 0);
            root.Controls.Add(_head, 0, 0);
            root.Controls.Add(_sub, 0, 1);
            root.Controls.Add(_notes, 0, 2);
            root.Controls.Add(_bar, 0, 3);
            root.Controls.Add(_status, 0, 4);
            root.Controls.Add(bar, 0, 5);
            Controls.Add(root);

            _install.Click += async (s, e) => await Install();
            _close.Click += (s, e) => Close();
            _app.StatusChanged += RecTick;
            FormClosed += (s, e) => { _app.StatusChanged -= RecTick; _cts?.Cancel(); };
            if (known != null) Shown += (s, e) => ShowResult(known);
            else Shown += async (s, e) => await Check();
        }

        async Task Check()
        {
            _head.Text = I18n.T("업데이트 확인 중…");
            _sub.Text = I18n.T("지금 버전: v") + UpdateCheck.CurrentText; Fit();
            var r = await UpdateCheck.Latest();
            if (IsDisposed) return;
            ShowResult(r);
        }

        /// <summary>변경 내역이 없으면 창을 내용 높이로 줄임 (빈 자리 없이)</summary>
        void Fit()
        {
            if (_notes.Visible) { if (ClientSize.Height < T.Dpi(400)) ClientSize = new Size(ClientSize.Width, T.Dpi(460)); return; }
            var root = _notes.Parent;
            int h = root.Padding.Vertical + T.Dpi(8) + root.Controls.Cast<Control>().Where(c => c != _notes && c.Visible).Sum(c => c.Height + c.Margin.Vertical);
            ClientSize = new Size(ClientSize.Width, Math.Max(T.Dpi(150), h));
        }

        void Say(string s) { _status.Text = s; _status.Visible = s.Length > 0; }

        void ShowResult(UpdateCheck.Release r)
        {
            _r = r;
            string cur = UpdateCheck.CurrentText;
            if (r.Error != null)
            {
                _head.Text = I18n.T("업데이트를 확인하지 못했습니다");
                _sub.Text = I18n.T(r.Error) + "\n" + I18n.T("지금 버전: v") + cur;
            }
            else if (r.Newer)
            {
                _head.Text = "Rewynd " + r.Ver.ToString(3) + I18n.T(" 이 나왔습니다");
                _sub.Text = I18n.T("지금 버전: v") + cur;
                _install.Visible = true;
                string notes = MyLanguage(r.Notes);
                if (notes.Length > 0) { ChangelogForm.Render(_notes, notes); _notes.Visible = true; }
                RecChanged();
            }
            else
            {
                _head.Text = I18n.T("최신 버전입니다");
                _sub.Text = I18n.T("지금 버전: v") + cur;
            }
            Fit();
        }

        /// <summary>변경 내역은 한국어 · --- · 영어 순서로 적는다 → 지금 언어 부분만</summary>
        static string MyLanguage(string md)
        {
            var p = Regex.Split((md ?? "").Replace("\r", ""), @"^---\s*$", RegexOptions.Multiline);
            return (p.Length == 2 ? p[I18n.En ? 1 : 0] : md ?? "").Trim();
        }

        bool Recording => _app.Rec.State != RecState.Off;

        void RecTick() { if (Recording != _recShown) RecChanged(); }

        /// <summary>녹화 중에는 설치 단추를 막고 이유를 보여 준다 (끝나면 다시 켬)</summary>
        void RecChanged()
        {
            if (IsDisposed || _busy || !_install.Visible) return;
            _recShown = Recording;
            _install.Enabled = !Recording;
            Say(Recording ? I18n.T("녹화 중에는 설치하지 않습니다. 녹화 종료를 누른 뒤 설치해 주세요.")
                : _file != null ? I18n.T(_app.Settings.NoRelaunch ? "다 받았습니다. 설치를 누르면 Rewynd 를 닫고 새 버전을 설치합니다." : "다 받았습니다. 설치를 누르면 Rewynd 가 닫혔다가 새 버전으로 다시 열립니다.") : "");
        }

        async Task Install()
        {
            if (_r == null || _busy) return;
            if (Recording) { RecChanged(); return; }
            _busy = true;
            _install.Enabled = false;
            _cts = new CancellationTokenSource();
            try
            {
                if (_file == null || !File.Exists(_file))
                {
                    _bar.Value = 0; _bar.Visible = true;
                    Say(I18n.T("받는 중… ") + "0%");
                    string path = await UpdateCheck.Download(_r, p => { try { BeginInvoke((Action)(() => { _bar.Value = p / 100.0; if (_busy) Say(I18n.T("받는 중… ") + p + "%"); })); } catch { } }, _cts.Token);
                    if (IsDisposed) return;
                    _file = path;
                    _install.Text = "설치";
                    _install.Fit();
                }
                // 받는 동안 녹화를 시작했으면 설치하지 않고 기다린다
                if (Recording) { _busy = false; RecChanged(); return; }
                Say(I18n.T(_app.Settings.NoRelaunch ? "설치를 시작합니다. 끝나도 Rewynd 는 켜지지 않습니다." : "설치를 시작합니다. Rewynd 가 닫혔다가 다시 열립니다."));
                Log.Write("업데이트: v" + UpdateCheck.CurrentText + " → " + _r.Tag + (UpdateApply.Portable ? " (포터블) " : " (설치판) ") + _file);
                UpdateApply.Start(_file, _r.Ver.ToString(3), _app.ActiveTheme, !_app.Settings.NoRelaunch);
                Installing = true;
                Close();
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (IsDisposed) return;
                Log.Write("업데이트 실패: " + ex.Message);
                _busy = false; _bar.Visible = false;
                RecChanged();
                Say(I18n.T("받지 못했습니다: ") + I18n.T(ex.Message));
            }
        }
    }
}
