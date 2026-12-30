namespace Colonization.Formats.Audio;

/// <summary>
/// Compact ProTracker replayer (PAL Paula timing, 4 channels, LRRL panning) used to render the
/// converted game music to PCM and usable as the runtime music engine of a port.
/// </summary>
public sealed class ModPlayer
{
    public const double PalClock = 3546895.0;

    private sealed class Channel
    {
        public int Sample = -1;
        public double Pos;
        public bool Playing;
        public int Period, BasePeriod, TargetPeriod, PortaSpeed;
        public int Volume, FineTune;
        public int VibPos, VibSpeed, VibDepth, TremPos, TremSpeed, TremDepth;
        public int Arp, OffsetMem;
        public int LoopRow, LoopCount;
        public int DelayTick = -1;
        public ModNote Delayed;
        public int VolOut;
    }

    private static readonly int[] Sine =
    [
        0, 24, 49, 74, 97, 120, 141, 161, 180, 197, 212, 224, 235, 244, 250, 253,
        255, 253, 250, 244, 235, 224, 212, 197, 180, 161, 141, 120, 97, 74, 49, 24,
    ];

    private readonly ProTrackerModule _mod;
    private readonly int _rate;
    private readonly double _separation;
    private readonly Channel[] _ch = [new(), new(), new(), new()];
    private int _speed = 6, _bpm = 125, _tick, _order, _row, _patternDelay;
    private int _nextOrder = -1, _nextRow = -1;
    private double _tickRemain;
    private readonly HashSet<(int, int)> _visited = [];

    public bool Ended { get; private set; }
    /// <summary>Stop at the first repeated (order,row) — i.e. when the song loops.</summary>
    public bool StopOnLoop { get; set; } = true;
    /// <summary>
    /// End on an F00 (stop) command even when <see cref="StopOnLoop"/> is false — the behaviour of
    /// the game's replayer, which stops on F00 but loops songs that jump back (Bxx / end of order list).
    /// </summary>
    public bool HonourStopCommand { get; set; }
    /// <summary>
    /// Bit mask of Paula channels (bit 0 = channel 0) whose output is silenced while the replay keeps
    /// running, e.g. while a sound effect owns that hardware channel.
    /// </summary>
    public int MutedChannels { get; set; }

    public ModPlayer(ProTrackerModule mod, int sampleRate = 44100, double stereoSeparation = 0.6)
    {
        _mod = mod;
        _rate = sampleRate;
        _separation = Math.Clamp(stereoSeparation, 0, 1);
        _tick = 0;
        ProcessRow();
    }

    /// <summary>
    /// Renders the next interleaved stereo 16-bit frames (incremental: playback state carries over
    /// between calls, so it can be called repeatedly to stream). Returns frames written (0 when ended).
    /// </summary>
    public int Render(Span<short> stereo)
    {
        int frames = stereo.Length / 2, f = 0;
        stereo[..(frames * 2)].Clear();
        while (f < frames && !Ended)
        {
            if (_tickRemain <= 0)
            {
                AdvanceTick();
                _tickRemain += _rate * 2.5 / _bpm;
                if (Ended) break;
            }
            int n = Math.Min(frames - f, (int)Math.Ceiling(_tickRemain));
            Mix(stereo.Slice(f * 2, n * 2));
            f += n;
            _tickRemain -= n;
        }
        return f;
    }

    public short[] RenderAll(double maxSeconds = 600)
    {
        var buf = new List<short>();
        var chunk = new short[8192];
        int limit = (int)(maxSeconds * _rate);
        int total = 0;
        while (!Ended && total < limit)
        {
            int n = Render(chunk);
            buf.AddRange(chunk.AsSpan(0, n * 2));
            total += n;
        }
        return buf.ToArray();
    }

    private void Mix(Span<short> o)
    {
        int frames = o.Length / 2;
        for (int c = 0; c < 4; c++)
        {
            var ch = _ch[c];
            if (!ch.Playing || ch.Sample < 0 || ch.Period <= 0) continue;
            var s = _mod.Samples[ch.Sample];
            if (s.Data.Length == 0) { ch.Playing = false; continue; }
            double step = PalClock / (ch.Period * (double)_rate);
            bool loop = s.LoopLength > 2;
            int end = loop ? Math.Min(s.LoopStart + s.LoopLength, s.Data.Length) : s.Data.Length;
            bool left = c is 0 or 3;
            if ((MutedChannels & (1 << c)) != 0)
            {
                Advance(ch, frames, step, loop, end, s.LoopStart);
                continue;
            }
            double gainSame = (1 + _separation) / 2, gainOther = (1 - _separation) / 2;
            for (int i = 0; i < frames; i++)
            {
                if (ch.Pos >= end)
                {
                    if (!loop) { ch.Playing = false; break; }
                    ch.Pos = s.LoopStart + (ch.Pos - end) % Math.Max(1, end - s.LoopStart);
                }
                int ip = (int)ch.Pos;
                double fr = ch.Pos - ip;
                int nxt = ip + 1 < end ? ip + 1 : (loop ? s.LoopStart : ip);
                double v = (s.Data[ip] * (1 - fr) + s.Data[nxt] * fr) * ch.VolOut * 2;
                int li = i * 2;
                double l = v * (left ? gainSame : gainOther), r = v * (left ? gainOther : gainSame);
                o[li] = (short)Math.Clamp(o[li] + l, short.MinValue, short.MaxValue);
                o[li + 1] = (short)Math.Clamp(o[li + 1] + r, short.MinValue, short.MaxValue);
                ch.Pos += step;
            }
        }
    }

    /// <summary>Moves a channel's sample position as if it had been mixed, without producing output.</summary>
    private static void Advance(Channel ch, int frames, double step, bool loop, int end, int loopStart)
    {
        ch.Pos += step * frames;
        if (ch.Pos < end) return;
        if (!loop) { ch.Playing = false; return; }
        ch.Pos = loopStart + (ch.Pos - end) % Math.Max(1, end - loopStart);
    }

    private void AdvanceTick()
    {
        if (++_tick >= _speed)
        {
            _tick = 0;
            if (_patternDelay > 0) { _patternDelay--; }
            else
            {
                NextRow();
                if (Ended) return;
                ProcessRow();
                return;
            }
        }
        for (int c = 0; c < 4; c++) TickEffects(c);
    }

    private void NextRow()
    {
        if (_nextOrder >= 0 || _nextRow >= 0)
        {
            _order = _nextOrder >= 0 ? _nextOrder : _order + 1;
            _row = Math.Max(0, _nextRow);
            _nextOrder = _nextRow = -1;
        }
        else if (++_row >= 64) { _row = 0; _order++; }
        if (_order >= _mod.Orders.Length) { _order = 0; if (StopOnLoop) Ended = true; }
    }

    private static int FineTuned(int period, int fineTune) =>
        fineTune == 0 ? period : (int)Math.Round(period * Math.Pow(2, -fineTune / 96.0));

    private void ProcessRow()
    {
        bool looping = _ch.Any(c => c.LoopCount > 0);
        if (StopOnLoop && !looping && !_visited.Add((_order, _row))) { Ended = true; return; }
        var pat = _mod.Patterns[_mod.Orders[_order]];
        for (int c = 0; c < 4; c++)
        {
            var ch = _ch[c];
            var n = pat[_row * 4 + c];
            ch.Arp = 0;
            if (n.Effect == 0xE && n.Param >> 4 == 0xD && (n.Param & 15) > 0)
            {
                ch.Delayed = n;
                ch.DelayTick = n.Param & 15;
            }
            else
            {
                ch.DelayTick = -1;
                TriggerNote(ch, n);
            }
            RowEffects(c, n);
            ch.VolOut = ch.Volume;
        }
    }

    private void TriggerNote(Channel ch, ModNote n)
    {
        if (n.Sample > 0 && n.Sample <= 31)
        {
            ch.Sample = n.Sample - 1;
            ch.Volume = _mod.Samples[ch.Sample].Volume;
            ch.FineTune = _mod.Samples[ch.Sample].FineTune;
        }
        if (n.Effect == 0xE && n.Param >> 4 == 5) ch.FineTune = (n.Param & 15) > 7 ? (n.Param & 15) - 16 : n.Param & 15;
        if (n.Period <= 0) return;
        int period = FineTuned(n.Period, ch.FineTune);
        if (n.Effect is 3 or 5)
        {
            ch.TargetPeriod = period;
            return;
        }
        ch.BasePeriod = ch.Period = period;
        ch.Pos = 0;
        ch.Playing = ch.Sample >= 0;
        ch.VibPos = ch.TremPos = 0;
    }

    private void RowEffects(int c, ModNote n)
    {
        var ch = _ch[c];
        int p = n.Param, x = p >> 4, y = p & 15;
        switch (n.Effect)
        {
            case 3: if (p != 0) ch.PortaSpeed = p; break;
            case 4: if (x != 0) ch.VibSpeed = x; if (y != 0) ch.VibDepth = y; break;
            case 7: if (x != 0) ch.TremSpeed = x; if (y != 0) ch.TremDepth = y; break;
            case 9:
                if (p != 0) ch.OffsetMem = p * 256;
                if (n.Period > 0) ch.Pos = ch.OffsetMem;
                break;
            case 0xB: _nextOrder = p; if (_nextRow < 0) _nextRow = 0; break;
            case 0xC: ch.Volume = Math.Min(p, 64); break;
            case 0xD:
                if (_nextOrder < 0) _nextOrder = _order + 1;
                _nextRow = Math.Min(x * 10 + y, 63);
                break;
            case 0xF:
                if (p == 0) { if (StopOnLoop || HonourStopCommand) Ended = true; }
                else if (p < 32) _speed = p;
                else _bpm = p;
                break;
            case 0xE:
                switch (x)
                {
                    case 1: ch.Period = ch.BasePeriod = Math.Max(113, ch.Period - y); break;
                    case 2: ch.Period = ch.BasePeriod = Math.Min(856, ch.Period + y); break;
                    case 6:
                        if (y == 0) ch.LoopRow = _row;
                        else if (ch.LoopCount == 0) { ch.LoopCount = y; _nextRow = ch.LoopRow; _nextOrder = _order; }
                        else if (--ch.LoopCount > 0) { _nextRow = ch.LoopRow; _nextOrder = _order; }
                        break;
                    case 0xA: ch.Volume = Math.Min(64, ch.Volume + y); break;
                    case 0xB: ch.Volume = Math.Max(0, ch.Volume - y); break;
                    case 0xE: _patternDelay = y; break;
                }
                break;
        }
    }

    private void TickEffects(int c)
    {
        var ch = _ch[c];
        var n = _mod.Patterns[_mod.Orders[_order]][_row * 4 + c];
        int p = n.Param, x = p >> 4, y = p & 15;
        ch.VolOut = ch.Volume;
        switch (n.Effect)
        {
            case 0 when p != 0:
                int semis = (_tick % 3) switch { 1 => x, 2 => y, _ => 0 };
                ch.Period = (int)Math.Round(ch.BasePeriod * Math.Pow(2, -semis / 12.0));
                break;
            case 1: ch.Period = ch.BasePeriod = Math.Max(113, ch.BasePeriod - p); break;
            case 2: ch.Period = ch.BasePeriod = Math.Min(856, ch.BasePeriod + p); break;
            case 3: TonePorta(ch); break;
            case 4: Vibrato(ch); break;
            case 5: TonePorta(ch); VolSlide(ch, p); break;
            case 6: Vibrato(ch); VolSlide(ch, p); break;
            case 7:
                int t = Sine[ch.TremPos & 31] * ch.TremDepth / 64;
                ch.VolOut = Math.Clamp(ch.Volume + ((ch.TremPos & 32) != 0 ? -t : t), 0, 64);
                ch.TremPos = (ch.TremPos + ch.TremSpeed) & 63;
                break;
            case 0xA: VolSlide(ch, p); break;
            case 0xE:
                if (x == 9 && y > 0 && _tick % y == 0) ch.Pos = 0;
                if (x == 0xC && _tick == y) ch.Volume = ch.VolOut = 0;
                if (x == 0xD && _tick == ch.DelayTick) { TriggerNote(ch, ch.Delayed); ch.VolOut = ch.Volume; }
                break;
        }
    }

    private static void TonePorta(Channel ch)
    {
        if (ch.TargetPeriod == 0) return;
        if (ch.BasePeriod < ch.TargetPeriod) ch.BasePeriod = Math.Min(ch.TargetPeriod, ch.BasePeriod + ch.PortaSpeed);
        else ch.BasePeriod = Math.Max(ch.TargetPeriod, ch.BasePeriod - ch.PortaSpeed);
        ch.Period = ch.BasePeriod;
    }

    private static void Vibrato(Channel ch)
    {
        int d = Sine[ch.VibPos & 31] * ch.VibDepth / 128;
        ch.Period = ch.BasePeriod + ((ch.VibPos & 32) != 0 ? -d : d);
        ch.VibPos = (ch.VibPos + ch.VibSpeed) & 63;
    }

    private static void VolSlide(Channel ch, int p)
    {
        int x = p >> 4, y = p & 15;
        ch.Volume = Math.Clamp(ch.Volume + (x > 0 ? x : -y), 0, 64);
        ch.VolOut = ch.Volume;
    }
}
