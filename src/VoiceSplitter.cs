using System;
using System.Collections.Generic;

namespace ReplayLite
{
    /// <summary>
    /// 장치로 나가는 소리에서 통화 앱(디스코드) 소리를 떼어 낸다: 장치 소리 = 게임 + 통화.
    /// Windows 가 섞기 직전의 통화 앱 소리(프로세스 루프백)는 장치 소리 안에 샘플 그대로 들어 있다 (실측: 위치만 맞추면 빼고 남는 것이 0).
    /// 둘의 위치(몇 샘플 어긋났나)와 크기(장치 음량이 소프트웨어로 걸리는 장치)를 상관으로 찾아 그만큼 뺀다.
    /// 뺀 것이 곧 통화 소리이므로 두 소리를 더하면 언제나 원래 소리와 같다. 못 찾으면 떼지 않고 모두 게임 쪽에 둔다.
    /// '이 앱만 빼고 전부' 녹음을 쓰지 않는 까닭: 녹화하지 않는 다른 장치의 소리(가상 마이크 등)까지 담긴다.
    /// </summary>
    public sealed class VoiceSplitter
    {
        const int Rate = 48000, Hop = 480;
        const int Ahead = 4096;                 // 위치를 찾으려고 미리 보는 길이 (85ms 늦게 내보냄)
        const int Win = 16384, Pad = 2400, Fft = 32768;
        public const double DelaySec = (Ahead + Hop) / (double)Rate;

        /// <summary>스테레오 샘플을 절대 번호로 담아 두는 줄</summary>
        sealed class Line
        {
            float[] _a = new float[Rate * 2 * 2];
            long _base;
            public long End;
            public long Start => _base;
            public void Reset(long at) { _base = End = at; }
            void Room(int n)
            {
                int used = (int)(End - _base);
                if ((used + n) * 2 <= _a.Length) return;
                int keep = Math.Min(used, Rate);                       // 최근 1초만 남김
                if ((keep + n) * 2 > _a.Length) Array.Resize(ref _a, (keep + n) * 4);
                Array.Copy(_a, (used - keep) * 2, _a, 0, keep * 2);
                _base = End - keep;
            }
            public void Add(float[] s, int n) { Room(n); Array.Copy(s, 0, _a, (int)(End - _base) * 2, n * 2); End += n; }
            public void Zero(int n) { Room(n); Array.Clear(_a, (int)(End - _base) * 2, n * 2); End += n; }
            public float At(long i, int ch) => i < _base || i >= End ? 0f : _a[(int)(i - _base) * 2 + ch];
            public float Mono(long i) => At(i, 0) + At(i, 1);
        }

        /// <summary>통화 앱이 소리를 끊었다 다시 내면 위치가 조금 바뀐다 → 끊김 없는 구간마다 따로 찾는다</summary>
        sealed class Span { public long From; public long Lag; public bool Found; public int NextTry, Miss, Sure; }

        readonly Line _dev = new Line(), _voice = new Line();
        readonly List<Span> _spans = new List<Span>();
        readonly Action<float[], float[], int, double> _sink;
        long _pos;                               // 다음에 내보낼 장치 샘플
        double _devT; long _devAt; bool _devOn;  // 장치 소리의 시각 기준점
        double _voiceT; long _voiceAt; bool _voiceOn;
        double _g = 1, _gVar = 1;                // 장치 소리에 섞인 크기와 그 불확실함 (분산)
        double _off = double.NaN;                // 지난번 찾은 위치 - 시각으로 짐작한 위치
        double _cur;                             // 지금 빼는 정도 (0~1, 부드럽게 바꿈)
        readonly float[] _game = new float[Hop * 2], _call = new float[Hop * 2];
        public int Locks { get; private set; }
        public double Gain => _g;

        /// <param name="sink">(게임, 통화, 샘플 수, 첫 샘플의 시각)</param>
        public VoiceSplitter(Action<float[], float[], int, double> sink) { _sink = sink; }

        public void Device(float[] s, int n, double t)
        {
            if (_devOn && Math.Abs((t - _devT) * Rate - (_dev.End - _devAt)) > Rate / 20) { Drain(true); _devOn = false; }
            if (!_devOn)
            {
                _devOn = true; _dev.Reset(_dev.End); _pos = _dev.End; _devT = t; _devAt = _dev.End;
                foreach (var sp in _spans) sp.Found = false;
            }
            _dev.Add(s, n);
            Drain(false);
        }

        public void Voice(float[] s, int n, double t)
        {
            if (_voiceOn)
            {
                double gap = (t - _voiceT) * Rate - (_voice.End - _voiceAt);
                if (Math.Abs(gap) > Rate / 2) _voiceOn = false;
                else if (Math.Abs(gap) > 100)
                {
                    if (gap > 0) _voice.Zero((int)gap);
                    _voiceT = t; _voiceAt = _voice.End; NewSpan();
                }
            }
            if (!_voiceOn) { _voiceOn = true; _voiceT = t; _voiceAt = _voice.End; NewSpan(); }
            _voice.Add(s, n);
        }

        public void VoiceLost() { _voiceOn = false; }

        void NewSpan()
        {
            _spans.Add(new Span { From = _voice.End });
            if (_spans.Count > 8) _spans.RemoveAt(0);
        }

        double TimeOf(long devIndex) => _devT + (devIndex - _devAt) / (double)Rate;
        /// <summary>시각만 보고 짐작한 위치: 통화 번호 = 장치 번호 + 값</summary>
        long Guess(long devIndex) => _voiceAt + (long)Math.Round((TimeOf(devIndex) - _voiceT) * Rate) - devIndex;

        /// <summary>쌓인 만큼 내보낸다. all = 미리 보기 없이 끝까지 (소리가 멈췄을 때)</summary>
        public void Drain(bool all)
        {
            while (_devOn && _dev.End - _pos >= Hop && (all || _dev.End - _pos >= Ahead + Hop))
                Step();
            if (all && _devOn && _dev.End > _pos)   // 자투리
            {
                int n = (int)(_dev.End - _pos);
                for (int i = 0; i < n; i++) for (int c = 0; c < 2; c++) { _game[i * 2 + c] = _dev.At(_pos + i, c); _call[i * 2 + c] = 0; }
                _sink(_game, _call, n, TimeOf(_pos)); _pos += n; _cur = 0;
            }
        }

        Span SpanAt(long voiceIndex)
        {
            for (int i = _spans.Count - 1; i >= 0; i--) if (voiceIndex >= _spans[i].From) return _spans[i];
            return null;
        }

        void Step()
        {
            Span sp = null; double want = 0;
            if (_voiceOn)
            {
                long guess = Guess(_pos);
                sp = SpanAt(_pos + Hop + guess + (double.IsNaN(_off) ? 0 : (long)_off));
                if (sp != null)
                {
                    if (sp.NextTry-- <= 0) { sp.NextTry = sp.Found ? (sp.Sure-- > 0 ? 6 : 25) : sp.Miss > 60 ? 8 : 2; Find(sp, guess); }   // 찾은 뒤에도 0.25초마다 위치 · 크기를 확인. 오래 못 찾으면 드물게
                    if (sp.Found) want = 1;
                }
            }
            double from = _cur, step = (want - from) / Hop;
            for (int i = 0; i < Hop; i++)
            {
                double k = from + step * (i + 1);
                for (int c = 0; c < 2; c++)
                {
                    float x = _dev.At(_pos + i, c), v = k > 0 && sp != null ? (float)(k * _g * _voice.At(_pos + i + sp.Lag, c)) : 0f;
                    _call[i * 2 + c] = v; _game[i * 2 + c] = x - v;
                }
            }
            _cur = want;
            _sink(_game, _call, Hop, TimeOf(_pos));
            _pos += Hop;
        }

        readonly double[] _ar = new double[Fft], _ai = new double[Fft], _w = new double[Fft / 2 + 1];

        /// <summary>
        /// 장치 소리 창 안에서 통화 소리의 위치와 크기를 찾는다.
        /// 주파수마다 장치 소리의 세기로 나눠 보므로(게임 소리가 약한 대역을 믿음) 게임 소리가 훨씬 커도, 말소리처럼 반복되는 소리여도 봉우리가 뾰족하다.
        /// </summary>
        void Find(Span sp, long guess)
        {
            long to = Math.Min(_dev.End, _pos + Hop + Ahead), from = Math.Max(Math.Max(_dev.Start, _devAt), to - Win);
            double near = double.IsNaN(_off) ? 0 : _off;
            from = Math.Max(from, sp.From - guess - (long)near + 200);   // 이 구간의 소리만
            int n = (int)(to - from);
            if (n < 2000) return;
            Array.Clear(_ar, 0, Fft); Array.Clear(_ai, 0, Fft);          // 실수부 = 장치, 허수부 = 통화로 한 번에 변환
            double ev = 0;
            for (int i = 0; i < n; i++) _ar[i] = _dev.Mono(from + i) * Edge(i, n);
            long v0 = from + guess - Pad;
            for (int i = 0; i < n + 2 * Pad; i++) { long q = v0 + i; if (q >= sp.From) { double v = _voice.Mono(q); _ai[i] = v; ev += v * v; } }
            if (ev < 1e-9 * n) return;                                   // 통화 앱이 조용함 (-90dB 아래)
            Dsp.Fft(_ar, _ai, false);
            // 장치 소리의 세기(주파수마다, 이웃 32칸 평균)
            int half = Fft / 2; double total = 0;
            for (int k = 0; k <= half; k++)
            {
                int m = (Fft - k) & (Fft - 1); double xr = (_ar[k] + _ar[m]) / 2, xi = (_ai[k] - _ai[m]) / 2;
                _w[k] = xr * xr + xi * xi; total += _w[k];
            }
            double floor = total / (half + 1) * 1e-5 + 1e-12;
            var smooth = _smooth;
            Smooth(floor);
            for (int k = 0; k <= half; k++)
            {
                int m = (Fft - k) & (Fft - 1);
                double xr = (_ar[k] + _ar[m]) / 2, xi = (_ai[k] - _ai[m]) / 2, vr = (_ai[k] + _ai[m]) / 2, vi = (_ar[m] - _ar[k]) / 2, w = 1 / smooth[k];
                double pr = (vr * xr + vi * xi) * w, pi = (vi * xr - vr * xi) * w;   // V · conj(X) / 세기
                _ar[k] = pr; _ai[k] = pi; _ar[m] = pr; _ai[m] = -pi;
            }
            Dsp.Fft(_ar, _ai, true);
            int all = Peak(0, 2 * Pad), best = all;
            double rms = Noise(all), need = sp.Found ? 9 : 8;
            if (!sp.Found && !double.IsNaN(_off))
            {
                // 다시 이어진 소리는 지난번 자리 가까이에 있다: 좁게 보면 덜 뚜렷해도 믿을 수 있어 더 빨리 찾는다
                int c = Pad + (int)_off, near2 = Peak(Math.Max(0, c - 400), Math.Min(2 * Pad, c + 400));
                if (_ar[near2] > 0.7 * _ar[all]) { best = near2; need = 5.5; }
            }
            double z = _ar[best] / rms;
            int old = sp.Found ? (int)(sp.Lag - guess + Pad) : -1;
            bool same = sp.Found && old >= 0 && old <= 2 * Pad && (z < need || old == best);
            if (!same && z < need) { sp.Miss++; return; }
            long lag = same ? sp.Lag : guess - Pad + best;

            // 찾은 자리에 두 소리를 똑같이 겹쳐 놓고 다시 잰다: 크기 g 와 그 불확실함
            double g = Measure(from, n, lag, floor, out double var);
            if (var <= 0) return;
            if (!same)
            {
                if (g < need * Math.Sqrt(var)) { sp.Miss++; return; }    // 우연히 비슷했을 뿐
                if (sp.Found)
                {
                    // 말소리는 비슷한 모양이 되풀이되므로, 새 자리가 훨씬 뚜렷할 때만 옮긴다 (맞는 자리는 빼고 남는 것이 거의 없어 압도적으로 뚜렷함)
                    double keep = Measure(from, n, sp.Lag, floor, out double kv);
                    double zNew = g / Math.Sqrt(var), zOld = kv > 0 ? keep / Math.Sqrt(kv) : 0;
                    if (zNew < 1.5 * zOld + 5) { Track(sp, keep, kv); return; }
                }
                sp.Miss = 0; sp.Sure = 6;
                sp.Lag = lag; sp.Found = true; Locks++;
                _off = lag - guess;
            }
            Track(sp, g, var);
        }

        double _jump; int _gone;
        /// <summary>잰 크기를 모아 간다. 한 번 튄 값(말이 거의 없는 순간 등)은 믿지 않고, 같은 값이 이어서 두 번 나와야 음량이 바뀐 것으로 본다</summary>
        void Track(Span sp, double g, double var)
        {
            if (var > 0.01 && _gVar < 1) return;                             // 통화 소리가 너무 작아 알 수 없음
            if (_gVar < 1 && g < 4 * Math.Sqrt(var) && g < 0.2 * _g)
            {
                if (++_gone >= 8) { _gone = 0; sp.Found = false; _g = 1; _gVar = 1; _off = double.NaN; }   // 2초 내내 없음: 통화 앱이 다른 장치로 옮겨 감
                return;
            }
            _gone = 0;
            if (_gVar >= 1) { _g = g; _gVar = var; _jump = 0; }
            else if (Math.Abs(g - _g) > 5 * Math.Sqrt(_gVar + var) + 0.02)
            {
                if (_jump > 0 && Math.Abs(g - _jump) < 0.1 * g + 3 * Math.Sqrt(var)) { _g = g; _gVar = var; _jump = 0; }
                else _jump = g;
            }
            else { _jump = 0; double q = _gVar + 1e-6, k = q / (q + var); _g += k * (g - _g); _gVar = (1 - k) * q; }
            if (Math.Abs(_g - 1) < Math.Min(0.05, 0.005 + 3 * Math.Sqrt(_gVar))) _g = 1;      // 대부분의 장치는 그대로 섞는다
            _g = Math.Max(0, Math.Min(4, _g));
        }

        readonly double[] _smooth = new double[Fft / 2 + 1];
        void Smooth(double floor)
        {
            const int R = 16; int half = Fft / 2; double run = 0;
            for (int k = -R; k <= half; k++)
            {
                if (k + R <= half) run += _w[k + R];
                if (k - R - 1 >= 0) run -= _w[k - R - 1];
                if (k >= 0) _smooth[k] = Math.Max(0, run) / (2 * R + 1) + floor;
            }
        }

        /// <summary>섞인 크기: 대역마다 '통화를 뺀 나머지'의 세기로 나눈 최소 제곱을 세 번 되풀이 (나머지를 알아야 크기가 정확하고, 크기를 알아야 나머지를 안다)</summary>
        double Measure(long from, int n, long lag, double floor, out double var)
        {
            Array.Clear(_ar, 0, Fft); Array.Clear(_ai, 0, Fft);
            for (int i = 0; i < n; i++) { double e = Edge(i, n); _ar[i] = _dev.Mono(from + i) * e; _ai[i] = _voice.Mono(from + lag + i) * e; }
            Dsp.Fft(_ar, _ai, false);
            double g = 0; var = 0;
            for (int pass = 0; pass < 4; pass++)
            {
                double num = 0, den = 0;
                if (pass > 0)
                {
                    for (int k = 0; k <= Fft / 2; k++)
                    {
                        int m = (Fft - k) & (Fft - 1);
                        double xr = (_ar[k] + _ar[m]) / 2, xi = (_ai[k] - _ai[m]) / 2, vr = (_ai[k] + _ai[m]) / 2, vi = (_ar[m] - _ar[k]) / 2;
                        double r = xr - g * vr, q = xi - g * vi; _w[k] = r * r + q * q;
                    }
                    Smooth(floor * 0.01);
                }
                for (int k = 1; k < Fft / 2; k++)
                {
                    int m = Fft - k;
                    double xr = (_ar[k] + _ar[m]) / 2, xi = (_ai[k] - _ai[m]) / 2, vr = (_ai[k] + _ai[m]) / 2, vi = (_ar[m] - _ar[k]) / 2;
                    num += (xr * vr + xi * vi) / _smooth[k]; den += (vr * vr + vi * vi) / _smooth[k];
                }
                if (den <= 0) return 0;
                g = num / den;
                var = Fft / (2 * den * n) + 1e-9;   // 창이 FFT 보다 짧으면 이웃 칸끼리 같은 정보를 나눠 가진다
            }
            return g;
        }

        static double Edge(int i, int n) { int k = Math.Min(i, n - 1 - i); return k >= 240 ? 1 : 0.5 - 0.5 * Math.Cos(Math.PI * k / 240); }

        int Peak(int a, int b) { int q = a; for (int i = a; i <= b; i++) if (_ar[i] > _ar[q]) q = i; return q; }

        double Noise(int skip)
        {
            double s = 0; int c = 0;
            for (int q = 0; q <= 2 * Pad; q++) if (Math.Abs(q - skip) > 60) { s += _ar[q] * _ar[q]; c++; }
            return Math.Sqrt(Math.Max(1e-300, s / c));
        }
    }

    static class Dsp
    {
        /// <summary>길이가 2의 거듭제곱인 복소 FFT (제자리)</summary>
        public static void Fft(double[] re, double[] im, bool inverse)
        {
            int n = re.Length;
            for (int i = 1, j = 0; i < n; i++)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i < j) { var t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; }
            }
            for (int len = 2; len <= n; len <<= 1)
            {
                double ang = (inverse ? 2 : -2) * Math.PI / len; int half = len / 2;
                var c = Table(half, ang, out var s);
                for (int i = 0; i < n; i += len)
                    for (int k = 0; k < half; k++)
                    {
                        int a = i + k, b = a + half;
                        double xr = re[b] * c[k] - im[b] * s[k], xi = re[b] * s[k] + im[b] * c[k];
                        re[b] = re[a] - xr; im[b] = im[a] - xi; re[a] += xr; im[a] += xi;
                    }
            }
            if (inverse) for (int i = 0; i < n; i++) { re[i] /= n; im[i] /= n; }
        }

        static readonly Dictionary<long, double[][]> _tab = new Dictionary<long, double[][]>();
        static double[] Table(int half, double ang, out double[] sin)
        {
            lock (_tab)
            {
                long key = ang < 0 ? -half : half;
                if (!_tab.TryGetValue(key, out var t))
                {
                    t = new[] { new double[half], new double[half] };
                    for (int k = 0; k < half; k++) { t[0][k] = Math.Cos(ang * k); t[1][k] = Math.Sin(ang * k); }
                    _tab[key] = t;
                }
                sin = t[1]; return t[0];
            }
        }
    }
}
